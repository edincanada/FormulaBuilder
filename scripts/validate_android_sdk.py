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

"""Check Android SDK identity, integrity, ELF architecture and 16 KB alignment."""
import argparse
import hashlib
import json
from pathlib import Path
import struct

TARGETS = {
    "android-arm64": ("linux-bionic-arm64", "arm64-v8a", "aarch64", 183),
    "android-x64": ("linux-bionic-x64", "x86_64", "x86_64", 62),
}
API_LEVEL = 21


def validate_elf(binary, machine):
    data = Path(binary).read_bytes()
    if len(data) < 64 or data[:7] != b"\x7fELF\x02\x01\x01":
        raise ValueError("Expected a little-endian ELF64 binary")
    kind, actual = struct.unpack_from("<HH", data, 16)
    if kind != 3 or actual != machine:
        raise ValueError("Android ELF type or architecture mismatch")
    offset = struct.unpack_from("<Q", data, 32)[0]
    size, count = struct.unpack_from("<HH", data, 54)
    if size != 56 or count == 0 or offset + size * count > len(data):
        raise ValueError("Invalid ELF program headers")
    loads = 0
    for index in range(count):
        segment = struct.unpack_from("<IIQQQQQQ", data, offset + index * size)
        if segment[0] == 1:
            loads += 1
            alignment = segment[7]
            if (alignment < 16384 or alignment & (alignment - 1)
                    or (segment[3] - segment[2]) % alignment):
                raise ValueError("Android ELF load segment is not 16 KB aligned")
            if segment[2] + segment[5] > len(data):
                raise ValueError("Truncated Android ELF load segment")
    if not loads:
        raise ValueError("Android ELF has no loadable segments")


def validate(sdk, version, rid=None, commit=None):
    sdk = Path(sdk).resolve()
    manifest = json.loads((sdk / "manifest.json").read_text())
    actual_rid = manifest["rid"]
    if actual_rid not in TARGETS or (rid and actual_rid != rid):
        raise ValueError("Android SDK RID mismatch")
    compiler_rid, abi, _, machine = TARGETS[actual_rid]
    if manifest["version"] != version or manifest["abiVersion"] != 1:
        raise ValueError("Android SDK version or ABI mismatch")
    if commit and manifest["commit"] != commit:
        raise ValueError("Android SDK source commit mismatch")
    relative = f"jniLibs/{abi}/libFormulaBuilder.Native.so"
    if (manifest["library"] != relative or manifest["compilerRid"] != compiler_rid
            or manifest["androidAbi"] != abi or manifest["minApi"] != API_LEVEL):
        raise ValueError("Android SDK platform metadata mismatch")
    binary = (sdk / relative).resolve()
    if not binary.is_relative_to(sdk):
        raise ValueError("Android library escapes the SDK directory")
    if hashlib.sha256(binary.read_bytes()).hexdigest() != manifest["sha256"]:
        raise ValueError("Android library checksum mismatch")
    validate_elf(binary, machine)
    for name in ("bindings/c/formulabuilder.h", "bindings/cpp/formulabuilder.hpp",
                 "tests/distribution/cpp/main.cpp", "tests/distribution/identity.json"):
        if not (sdk / name).is_file():
            raise ValueError(f"Missing Android SDK source: {name}")
    return manifest


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("sdk", type=Path)
    parser.add_argument("--version", required=True)
    parser.add_argument("--rid", choices=TARGETS)
    parser.add_argument("--commit")
    args = parser.parse_args()
    validate(args.sdk, args.version, args.rid, args.commit)
