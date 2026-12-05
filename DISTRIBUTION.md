<!--
Copyright 2026 Ed Arvelaez

Licensed under the Apache License, Version 2.0 (the "License");
you may not use this file except in compliance with the License.
You may obtain a copy of the License at

    http://www.apache.org/licenses/LICENSE-2.0

Unless required by applicable law or agreed to in writing, software
distributed under the License is distributed on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
See the License for the specific language governing permissions and
limitations under the License.
-->

# Binaries and bindings

A tagged GitHub Release contains a managed NuGet package and DLL archive, a native-interoperability NuGet package, six platform SDK archives, a binding-source archive, Java binary/source JARs, a Rust crate, and SHA256SUMS. All assets share the tag version and source commit. Package registries are not published automatically.

## Supported packages

- `FormulaBuilder`: the existing managed API, targeting .NET 6 and .NET 8. It remains usable by managed and Native AOT applications.
- `FormulaBuilder.NativeInterop`: a .NET 8 C# wrapper plus native libraries under `runtimes/{rid}/native`. Publish your application with an explicit RID. Construct `FormulaBuilder.NativeInterop.NativeLibrary` with the absolute deployed native-library path. The wrapper has no dependency on the managed FormulaBuilder package.
- Platform SDK: `lib/FormulaBuilder.Native.dll`, `.so`, or `.dylib`, a reusable Java JAR, `bindings/`, executable consumer examples under `tests/distribution/`, formula documents, this guide, LICENSE and `manifest.json`.

Desktop RIDs are `win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64`. CI builds and runs each SDK on its matching host. Linux artifacts use glibc, not musl/Alpine; x64 is built on Ubuntu 22.04 and ARM64 on Ubuntu 24.04. The manifest records the supported baseline. macOS packages target macOS 15+. Native AOT bundles its runtime but still requires the documented OS libraries. Mobile and static libraries are outside these packages.

## Use the bindings

C++17: set `FormulaBuilder_DIR` to the unpacked `bindings/cpp` directory, call `find_package(FormulaBuilder CONFIG REQUIRED)` and link `FormulaBuilder::Cpp`. Include `<cpp/formulabuilder.hpp>`. Construct a shared `formulabuilder::api` with an absolute UTF-8 native-library path. `formula` and `registry` own their handles, are move-only, and release them on destruction. The binding loads exports dynamically; a Windows import library is unnecessary.

Rust: add `formulabuilder = { path = "/path/to/sdk/bindings/rust" }`. `Library::load(path)` loads the binary; `create_json` or `create_registry` returns owned handles. `Value` covers all six scalar types. `Drop` releases handles. No third-party crates are required. Handles are intentionally not Send/Sync: each worker creates its own Library and contexts.

Java 22+: put `lib/formulabuilder-VERSION.jar` on your classpath and run with `--enable-native-access=ALL-UNNAMED`. Create `io.formulabuilder.FormulaBuilder(Path)` and use try-with-resources for its Formula and Registry objects. `Scalar.of(BigDecimal)` supports exact .NET Decimal values: a 96-bit coefficient with scale 0..28. Larger values are rejected, not rounded. Bindings use the standard FFM API, without JNI.

C# native: reference `FormulaBuilder.NativeInterop`, publish with `dotnet publish -r YOUR_RID --self-contained false`, load the deployed native library, and use `using` on NativeFormula/NativeRegistry. `Scalar.From` supports bool, int, long, float, double and decimal. Treat handles as single-owner objects; do not race calls with Dispose.

C# managed: reference `FormulaBuilder`. No native binding is required; use the existing managed API directly. Raw managed DLLs are also available in the managed archive, grouped by target framework.

See each language's standalone consumer in `tests/distribution` for executable code. Registration supports JSON, XML and YAML collections through every binding; register dependencies before compiling. Each compiled handle owns an independent evaluation context and survives registry release. Use a separate context per worker. C++/Java/C# registry operations can register concurrently, but disposal must not race operations. A sequence of parameter assignments plus evaluation is not atomic.

## ABI contract and compatibility

`bindings/c/formulabuilder.h` is the canonical ABI contract. `fb_abi_version()` returns 1. ABI 1 retains all original Double exports and adds typed `fb_set_value` / `fb_evaluate_value`. Compatible exports can be added without incrementing the ABI; incompatible layout, signature or semantic changes require a new ABI and a major package version. All exports use C calling convention, fixed-width types and explicit-length strict UTF-8. Status 0 means success; status 1 means failure. Read `fb_last_error` immediately on the same OS thread. Version queries do not change the last error.

`fb_value` is a 24-byte native-endian structure with offsets type=0, flags=4, low=8, high=16. Type tags are Boolean=0, Int32=1, Int64=2, Single=3, Double=4, Decimal=5. The header documents exact bit representations and reserved fields. Floating point must be finite. Decimal preserves the full 96-bit coefficient, sign and scale without passing through floating point. Callers provide valid pointers and capacities; the ABI cannot validate arbitrary pointer addresses.

Release each successful handle creation exactly once. Registry release must follow completion of its registry operations. Native libraries remain loaded for process lifetime: Native AOT does not support unloading. Wrappers intentionally do not call dlclose/FreeLibrary. Close/dispose handles before process exit.

The native API supports serialized formula construction, built-in operations, formula-backed operations, registry registration, compilation and typed evaluation. Arbitrary managed delegate operations, custom serializer objects and the managed expression object model are not exported as native callbacks or classes. The managed package retains its full API.

## Build and verify locally

Install .NET SDK 10 (and .NET 6/8 runtimes/targeting packs), Python, JDK 22+, CMake, a stable Rust toolchain and the target platform's Native AOT prerequisites. Windows needs Visual Studio C++ build tools, Linux clang/zlib development packages, macOS Xcode command-line tools. Run from the repository root in PowerShell 7:

```powershell
./scripts/Build-Distribution.ps1 -Version 1.2.3 -RuntimeIdentifier win-x64
./scripts/Test-Distribution.ps1 -PackagePath artifacts/distribution/FormulaBuilder-1.2.3-win-x64.zip
# Local single-platform assembly; use the default RID list for the complete release.
./scripts/Complete-Distribution.ps1 -Version 1.2.3 -RuntimeIdentifiers win-x64
```

Build-Distribution publishes once, runs the established Java/Python ABI smoke suite against that binary, packages it, unpacks the archive, and builds/runs C++, Rust, Java and C# native consumers against the unpacked SDK. Consumers check every scalar type, missing/unknown parameters, and registry/formula lifetimes. C# checks restore a local NuGet package and publish for the host RID to verify native asset selection. Complete-Distribution requires packages from the same commit, assembles the multi-RID NuGet package, checks managed consumers on both TFMs, rechecks native NuGet consumption on its host, and generates checksums. Use an empty release output directory for each assembly.

## GitHub workflow

`validate.yml` reuses `validation.yml` for the existing checks and `distribution.yml` for the six SDK builds and consumer checks. Successful SDK archives are available as Actions artifacts for development builds. A PR does not publish releases.

Push an existing annotated or lightweight tag `vMAJOR.MINOR.PATCH` (or a prerelease such as `v1.2.3-rc.1`) to run `release.yml`. It validates and builds that tagged commit, gathers all six tested SDKs, assembles and checks packages, then creates a GitHub Release with those exact files. Prerelease versions create prereleases. Only the final publication job has `contents: write`. A manual run creates a draft release and requires an existing matching tag. No binaries are rebuilt after package verification. NuGet.org, Maven Central, crates.io and vcpkg/Conan publication can be added later without changing the ABI or archive format.
