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

"""Build and verify the iOS SDK on a macOS/Xcode host."""
import argparse
import hashlib
import json
from pathlib import Path
import platform
import plistlib
import shutil
import subprocess
import tarfile
import time
import uuid

from validate_ios_sdk import validate

ROOT = Path(__file__).resolve().parents[1]
RIDS = ("ios-arm64", "iossimulator-arm64", "iossimulator-x64")


def run(*args, **kwargs):
    return subprocess.run([str(a) for a in args], check=True, **kwargs)


def output(*args):
    return subprocess.check_output([str(a) for a in args], text=True).strip()


def plist(path, values):
    with path.open("wb") as stream:
        plistlib.dump(values, stream)


def framework(binary, destination, version, simulator):
    destination.mkdir(parents=True)
    shutil.copy2(binary, destination / "FormulaBuilder")
    headers = destination / "Headers"
    headers.mkdir()
    shutil.copy2(ROOT / "bindings/c/formulabuilder.h", headers)
    modules = destination / "Modules"
    modules.mkdir()
    (modules / "module.modulemap").write_text('framework module FormulaBuilder { umbrella header "formulabuilder.h" export * }\n')
    plist(destination / "Info.plist", {
        "CFBundleIdentifier": "io.formulabuilder.native", "CFBundleName": "FormulaBuilder",
        "CFBundleExecutable": "FormulaBuilder", "CFBundlePackageType": "FMWK",
        "CFBundleVersion": version.split("-")[0], "CFBundleShortVersionString": version.split("-")[0],
        "MinimumOSVersion": "15.0", "CFBundleSupportedPlatforms": ["iPhoneSimulator" if simulator else "iPhoneOS"],
    })
    run("xcrun", "install_name_tool", "-id", "@rpath/FormulaBuilder.framework/FormulaBuilder", destination / "FormulaBuilder")
    # Match the runtime's framework search path to Apple's embedded Frameworks directory.
    commands = output("xcrun", "otool", "-l", destination / "FormulaBuilder")
    if "path @executable_path (" in commands:
        run("xcrun", "install_name_tool", "-rpath", "@executable_path", "@executable_path/Frameworks", destination / "FormulaBuilder")
    run("codesign", "--force", "--sign", "-", destination)


def await_consumer_result(container, timeout=60):
    result = container / "Documents/result.txt"
    deadline = time.monotonic() + timeout
    status = "not started"
    while True:
        if result.exists():
            status = result.read_text().strip()
        if status in ("passed", "failed") or time.monotonic() >= deadline:
            break
        time.sleep(0.5)
    log = container / "Documents/consumer.log"
    details = log.read_text(errors="replace") if log.exists() else "No consumer output was captured."
    if status != "passed":
        raise RuntimeError(f"iOS simulator consumer status: {status}\n{details}")
    print(details, flush=True)


