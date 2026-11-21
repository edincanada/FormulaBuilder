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

# Java → FormulaBuilder Native AOT example

`FormulaExample.java` calls a self-contained Native AOT shared library through the JDK 22+ Foreign Function & Memory API. It evaluates `(x + 2) * scale`, changes a parameter and evaluates again, checks error reporting, and releases its handle. No JNI bridge or third-party Java dependency is needed.

From the repository root on Windows x64, with a JDK 22+ on PATH and the Visual Studio C++ toolchain installed:

```powershell
dotnet publish samples/FormulaBuilder.Native -c Release -r win-x64 -p:PublishAot=true -o artifacts/native
javac --release 22 -d artifacts/java samples/java/FormulaExample.java
java --enable-native-access=ALL-UNNAMED -cp artifacts/java FormulaExample "$PWD/artifacts/native/FormulaBuilder.Native.dll"
```

This workspace also has a portable JDK under `artifacts/jdk`, downloaded for verification without changing PATH. To use it instead of a system installation:

```powershell
$jdkDirectory = Get-ChildItem -LiteralPath artifacts/jdk -Directory | Select-Object -First 1
$javaBin = Join-Path $jdkDirectory.FullName 'bin'
& "$javaBin/javac.exe" --release 22 -d artifacts/java samples/java/FormulaExample.java
& "$javaBin/java.exe" --enable-native-access=ALL-UNNAMED -cp artifacts/java FormulaExample "$PWD/artifacts/native/FormulaBuilder.Native.dll"
```

The portable JDK and compiled binaries are ignored build artifacts and are not part of a source checkout.

Expected output:

```text
(3 + 2) * 4 = 20.0
(10 + 2) * 4 = 48.0
Expected error: Unknown parameter 'unknown'. (Parameter 'name')
Released handle rejected correctly.
```

The exact error punctuation can vary between runtimes. Both the JVM and native library must have the same architecture. Build on the target OS. For Linux x64, publish with `-r linux-x64`; pass `artifacts/native/FormulaBuilder.Native.so` as the library path. macOS uses the `.dylib` extension.

The native project is an additional wrapper around the existing C# library; the smoke application is not involved. Its five exports are declared in [formulabuilder.h](../FormulaBuilder.Native/formulabuilder.h). The wrapper demonstrates JSON input and Double parameters/results. The core library's other scalar types and formats can be exposed by adding corresponding ABI functions. JSON parameters should declare `double` for this sample's setter. Inputs are explicit-length UTF-8 buffers; lengths exclude the trailing NUL.

Every API except `fb_last_error` returns 0 for success and 1 for failure. Read errors immediately on the same OS thread, before another API call clears them. `fb_last_error(NULL, 0)` returns required buffer capacity including NUL. Formula handles are positive opaque 64-bit tokens, validated in a managed table; they are not GC object addresses. Release each successful creation exactly once. Calls are serialized with a lock in this small wrapper. UTF-8 decoding allocates at the ABI boundary; the core evaluator still reuses its context buffers.

The Java example deliberately uses `Arena.global()` for the library lookup because Native AOT shared libraries do not support unloading. The confined arena owns only call buffers and is closed after the native formula is released. Callers must supply valid pointers and correctly sized buffers. Ordinary managed errors are caught at the boundary and returned as status codes.

References: [Java FFM API](https://docs.oracle.com/en/java/javase/22/docs/api/java.base/java/lang/foreign/package-summary.html), [Native AOT shared libraries](https://learn.microsoft.com/dotnet/core/deploying/native-aot/libraries).
