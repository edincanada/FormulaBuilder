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

"""Regression checks for native registry lifetimes, errors, and stdout validation."""

import argparse
import json
import sys
import unittest
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import validate_native_smoke as validator

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "samples" / "python"))
from formula_smoke import Native  # noqa: E402


def definition(name, value=7):
    return dict(namespace="test", name=name, parameters=[], body=dict(type="double", value=value))


class ValidationTests(unittest.TestCase):
    def setUp(self):
        self.cases = validator.read_cases(ROOT / "samples" / "smoke")
        self.records = [dict(language="python", format=format_name, case=name, sample=0,
                             iterations=int(case["iterations"]), result=validator.reference(case)[0])
                        for format_name in validator.FORMATS for name, case in self.cases.items()]

    def validate(self, records):
        return validator.validate((json.dumps(record) for record in records), self.cases, "python", 1)

    def test_complete_output(self):
        self.assertEqual(48, self.validate(self.records))

    def test_reject_missing_duplicate_and_wrong_results(self):
        for records in (self.records[:-1], self.records + [self.records[0]],
                        [{**self.records[0], "result": 123456}] + self.records[1:]):
            with self.subTest(records=len(records)), self.assertRaises(ValueError):
                self.validate(records)

    def test_reject_nonfinite_wrong_language_sample_and_iterations(self):
        for key, value in (("result", float("nan")), ("result", float("inf")), ("result", True),
                           ("language", "java"), ("sample", True), ("sample", 1), ("iterations", 99)):
            with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                self.validate([{**self.records[0], key: value}] + self.records[1:])

    def test_reject_duplicate_json_fields_and_noise(self):
        for line in ('{"language":"python","language":"java"}', "debug output", "[]"):
            with self.subTest(line=line), self.assertRaises(ValueError):
                validator.validate([line], self.cases, "python", 1)


class NativeTests(unittest.TestCase):
    native = None

    def setUp(self):
        self.registry = self.native.create_registry()

    def tearDown(self):
        if self.registry:
            self.native.release_registry(self.registry)

    def register(self, definitions):
        self.native.register(self.registry, "json", json.dumps(definitions).encode())

    def test_atomic_registration(self):
        self.register([definition("existing")])
        with self.assertRaises(RuntimeError):
            self.register([definition("new"), definition("existing")])
        with self.assertRaises(RuntimeError):
            self.native.compile(self.registry, "test", "new")
        handle = self.native.compile(self.registry, "test", "existing")
        try:
            self.assertEqual(7, self.native.evaluate(handle))
        finally:
            self.native.release(handle)

    def test_context_survives_registry_and_rejects_released_handles(self):
        self.register([definition("constant")])
        handle = self.native.compile(self.registry, "test", "constant")
        registry = self.registry
        self.native.release_registry(registry)
        self.registry = None
        try:
            self.assertEqual(7, self.native.evaluate(handle))
            with self.assertRaises(RuntimeError):
                self.native.compile(registry, "test", "constant")
        finally:
            self.native.release(handle)
        with self.assertRaises(RuntimeError):
            self.native.evaluate(handle)
        with self.assertRaises(RuntimeError):
            self.native.release(handle)
        with self.assertRaises(RuntimeError):
            self.native.release_registry(registry)

    def test_errors_do_not_escape_abi_and_output_handles_are_zeroed(self):
        import ctypes
        for format_name, document in (("unknown", b"[]"), ("json", b"[broken"),
                                       ("xml", b"<broken>"), ("yaml", b"!!unsupported")):
            with self.subTest(format=format_name), self.assertRaises(RuntimeError):
                self.native.register(self.registry, format_name, document)
        result = ctypes.c_int64(123)
        status = self.native.library.fb_compile(self.registry, b"test", 4, b"missing", 7, ctypes.byref(result))
        self.assertNotEqual(0, status)
        self.assertEqual(0, result.value)

    def test_parallel_registration_and_thread_local_errors(self):
        def worker(index):
            name = f"constant_{index}"
            self.register([definition(name, index)])
            with self.assertRaisesRegex(RuntimeError, f"missing_{index}"):
                self.native.compile(self.registry, "test", f"missing_{index}")
            handle = self.native.compile(self.registry, "test", name)
            try:
                return self.native.evaluate(handle)
            finally:
                self.native.release(handle)
        with ThreadPoolExecutor(max_workers=8) as pool:
            self.assertEqual(list(range(32)), list(pool.map(worker, range(32))))

    def test_cross_file_dependencies_resolve_after_registration(self):
        caller = definition("caller")
        caller["body"] = dict(namespace="test", operation="dependency", operands=[])
        self.register([caller])
        with self.assertRaises(RuntimeError):
            self.native.compile(self.registry, "test", "caller")
        self.register([definition("dependency", 42)])
        handle = self.native.compile(self.registry, "test", "caller")
        try:
            self.assertEqual(42, self.native.evaluate(handle))
        finally:
            self.native.release(handle)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--library", required=True)
    args = parser.parse_args()
    NativeTests.native = Native(args.library)
    unittest.main(argv=[sys.argv[0]])
