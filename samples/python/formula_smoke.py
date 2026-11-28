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

"""Parallel Native AOT smoke runner, using only Python's standard library."""

import argparse
import csv
import ctypes
import json
import math
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from threading import Barrier

FORMATS = ("json", "xml", "yaml")
WORKERS = 8


class Native:
    def __init__(self, library):
        # CDLL releases the GIL during native calls, including evaluation.
        self.library = ctypes.CDLL(str(Path(library).resolve()))
        i, h, text = ctypes.c_int32, ctypes.c_int64, ctypes.c_char_p
        self._bind("fb_registry_create", [ctypes.POINTER(h)])
        self._bind("fb_register_formulas", [h, text, i, text, i])
        self._bind("fb_compile", [h, text, i, text, i, ctypes.POINTER(h)])
        self._bind("fb_set_double", [h, text, i, ctypes.c_double])
        self._bind("fb_evaluate_double", [h, ctypes.POINTER(ctypes.c_double)])
        self._bind("fb_release", [h])
        self._bind("fb_registry_release", [h])
        self._bind("fb_last_error", [ctypes.POINTER(ctypes.c_char), i])

    def _bind(self, name, args):
        function = getattr(self.library, name)
        function.argtypes = args
        function.restype = ctypes.c_int32

    def check(self, status):
        if status:
            # Retrieve immediately, on the OS thread that made the failed call.
            size = self.library.fb_last_error(None, 0)
            if size <= 0:
                raise RuntimeError("Native error unavailable")
            buffer = ctypes.create_string_buffer(size)
            if self.library.fb_last_error(buffer, size) != size:
                raise RuntimeError("Cannot read native error")
            raise RuntimeError(buffer.value.decode("utf-8"))

    def create_registry(self):
        handle = ctypes.c_int64()
        self.check(self.library.fb_registry_create(ctypes.byref(handle)))
        return handle.value

    def register(self, registry, format_name, document):
        format_bytes = format_name.encode("utf-8")
        self.check(self.library.fb_register_formulas(
            registry, format_bytes, len(format_bytes), document, len(document)))

    def compile(self, registry, namespace, name):
        namespace, name = namespace.encode("utf-8"), name.encode("utf-8")
        handle = ctypes.c_int64()
        self.check(self.library.fb_compile(
            registry, namespace, len(namespace), name, len(name), ctypes.byref(handle)))
        return handle.value

    def set(self, handle, name, value):
        name = name.encode("utf-8")
        self.check(self.library.fb_set_double(handle, name, len(name), value))

    def evaluate(self, handle):
        result = ctypes.c_double()
        self.check(self.library.fb_evaluate_double(handle, ctypes.byref(result)))
        return result.value

    def release(self, handle):
        self.check(self.library.fb_release(handle))

    def release_registry(self, handle):
        self.check(self.library.fb_registry_release(handle))


def read_cases(root):
    with (root / "cases.tsv").open(encoding="utf-8", newline="") as stream:
        return list(csv.DictReader(stream, delimiter="\t"))


def evaluate(native, registry, format_name, case, sample):
    handle = native.compile(registry, case["namespace"], case["formula"])
    try:
        for assignment in case["parameters"].split(";"):
            name, value = assignment.split("=")
            native.set(handle, name, float(value))
        iterations = int(case["iterations"])
        if iterations < 1:
            raise ValueError("Iterations must be positive")
        for iteration in range(iterations):
            value = native.evaluate(handle)
            if case["feedback"] != "-" and iteration + 1 < iterations:
                native.set(handle, case["feedback"], value)
        if not math.isfinite(value):
            raise ValueError("Nonfinite result")
        return dict(language="python", format=format_name, case=case["id"],
                    sample=sample, iterations=iterations, result=value)
    finally:
        native.release(handle)


def parallel(pool, tasks):
    # Synchronize the first worker wave, so both stages start with concurrent callers.
    barrier = Barrier(min(WORKERS, len(tasks)) + 1)

    def run(index, task):
        if index < WORKERS:
            barrier.wait(timeout=60)
        return task()

    futures = [pool.submit(run, index, task) for index, task in enumerate(tasks)]
    barrier.wait(timeout=60)
    results, failures = [], []
    for future in futures:
        try:
            results.append(future.result())
        except Exception as error:
            failures.append(error)
    if failures:
        raise failures[0]
    return results


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("library", type=Path)
    parser.add_argument("smoke_directory", type=Path)
    parser.add_argument("repetitions", type=int)
    args = parser.parse_args()
    if args.repetitions < 1:
        parser.error("repetitions must be positive")
    native = Native(args.library)
    registries = {}
    try:
        with ThreadPoolExecutor(max_workers=WORKERS) as pool:
            loads = []
            for format_name in FORMATS:
                registry = native.create_registry()
                registries[format_name] = registry
                for file in sorted((args.smoke_directory / "fixtures" / format_name).glob("*." + format_name)):
                    def load(path=file, handle=registry, format_id=format_name):
                        native.register(handle, format_id, path.read_bytes())
                    loads.append(load)
            parallel(pool, loads)
            # Wait for all files, including cross-file dependencies, before compilation.
            cases = read_cases(args.smoke_directory)
            tasks = []
            for format_name, registry in registries.items():
                for case in cases:
                    for sample in range(args.repetitions):
                        tasks.append(lambda h=registry, f=format_name, c=case, s=sample:
                                     evaluate(native, h, f, c, s))
            for result in parallel(pool, tasks):
                print(json.dumps(result, allow_nan=False, separators=(",", ":")))
    finally:
        for registry in registries.values():
            native.release_registry(registry)


if __name__ == "__main__":
    main()
