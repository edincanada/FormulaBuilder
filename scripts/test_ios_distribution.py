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

"""Cross-platform regressions for iOS framework packaging and integrity checks."""
import copy
import hashlib
import json
from pathlib import Path
import plistlib
import tempfile
import unittest
from unittest.mock import patch

import build_ios_distribution as builder
from validate_ios_sdk import validate


class PackagingTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.sdk = Path(self.temp.name)
        self.version = "1.2.3-rc.1"
        self.manifest = dict(version=self.version, rid="ios", abiVersion=1, slices=[])
        libraries = []
        for folder, simulator, architectures, rids in (
                ("ios-arm64", False, ["arm64"], ["ios-arm64"]),
                ("ios-arm64_x86_64-simulator", True, ["arm64", "x86_64"], ["iossimulator-arm64", "iossimulator-x64"])):
            binary = self.sdk / (folder + ".dylib")
            binary.write_bytes(b"fixture native binary")
            framework = self.sdk / "FormulaBuilder.xcframework" / folder / "FormulaBuilder.framework"
            with patch.object(builder, "run"), patch.object(builder, "output", return_value=""):
                builder.framework(binary, framework, self.version, simulator)
            self.manifest["slices"].append(dict(rids=rids, library=str((framework / "FormulaBuilder").relative_to(self.sdk)).replace("\\", "/"), sha256=hashlib.sha256(binary.read_bytes()).hexdigest()))
            entry = dict(LibraryIdentifier=folder, LibraryPath="FormulaBuilder.framework", SupportedPlatform="ios", SupportedArchitectures=architectures)
            if simulator:
                entry["SupportedPlatformVariant"] = "simulator"
            libraries.append(entry)
        builder.plist(self.sdk / "FormulaBuilder.xcframework/Info.plist", dict(AvailableLibraries=libraries))
        self.save()

    def save(self):
        (self.sdk / "manifest.json").write_text(json.dumps(self.manifest))

    def test_framework_metadata_headers_and_modulemap(self):
        validate(self.sdk, self.version)
        framework = self.sdk / self.manifest["slices"][0]["library"]
        module = framework.parent / "Modules/module.modulemap"
        self.assertIn('umbrella header "formulabuilder.h"', module.read_text())
        with (framework.parent / "Info.plist").open("rb") as stream:
            info = plistlib.load(stream)
        self.assertEqual("1.2.3", info["CFBundleShortVersionString"])
        self.assertEqual(["iPhoneOS"], info["CFBundleSupportedPlatforms"])

    def test_corruption_is_rejected(self):
        (self.sdk / self.manifest["slices"][0]["library"]).write_bytes(b"corrupt")
        with self.assertRaisesRegex(ValueError, "checksum"):
            validate(self.sdk, self.version)

    def test_missing_duplicate_architectures_and_wrong_version(self):
        original = copy.deepcopy(self.manifest)
        for rids in (["ios-arm64"], ["ios-arm64", "ios-arm64"]):
            self.manifest["slices"][1]["rids"] = rids
            self.save()
            with self.assertRaisesRegex(ValueError, "architectures"):
                validate(self.sdk, self.version)
        self.manifest = original
        self.save()
        with self.assertRaisesRegex(ValueError, "version"):
            validate(self.sdk, "2.0.0")

    def test_incomplete_xcframework_metadata(self):
        builder.plist(self.sdk / "FormulaBuilder.xcframework/Info.plist", dict(AvailableLibraries=[]))
        with self.assertRaisesRegex(ValueError, "metadata"):
            validate(self.sdk, self.version)

    def test_architecture_checks_respect_lipo_variadic_option(self):
        checked = []

        def tool(*args):
            if args[:2] == ("xcrun", "lipo") and "-verify_arch" in args:
                option = args.index("-verify_arch")
                # lipo consumes every remaining argument as an architecture.
                architectures = args[option + 1:]
                if not architectures or any(a not in ("arm64", "x86_64") for a in architectures):
                    raise ValueError("lipo: unknown architecture specification")
                inputs = args[2:option]
                if len(inputs) != 1 or Path(inputs[0]).suffix != ".dylib":
                    raise ValueError("lipo: missing input file")
                checked.extend(architectures)

        # Stop after publication and architecture checks, before framework packaging.
        with patch.object(builder.platform, "system", return_value="Darwin"), \
                patch.object(builder, "output", return_value="bindings/rust/Cargo.toml"), \
                patch.object(builder, "run", side_effect=tool), \
                patch.object(builder, "framework", side_effect=InterruptedError("checks complete")):
            with self.assertRaisesRegex(InterruptedError, "checks complete"):
                builder.build(self.version, self.sdk / "distribution")
        self.assertEqual(["arm64", "arm64", "x86_64"], checked)


class ConsumerResultTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.container = Path(self.temp.name)
        (self.container / "Documents").mkdir()

    def test_explicit_failure_preserves_native_error(self):
        (self.container / "Documents/result.txt").write_text("failed")
        (self.container / "Documents/consumer.log").write_text("Cannot load FormulaBuilder native library")
        with self.assertRaisesRegex(RuntimeError, "Cannot load FormulaBuilder"):
            builder.await_consumer_result(self.container, timeout=0)

    def test_crash_after_start_is_distinct_from_app_not_starting(self):
        for status in ("not started", "started"):
            with self.subTest(status=status):
                if status == "started":
                    (self.container / "Documents/result.txt").write_text(status)
                with self.assertRaisesRegex(RuntimeError, "status: " + status):
                    builder.await_consumer_result(self.container, timeout=0)

    def test_started_marker_is_not_treated_as_terminal(self):
        result = self.container / "Documents/result.txt"
        result.write_text("started")
        with patch.object(builder.time, "sleep", side_effect=lambda _: result.write_text("passed")), \
                patch("builtins.print"):
            builder.await_consumer_result(self.container)


if __name__ == "__main__":
    unittest.main()
