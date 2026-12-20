# Copyright 2026 Ed Arvelaez
#
# Licensed under the Apache License, Version 2.0 (the "License");
# you may not use this file except in compliance with the License.
# You may obtain a copy of the License at
#
#     http://www.apache.org/licenses/LICENSE-2.0
#
# Unless required by applicable law or agreed to in writing, software
# distributed under the License is distributed on an "AS IS" BASIS,
# WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
# See the License for the specific language governing permissions and
# limitations under the License.

"""Regressions for Android archive identity and native binary validation."""
import hashlib
import json
from pathlib import Path
import struct
import tempfile
import unittest
from unittest.mock import patch

import build_android_distribution as builder
from validate_android_sdk import TARGETS, validate


def elf(machine=183, alignment=16384):
    data = bytearray(120)
    data[:7] = b"\x7fELF\x02\x01\x01"
    struct.pack_into("<HH", data, 16, 3, machine)
    struct.pack_into("<Q", data, 32, 64)
    struct.pack_into("<HH", data, 54, 56, 1)
    struct.pack_into("<IIQQQQQQ", data, 64, 1, 5, 0, 0, 0, 120, 120, alignment)
    return data


class AndroidPackagingTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.sdk = Path(temporary.name)
        self.manifest = dict(version="1.2.3", commit="source", rid="android-arm64", abiVersion=1,
                             compilerRid="linux-bionic-arm64", androidAbi="arm64-v8a", minApi=21,
                             library="jniLibs/arm64-v8a/libFormulaBuilder.Native.so")
        self.binary = self.sdk / self.manifest["library"]
        self.binary.parent.mkdir(parents=True)
        for name in ("bindings/c/formulabuilder.h", "bindings/cpp/formulabuilder.hpp",
                     "tests/distribution/cpp/main.cpp", "tests/distribution/identity.json"):
            path = self.sdk / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text("fixture")
        self.write_binary(elf())

    def save(self):
        (self.sdk / "manifest.json").write_text(json.dumps(self.manifest))

    def write_binary(self, data):
        self.binary.write_bytes(data)
        self.manifest["sha256"] = hashlib.sha256(data).hexdigest()
        self.save()

    def test_both_android_abis(self):
        for rid, (compiler, abi, _, machine) in TARGETS.items():
            with self.subTest(rid=rid):
                self.manifest.update(rid=rid, compilerRid=compiler, androidAbi=abi,
                                     library=f"jniLibs/{abi}/libFormulaBuilder.Native.so")
                self.binary = self.sdk / self.manifest["library"]
                self.binary.parent.mkdir(parents=True, exist_ok=True)
                self.write_binary(elf(machine))
                validate(self.sdk, "1.2.3", rid, "source")

    def test_corruption_is_rejected(self):
        self.binary.write_bytes(b"corrupt")
        with self.assertRaisesRegex(ValueError, "checksum"):
            validate(self.sdk, "1.2.3")

    def test_wrong_architecture_is_rejected_even_with_valid_hash(self):
        self.write_binary(elf(62))
        with self.assertRaisesRegex(ValueError, "architecture"):
            validate(self.sdk, "1.2.3")

    def test_4k_alignment_is_rejected(self):
        self.write_binary(elf(alignment=4096))
        with self.assertRaisesRegex(ValueError, "16 KB"):
            validate(self.sdk, "1.2.3")

    def test_invalid_elf_headers_are_rejected(self):
        for data in (b"not ELF", elf()[:100]):
            with self.subTest(length=len(data)):
                self.write_binary(data)
                with self.assertRaises(ValueError):
                    validate(self.sdk, "1.2.3")

    def test_mixed_release_identity_is_rejected(self):
        for keyword in (dict(version="2.0.0"), dict(version="1.2.3", rid="android-x64"),
                        dict(version="1.2.3", commit="different")):
            with self.subTest(keyword=keyword), self.assertRaises(ValueError):
                validate(self.sdk, **keyword)

    def test_platform_metadata_and_paths_are_checked(self):
        for key, value in (("library", "../outside.so"), ("minApi", 19),
                           ("compilerRid", "linux-arm64"), ("androidAbi", "x86_64")):
            original = self.manifest[key]
            self.manifest[key] = value
            self.save()
            with self.subTest(key=key), self.assertRaisesRegex(ValueError, "metadata"):
                validate(self.sdk, "1.2.3")
            self.manifest[key] = original

    def test_required_consumer_source_is_checked(self):
        (self.sdk / "tests/distribution/cpp/main.cpp").unlink()
        with self.assertRaisesRegex(ValueError, "Missing"):
            validate(self.sdk, "1.2.3")

    def test_missing_exports_fail(self):
        (self.sdk / "bindings/c/formulabuilder.h").write_text("int fb_abi_version(void); int fb_release(void*);")
        with patch.object(builder, "output", return_value="000000 T fb_abi_version"), \
                self.assertRaisesRegex(RuntimeError, "fb_release"):
            builder.check_exports(self.sdk, self.binary, Path("tools"))

    def test_wrong_device_abi_stops_before_deployment(self):
        with patch.object(builder, "output", return_value="x86_64"), patch.object(builder, "run") as run, \
                self.assertRaisesRegex(RuntimeError, "does not match"):
            builder.run_consumer(self.sdk, self.sdk, self.manifest, Path("consumer"), "adb", "serial")
        run.assert_not_called()

    def test_device_can_execute_secondary_abi(self):
        with patch.object(builder, "output", side_effect=["x86_64,arm64-v8a", "35", "C++ packaged consumer passed"]), \
                patch.object(builder, "run") as run:
            builder.run_consumer(self.sdk, self.sdk, self.manifest, Path("consumer"), "adb", "serial")
        self.assertTrue(any(call.args[3] == "push" for call in run.call_args_list))

    def test_unit_report_requires_every_test_to_pass(self):
        report = self.sdk / "tests.xml"
        passed = '<assemblies><assembly total="1" passed="1" errors="0"><collection><test result="Pass" />' \
                 '</collection></assembly></assemblies>'
        report.write_text(passed)
        builder.assert_unit_test_results(report)
        for old, new in (("Pass", "Skip"), ('total="1"', 'total="0"'), ('errors="0"', 'errors="1"'),
                         ('<test result="Pass" />', '')):
            with self.subTest(new=new), self.assertRaisesRegex(RuntimeError, "must run and pass"):
                report.write_text(passed.replace(old, new))
                builder.assert_unit_test_results(report)


if __name__ == "__main__":
    unittest.main()