def test_sdk(sdk, work):
    xc = sdk / "FormulaBuilder.xcframework"
    with (xc / "Info.plist").open("rb") as stream:
        libraries = plistlib.load(stream)["AvailableLibraries"]
    simulator = next(lib for lib in libraries if lib.get("SupportedPlatformVariant") == "simulator")
    sim_framework = xc / simulator["LibraryIdentifier"] / simulator["LibraryPath"]
    app = work / "Consumer.app"
    (app / "Frameworks").mkdir(parents=True)
    shutil.copytree(sim_framework, app / "Frameworks/FormulaBuilder.framework")
    shutil.copy2(sdk / "tests/distribution/identity.json", app)
    arch = "arm64" if platform.machine() == "arm64" else "x86_64"
    sysroot = output("xcrun", "--sdk", "iphonesimulator", "--show-sdk-path")
    # Compile from the unpacked SDK; no library or headers from the working tree.
    run("xcrun", "--sdk", "iphonesimulator", "clang++", "-std=c++17", "-O2", "-Werror=return-type", "-fobjc-arc",
        "-target", f"{arch}-apple-ios15.0-simulator", "-isysroot", sysroot,
        "-I", sdk / "bindings", sdk / "tests/distribution/ios/Consumer.mm",
        "-framework", "UIKit", "-framework", "Foundation", "-o", app / "Consumer")
    plist(app / "Info.plist", {
        "CFBundleIdentifier": "io.formulabuilder.consumer", "CFBundleExecutable": "Consumer",
        "CFBundleName": "Consumer", "CFBundlePackageType": "APPL", "CFBundleVersion": "1",
        "CFBundleShortVersionString": "1.0", "MinimumOSVersion": "15.0",
        "UIDeviceFamily": [1, 2], "CFBundleSupportedPlatforms": ["iPhoneSimulator"],
    })
    run("codesign", "--force", "--sign", "-", app)
    devices = json.loads(output("xcrun", "simctl", "list", "devices", "available", "--json"))["devices"]
    device = next(d for runtime, entries in devices.items() if ".iOS-" in runtime for d in entries if d.get("isAvailable"))
    udid = device["udid"]
    booted_here = device["state"] != "Booted"
    try:
        if booted_here:
            run("xcrun", "simctl", "boot", udid)
        run("xcrun", "simctl", "bootstatus", udid, "-b")
        run("xcrun", "simctl", "install", udid, app)
        run("xcrun", "simctl", "launch", udid, "io.formulabuilder.consumer")
        container = Path(output("xcrun", "simctl", "get_app_container", udid, "io.formulabuilder.consumer", "data"))
        await_consumer_result(container)
        print("iOS simulator: all six scalars, errors and registry lifetimes passed", flush=True)
    finally:
        run("xcrun", "simctl", "uninstall", udid, "io.formulabuilder.consumer")
        if booted_here:
            run("xcrun", "simctl", "shutdown", udid)


def test_archive(archive, work, version):
    if platform.system() != "Darwin":
        raise RuntimeError("iOS simulator verification requires macOS and Xcode")
    unpacked = work / "unpacked"
    with tarfile.open(archive) as stream:
        stream.extractall(unpacked, filter="data")
    validate(unpacked, version)
    test_sdk(unpacked, work)


