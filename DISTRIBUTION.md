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

A tagged GitHub Release contains a managed NuGet package and DLL archive, a native-interoperability NuGet package, six desktop SDK archives, two Android SDK archives and an iOS XCFramework SDK, a binding-source archive, Java binary/source JARs, a Rust crate, and SHA256SUMS. All assets share the tag version and source commit. Package registries are not published automatically.

## Supported packages

- `FormulaBuilder`: the existing managed API, targeting .NET 6 and .NET 8. It remains usable by managed and Native AOT applications.
- `FormulaBuilder.NativeInterop`: a .NET 8 C# wrapper plus native libraries under `runtimes/{rid}/native`. Publish your application with an explicit RID. Construct `FormulaBuilder.NativeInterop.NativeLibrary` with the absolute deployed native-library path. The wrapper has no dependency on the managed FormulaBuilder package.
- Platform SDK: `lib/FormulaBuilder.Native.dll`, `.so`, or `.dylib`, a reusable Java JAR, `bindings/`, executable consumer examples under `tests/distribution/`, formula documents, this guide, LICENSE and `manifest.json`.

Desktop RIDs are `win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64`. CI builds and runs each SDK on its matching host. Linux artifacts use glibc, not musl/Alpine; x64 is built on Ubuntu 22.04 and ARM64 on Ubuntu 24.04. The manifest records the supported baseline. macOS packages target macOS 15+. Native AOT bundles its runtime but still requires the documented OS libraries. Android has separate ARM64/x64 SDKs; iOS has an XCFramework SDK. Static libraries are outside these packages.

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

`validate.yml` runs the shared validation and SDK workflows on pull requests and pushes to development branches. Successful SDK archives are available as Actions artifacts. A push to the release branch (`main`) runs the same checks in `release.yml`, then assembles and verifies the complete `release-assets` artifact, including both Android SDKs and `SHA256SUMS`. Branch builds use `0.0.0-ci.<run number>` versions and stay in GitHub Actions.

