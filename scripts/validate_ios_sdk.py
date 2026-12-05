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

"""Validate the unpacked Apple SDK before running consumers."""
import hashlib
import json
from pathlib import Path
import plistlib

REQUIRED_RIDS = {"ios-arm64", "iossimulator-arm64", "iossimulator-x64"}


def validate(sdk, version):
    sdk = Path(sdk).resolve()
    manifest = json.loads((sdk / "manifest.json").read_text())
    if manifest["version"] != version or manifest["abiVersion"] != 1 or manifest["rid"] != "ios":
        raise ValueError("iOS SDK version or ABI mismatch")
    observed = []
    for entry in manifest["slices"]:
        observed.extend(entry["rids"])
        binary = (sdk / entry["library"]).resolve()
        if not binary.is_relative_to(sdk):
            raise ValueError("Framework binary escapes the SDK directory")
        if hashlib.sha256(binary.read_bytes()).hexdigest() != entry["sha256"]:
            raise ValueError("iOS framework checksum mismatch")
        framework = binary.parent
        with (framework / "Info.plist").open("rb") as stream:
            info = plistlib.load(stream)
        if info["CFBundleExecutable"] != "FormulaBuilder" or info["CFBundlePackageType"] != "FMWK":
            raise ValueError("Invalid framework bundle")
        if not (framework / "Headers/formulabuilder.h").is_file() or not (framework / "Modules/module.modulemap").is_file():
            raise ValueError("Missing public framework headers or module map")
    if len(observed) != len(REQUIRED_RIDS) or set(observed) != REQUIRED_RIDS:
        raise ValueError("Missing or duplicate iOS architectures")
    with (sdk / "FormulaBuilder.xcframework/Info.plist").open("rb") as stream:
        libraries = plistlib.load(stream)["AvailableLibraries"]
    actual = set()
    for library in libraries:
        if library["SupportedPlatform"] != "ios":
            raise ValueError("Unexpected Apple platform")
        variant = library.get("SupportedPlatformVariant", "device")
        if variant not in ("device", "simulator"):
            raise ValueError("Unexpected Apple platform variant")
        prefix = "iossimulator" if variant == "simulator" else "ios"
        for arch in library["SupportedArchitectures"]:
            actual.add(prefix + "-" + ("x64" if arch == "x86_64" else arch))
        path = f"FormulaBuilder.xcframework/{library['LibraryIdentifier']}/{library['LibraryPath']}/FormulaBuilder"
        if path not in {entry["library"] for entry in manifest["slices"]}:
            raise ValueError("XCFramework metadata disagrees with manifest")
    if actual != REQUIRED_RIDS:
        raise ValueError("Incomplete XCFramework metadata")
    return manifest