def build(version, destination):
    if platform.system() != "Darwin":
        raise RuntimeError("iOS distribution requires macOS and Xcode")
    work = destination / "work" / ("ios-" + uuid.uuid4().hex)
    sdk = work / "sdk"
    sdk.mkdir(parents=True)
    files = output("git", "-C", ROOT, "ls-files", "--cached", "--others", "--exclude-standard", "bindings", "tests/distribution").splitlines()
    for name in sorted(set(files)):
        source = ROOT / name
        if source.is_file():
            target = sdk / name
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(source, target)
    toml = sdk / "bindings/rust/Cargo.toml"
    toml.write_text(toml.read_text().replace('version = "0.1.0"', f'version = "{version}"'))
    for name in ("LICENSE", "DISTRIBUTION.md", "Directory.Build.props"):
        shutil.copy2(ROOT / name, sdk)
    binaries = {}
    for rid in RIDS:
        native = work / rid
        run("dotnet", "publish", ROOT / "src/FormulaBuilder.Native.iOS", "-c", "Release", "-r", rid,
            f"-p:Version={version}", "-p:AotMsCodeCoverageInstrumentation=false", "-p:MsCodeCoverageInstrumentation=false", "-o", native)
        binaries[rid] = native / "FormulaBuilder.Native.dylib"
        # Assert architecture and Apple platform load commands before assembling the framework.
        expected = "x86_64" if rid.endswith("x64") else "arm64"
        run("xcrun", "lipo", binaries[rid], "-verify_arch", expected)
    universal = work / "simulator.dylib"
    run("xcrun", "lipo", "-create", binaries["iossimulator-arm64"], binaries["iossimulator-x64"], "-output", universal)
    device = work / "device/FormulaBuilder.framework"
    simulator = work / "simulator/FormulaBuilder.framework"
    framework(binaries["ios-arm64"], device, version, False)
    framework(universal, simulator, version, True)
    run("xcodebuild", "-create-xcframework", "-framework", device, "-framework", simulator,
        "-output", sdk / "FormulaBuilder.xcframework")
    # Device consumption is checked by linking an arm64 iOS executable. Runtime checks use the simulator.
    sysroot = output("xcrun", "--sdk", "iphoneos", "--show-sdk-path")
    run("xcrun", "--sdk", "iphoneos", "clang++", "-target", "arm64-apple-ios15.0", "-isysroot", sysroot,
        "-std=c++17", "-O2", "-I", sdk / "bindings", sdk / "tests/distribution/cpp/main.cpp",
        "-o", work / "device-consumer")
    # Framework symbols must also be linkable through the public C header.
    probe = work / "probe.c"
    probe.write_text('#include "formulabuilder.h"\nint main(void) { return fb_abi_version() != FB_ABI_VERSION; }\n')
    run("xcrun", "--sdk", "iphoneos", "clang", "-target", "arm64-apple-ios15.0", "-isysroot", sysroot,
        "-I", device / "Headers", "-F", device.parent, probe, "-framework", "FormulaBuilder", "-o", work / "device-link-probe")
    (sdk / "Package.swift").write_text('// swift-tools-version: 5.9\nimport PackageDescription\nlet package = Package(name: "FormulaBuilder", products: [.library(name: "FormulaBuilder", targets: ["FormulaBuilder"])], targets: [.binaryTarget(name: "FormulaBuilder", path: "FormulaBuilder.xcframework")])\n')
    slices = []
    with (sdk / "FormulaBuilder.xcframework/Info.plist").open("rb") as stream:
        libraries = plistlib.load(stream)["AvailableLibraries"]
    for entry in libraries:
        prefix = "iossimulator" if entry.get("SupportedPlatformVariant") == "simulator" else "ios"
        rids = [prefix + "-" + ("x64" if arch == "x86_64" else arch) for arch in entry["SupportedArchitectures"]]
        relative = f"FormulaBuilder.xcframework/{entry['LibraryIdentifier']}/{entry['LibraryPath']}/FormulaBuilder"
        slices.append(dict(rids=rids, library=relative, sha256=hashlib.sha256((sdk / relative).read_bytes()).hexdigest()))
    if sorted(r for entry in slices for r in entry["rids"]) != sorted(RIDS):
        raise RuntimeError("XCFramework does not contain all required iOS slices")
    (sdk / "manifest.json").write_text(json.dumps(dict(version=version, commit=output("git", "-C", ROOT, "rev-parse", "HEAD"),
        abiVersion=1, rid="ios", requirements="iOS 15+; embedded and signed framework", slices=slices), indent=2))
    archive = destination / f"FormulaBuilder-{version}-ios.tar.gz"
    with tarfile.open(archive, "w:gz") as stream:
        for entry in sdk.iterdir():
            stream.add(entry, arcname=entry.name)
    test_archive(archive, work, version)
    print(f"Validated iOS SDK: {archive}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--version", required=True)
    parser.add_argument("--output", type=Path, default=ROOT / "artifacts/distribution")
    parser.add_argument("--test-package", type=Path, help="Verify an existing archive on this simulator host without rebuilding")
    args = parser.parse_args()
    # Same version rules as the desktop distribution scripts.
    import re
    if not re.fullmatch(r"(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-[0-9A-Za-z]+([.-][0-9A-Za-z]+)*)?", args.version):
        parser.error("Invalid release version")
    args.output.mkdir(parents=True, exist_ok=True)
    if args.test_package:
        test_archive(args.test_package.resolve(), args.output.resolve() / "work" / uuid.uuid4().hex, args.version)
    else:
        build(args.version, args.output.resolve())