Push an annotated or lightweight tag `vMAJOR.MINOR.PATCH` (or a prerelease such as `v1.2.3-rc.1`) to run `release.yml`. It validates and builds that tagged commit, gathers all desktop, Android and iOS SDKs, assembles and checks packages, then publishes those exact files in the public [FormulaBuilder-Release repository](https://github.com/edincanada/FormulaBuilder-Release). When a mutable release already exists for the version, a tag push uploads the new files, removes assets absent from the new build, and refreshes the title and release notes. Prerelease tags publish as prereleases. A manual run creates or refreshes a draft release and requires an existing matching source tag. No binaries are rebuilt after package verification. NuGet.org, Maven Central, crates.io and vcpkg/Conan publication can be added later without changing the ABI or archive format.

## Android native SDKs

`FormulaBuilder-VERSION-android-arm64.tar.gz` contains `jniLibs/arm64-v8a/libFormulaBuilder.Native.so` for devices; `FormulaBuilder-VERSION-android-x64.tar.gz` contains `jniLibs/x86_64/libFormulaBuilder.Native.so` for x64 devices and emulators. Both require Android API 21 or later, use invariant globalization, and include the public C header, C++/Rust binding sources, consumer examples and a version/commit/hash manifest. ELF load segments are aligned for 16 KB pages. These are Android Bionic binaries; the desktop `linux-arm64`/`linux-x64` glibc libraries cannot substitute for them.

The exporter targets .NET 10, pins its Native AOT compiler/runtime to 10.0.14, and shares the existing native exports. Android Native AOT remains experimental upstream; see the [.NET 10 Bionic build instructions](https://github.com/dotnet/runtime/blob/release/10.0/src/coreclr/nativeaot/docs/android-bionic.md). The compiler RIDs are `linux-bionic-arm64`/`linux-bionic-x64`, while archive names use Android platform names. No Android workload is needed to build these native libraries.

Copy the unpacked `jniLibs` directory to your Android app's `app/src/main/jniLibs` directory. Merge both SDK directories to ship both ABIs. Include `bindings/c/formulabuilder.h` from your NDK code and link the shared library, or use the C++ wrapper with the absolute installed native-library path. Rust consumers can use `bindings/rust` and `Library::load` with that path. Keep the library loaded for process lifetime. Java/Kotlin callers need a JNI adapter; the included desktop Java FFM binding/JAR does not run on Android. .NET Android/MAUI apps should reference the managed `FormulaBuilder` package directly. The desktop `FormulaBuilder.NativeInterop` NuGet does not bundle Android libraries.

Build on Linux x64 with .NET SDK 10, Python 3.12+, Git and Android NDK r27c (`27.2.12479018`):

```sh
python3 scripts/build_android_distribution.py --version 1.2.3 --rid android-arm64 --ndk "$ANDROID_HOME/ndk/27.2.12479018"
python3 scripts/build_android_distribution.py --version 1.2.3 --rid android-x64 --ndk "$ANDROID_HOME/ndk/27.2.12479018"
# Run the already packaged library on a matching connected device/emulator:
python3 scripts/build_android_distribution.py --version 1.2.3 --rid android-x64 --ndk "$ANDROID_HOME/ndk/27.2.12479018" --test-package artifacts/distribution/FormulaBuilder-1.2.3-android-x64.tar.gz --serial emulator-5554
```

The builder unpacks each archive, verifies its ELF architecture, exported C ABI and 16 KB alignment, compiles the existing C++ consumer from the archive, and links a separate C ABI probe against the packaged library. The C++ consumer checks all six scalar types, missing/unknown parameters and registry/formula lifetimes. CI runs both consumers and the shared FormulaBuilder xUnit suite for each ABI on an API 35 Google APIs emulator. The emulator runs x64 directly and ARM64 through Android's native bridge. The jobs upload their xUnit XML results and make the SDKs available for assembly after the tests pass. To run on a physical ARM64 device, pass its adb serial with `--serial` and select the `android-arm64` SDK.

To include the shared unit suite in a local package check on Linux x64, add `--unit-test-results artifacts/android-tests/tests.xml --openssl /path/to/android-openssl` to the `--test-package` command. The directory must contain `libssl.so` and `libcrypto.so` from an OpenSSL 3 build for the selected Android ABI. The Android job in `.github/workflows/distribution.yml` shows how to build these with the pinned NDK. xUnit uses these libraries to generate test IDs. The SDK archives and release assets contain only the SDK files.

Release assembly requires both archives by default, verifies their version, commit, architecture and checksum, and includes both in `SHA256SUMS`. An explicit desktop-only `-RuntimeIdentifiers` list remains available for local previews.

Configure publication once:

1. Initialize `edincanada/FormulaBuilder-Release` with a commit, such as a README. Releases need a commit to tag in that repository.
2. Give the fine-grained personal access token access to `edincanada/FormulaBuilder-Release` with **Contents: Read and write** repository permission.
3. In the private source repository, open **Settings > Secrets and variables > Actions > New repository secret**. Name it `RELEASE_REPO_TOKEN` and paste the token as its value. Store the token only as a secret.

Only the final publication step receives this token. The workflow's built-in token retains `contents: read`. The public version tag is created against the public repository's default-branch commit; the private source history is never pushed there. Release notes and SDK manifests record the source commit used to build the binaries. The public repository's automatically generated source archives contain its own documentation history; consumers should download the uploaded SDKs and packages.

To rebuild an existing tag as a draft, open **Actions > Release > Run workflow**, select a branch with the release workflow compatible with that tag, and enter the tag. The current workflow expects the tag to include the Android test runner described above. GitHub requires the workflow with `workflow_dispatch` on the source repository's default branch for manual runs. To update an already published version, push the source tag pointing to a commit that includes the updated release workflow. Rerunning a previous run uses its original commit and workflow.

## iOS device and simulator SDK

`FormulaBuilder-VERSION-ios.tar.gz` contains `FormulaBuilder.xcframework`, the public C header and module map, the binding sources and consumer examples, a local Swift package manifest, and a version/commit/hash manifest. It includes `ios-arm64` for devices and a universal simulator framework containing `iossimulator-arm64` and `iossimulator-x64`. Minimum deployment target is iOS 15. The exporter targets .NET 10 and shares the desktop export implementation; the core's net6.0/net8.0 managed targets and desktop exporter are unchanged.

In Xcode, add the XCFramework to your application and select **Embed & Sign**. Import `FormulaBuilder` from Swift or include `formulabuilder.h` from C/C++. Alternatively add the unpacked archive as a local Swift package. Device signing uses the consuming application's signing identity; the distributed framework is ad-hoc signed. Build and simulator slices are distinct; a macOS ARM64 library cannot substitute for either.

The existing C++, Rust and C# native wrappers accept the absolute embedded framework executable path: `Bundle.main.privateFrameworksPath + "/FormulaBuilder.framework/FormulaBuilder"`. C++ and Rust callers use the same ABI and owned-handle APIs as desktop. Java's desktop FFM/JAR requires a JVM and is not an iOS runtime integration. .NET iOS/MAUI applications should normally reference the managed `FormulaBuilder` package and let the application AOT compile it, rather than embed a second .NET runtime. The desktop `NativeInterop` NuGet does not automatically embed the XCFramework.

Build on macOS with Xcode, an installed iOS simulator runtime, .NET SDK 10, Python 3.12+ and the supported Native AOT runtime packs:

```sh
python3 scripts/build_ios_distribution.py --version 1.2.3
```

The GitHub iOS job builds all three RIDs with Release optimization and coverage instrumentation disabled, checks binary architectures, builds a device-side C link probe, packages the XCFramework, then unpacks the archive and runs the existing C++ consumer inside a simulator app. This tests every scalar type, missing/unknown parameter errors, and registry/formula lifetimes against the exact distributed simulator framework. A second Intel macOS job downloads the same SDK archive and repeats the consumer on an x64 simulator, without rebuilding its binaries. Both simulator architectures must pass before release assembly. Rust bindings are compile-checked for all three iOS targets. A device binary is built and link-checked; physical-device execution and provisioning are not part of hosted CI. The release assembly requires this archive by default, verifies the slice hashes and includes it in SHA256SUMS. Pass an explicit desktop-only `-RuntimeIdentifiers` list when assembling a local desktop preview.
