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

"""Build Android Native AOT SDKs and test unpacked packages through adb."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import platform
import re
import shutil
import subprocess
import tarfile
import uuid
from xml.etree import ElementTree

from validate_android_sdk import API_LEVEL, TARGETS, validate

ROOT = Path(__file__).resolve().parents[1]


def run(*args, check=True, **kwargs):
    return subprocess.run([str(arg) for arg in args], check=check, **kwargs)


def output(*args):
    return subprocess.check_output([str(arg) for arg in args], text=True).strip()


def toolchain(ndk):
    host = {"Linux": "linux-x86_64", "Darwin": "darwin-x86_64", "Windows": "windows-x86_64"}[platform.system()]
    tools = ndk.resolve() / "toolchains/llvm/prebuilt" / host / "bin"
    if not (tools / ("clang.exe" if os.name == "nt" else "clang")).is_file():
        raise RuntimeError(f"Android NDK clang is missing: {tools}")
    return tools


def tool(tools, name):
    return tools / (name + (".exe" if os.name == "nt" else ""))


def check_exports(sdk, binary, tools):
    symbols = output(tool(tools, "llvm-nm"), "--dynamic", "--defined-only", binary)
    actual = {line.split()[-1].split("@")[0] for line in symbols.splitlines() if line.split()}
    header = (sdk / "bindings/c/formulabuilder.h").read_text()
    required = set(re.findall(r"\b(fb_\w+)\s*\(", header))
    if not required or required - actual:
        raise RuntimeError(f"Missing Android C ABI exports: {sorted(required - actual)}")


def compile_consumer(sdk, work, rid, tools):
    _, _, arch, _ = TARGETS[rid]
    target = f"{arch}-linux-android{API_LEVEL}"
    executable = work / "consumer"
    run(tool(tools, "clang++"), f"--target={target}", "-std=c++17", "-O2", "-static-libstdc++",
        "-Wl,-z,max-page-size=16384", "-I", sdk / "bindings",
        sdk / "tests/distribution/cpp/main.cpp", "-ldl", "-o", executable)
    # Also link through the public C header; a dynamic loader alone cannot prove linkability.
    probe = work / "probe.c"
    probe.write_text('#include "formulabuilder.h"\nint main(void) { return fb_abi_version() != FB_ABI_VERSION; }\n')
    library = sdk / f"jniLibs/{TARGETS[rid][1]}/libFormulaBuilder.Native.so"
    run(tool(tools, "clang"), f"--target={target}", "-I", sdk / "bindings/c", probe, library,
        "-Wl,-rpath,$ORIGIN", "-Wl,-z,max-page-size=16384", "-o", work / "link-probe")
    return executable


def assert_unit_test_results(report):
    assemblies = ElementTree.parse(report).getroot().findall("assembly")
    if len(assemblies) != 1:
        raise RuntimeError("Expected one Android unit test assembly in the xUnit report")
    assembly = assemblies[0]
    tests = assembly.findall("collection/test")
    if (not tests or int(assembly.get("total", "0")) != len(tests)
            or int(assembly.get("passed", "0")) != len(tests) or assembly.get("errors") != "0"
            or any(test.get("result") != "Pass" for test in tests)):
        raise RuntimeError(f"Every Android unit test must run and pass: {report}")
    print(f"Android unit tests passed: {len(tests)}", flush=True)


def run_unit_tests(command, remote, binary, report, openssl):
    executable = remote + "/" + binary.name
    results = remote + "/tests.xml"
    run(*command, "push", binary, executable)
    for library in ("libssl.so", "libcrypto.so"):
        run(*command, "push", openssl / library, remote + "/" + library)
    run(*command, "shell", "chmod", "700", executable)
    result = run(*command, "shell", executable, "-result-xml", results, "-failSkips", check=False)
    report.parent.mkdir(parents=True, exist_ok=True)
    # Keep the report for CI diagnostics even when the test process exits nonzero.
    run(*command, "pull", results, report, check=result.returncode == 0)
    result.check_returncode()
    assert_unit_test_results(report)


def run_consumer(sdk, work, manifest, executable, adb, serial, unit_tests=None, report=None, openssl=None):
    command = [adb, "-s", serial]
    abis = output(*command, "shell", "getprop", "ro.product.cpu.abilist64").split(",")
    if manifest["androidAbi"] not in abis:
        raise RuntimeError(f"Device ABI list {abis} does not match SDK {manifest['androidAbi']}")
    api = int(output(*command, "shell", "getprop", "ro.build.version.sdk"))
    if api < manifest["minApi"]:
        raise RuntimeError("Device Android API level is below the SDK minimum")
    remote = "/data/local/tmp/formulabuilder-" + uuid.uuid4().hex
    run(*command, "shell", "mkdir", remote)
    try:
        library = sdk / manifest["library"]
        for source in (library, executable, work / "link-probe", sdk / "tests/distribution/identity.json"):
            run(*command, "push", source, remote + "/" + source.name)
        run(*command, "shell", "chmod", "700", remote + "/consumer", remote + "/link-probe")
        run(*command, "shell", remote + "/link-probe")
        result = output(*command, "shell", remote + "/consumer", remote + "/" + library.name,
                        remote + "/identity.json")
        if "C++ packaged consumer passed" not in result:
            raise RuntimeError(f"Android consumer did not report success: {result}")
        print(result, flush=True)
        if unit_tests:
            run_unit_tests(command, remote, unit_tests, report, openssl)
    finally:
        # This path is generated here, never supplied by the user.
        run(*command, "shell", "rm", "-rf", remote)


def test_archive(archive, work, version, rid, tools, adb, serial, report=None, openssl=None):
    sdk = work / "unpacked"
    with tarfile.open(archive) as stream:
        stream.extractall(sdk, filter="data")
    manifest = validate(sdk, version, rid)
    check_exports(sdk, sdk / manifest["library"], tools)
    executable = compile_consumer(sdk, work, rid, tools)
    if serial:
        unit_tests = None
        if report:
            publish_aot("tests/FormulaBuilder.AotTests", rid, tools, work / "unit-tests",
                        f"-p:AndroidTestOpenSslDirectory={openssl.resolve()}")
            unit_tests = work / "unit-tests/publish/FormulaBuilder.AotTests"
        run_consumer(sdk, work, manifest, executable, adb, serial, unit_tests, report, openssl)
    else:
        print(f"{rid}: ELF, exports, 16 KB alignment and unpacked C/C++ link checks passed; runtime not tested")


def publish_aot(project, rid, tools, work, *properties):
    if platform.system() != "Linux" or platform.machine() != "x86_64":
        raise RuntimeError("Android Native AOT publication requires a Linux x64 build host")
    env = dict(os.environ, PATH=str(tools) + os.pathsep + os.environ["PATH"])
    run("dotnet", "publish", ROOT / project, "-c", "Release", "-r", TARGETS[rid][0],
        "--artifacts-path", work / "build", f"-p:CppCompilerAndLinker={tools / 'clang'}",
        f"-p:ObjCopyName={tools / 'llvm-objcopy'}", "-p:AotMsCodeCoverageInstrumentation=false",
        "-p:MsCodeCoverageInstrumentation=false", *properties, "-o", work / "publish", env=env)


def build(version, destination, rid, tools, adb, serial):
    work = destination / "work" / (rid + "-" + uuid.uuid4().hex)
    sdk = work / "sdk"
    sdk.mkdir(parents=True)
    files = output("git", "-C", ROOT, "ls-files", "--cached", "--others", "--exclude-standard",
                   "bindings", "tests/distribution").splitlines()
    for name in sorted(set(files)):
        source = ROOT / name
        if source.is_file():
            target = sdk / name
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(source, target)
    for name in ("LICENSE", "DISTRIBUTION.md", "Directory.Build.props"):
        shutil.copy2(ROOT / name, sdk)
    shutil.copy2(ROOT / "LICENSE", sdk / "bindings/rust/LICENSE")
    toml = sdk / "bindings/rust/Cargo.toml"
    toml.write_text(toml.read_text().replace('version = "0.1.0"', f'version = "{version}"'))
    compiler_rid, abi, _, _ = TARGETS[rid]
    publish_aot("src/FormulaBuilder.Native.Android", rid, tools, work, f"-p:Version={version}")
    relative = f"jniLibs/{abi}/libFormulaBuilder.Native.so"
    library = sdk / relative
    library.parent.mkdir(parents=True)
    shutil.copy2(work / "publish/FormulaBuilder.Native.so", library)
    manifest = dict(version=version, commit=output("git", "-C", ROOT, "rev-parse", "HEAD"),
                    abiVersion=1, rid=rid, compilerRid=compiler_rid, androidAbi=abi, minApi=API_LEVEL,
                    library=relative, sha256=hashlib.sha256(library.read_bytes()).hexdigest(),
                    requirements="Android API 21+; experimental .NET Native AOT; invariant globalization; C ABI (no JNI)")
    (sdk / "manifest.json").write_text(json.dumps(manifest, indent=2))
    archive = destination / f"FormulaBuilder-{version}-{rid}.tar.gz"
    with tarfile.open(archive, "w:gz") as stream:
        for entry in sdk.iterdir():
            stream.add(entry, arcname=entry.name)
    test_archive(archive, work, version, rid, tools, adb, serial)
    print(f"Android SDK: {archive}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--version", required=True)
    parser.add_argument("--rid", required=True, choices=TARGETS)
    parser.add_argument("--ndk", type=Path, default=os.environ.get("ANDROID_NDK_HOME"))
    parser.add_argument("--output", type=Path, default=ROOT / "artifacts/distribution")
    parser.add_argument("--test-package", type=Path)
    parser.add_argument("--adb", default="adb")
    parser.add_argument("--serial", help="Run consumers on an adb device/emulator that supports the SDK ABI")
    parser.add_argument("--unit-test-results", type=Path, help="Build and run shared Native AOT unit tests and save xUnit XML")
    parser.add_argument("--openssl", type=Path, help="Directory of matching Android OpenSSL 3 libraries for xUnit")
    args = parser.parse_args()
    if not re.fullmatch(r"(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-[0-9A-Za-z]+([.-][0-9A-Za-z]+)*)?", args.version):
        parser.error("Invalid release version")
    if not args.ndk:
        parser.error("Provide --ndk or ANDROID_NDK_HOME")
    if args.unit_test_results and not (args.test_package and args.serial and args.openssl):
        parser.error("--unit-test-results requires --test-package, --serial and --openssl")
    tools = toolchain(args.ndk)
    args.output.mkdir(parents=True, exist_ok=True)
    if args.test_package:
        work = args.output.resolve() / "work" / uuid.uuid4().hex
        test_archive(args.test_package.resolve(), work, args.version, args.rid, tools, args.adb, args.serial,
                     args.unit_test_results, args.openssl)
    else:
        build(args.version, args.output.resolve(), args.rid, tools, args.adb, args.serial)


if __name__ == "__main__":
    main()
