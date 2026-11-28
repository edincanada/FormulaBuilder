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

# Parallel Java and Python Native AOT smoke tests

Run from the repository root with PowerShell 7, .NET 8 SDK, a JDK 22+ and Python 3.10+ on PATH, plus the native compiler/linker for your OS:

```powershell
./scripts/Test-NativeInterop.ps1
```

The script detects the host RID. Use `-RuntimeIdentifier win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, `osx-x64`, or `osx-arm64` explicitly when needed. Build and execute on the matching OS and architecture, with matching Java and Python installations. Windows requires Visual Studio C++ build tools; Linux needs `clang` and `zlib1g-dev`; macOS needs Xcode command-line tools. These are the desktop targets in the [.NET 8 Native AOT support table](https://learn.microsoft.com/dotnet/core/deploying/native-aot/). Mobile targets need different packaging and are outside this desktop C ABI smoke suite.

GitHub Actions configures all six RIDs as independent native interop jobs. The existing managed and Native AOT unit-test/coverage jobs remain separate. Configured CI targets do not imply they have already passed on every platform; local verification is reported separately.

CI uses Microsoft Build of OpenJDK 25, which provides native x64 and ARM64 builds for Windows, Linux and macOS, including the Windows ARM64 target where Temurin 25 could not be resolved. See the [Microsoft JDK download matrix](https://learn.microsoft.com/java/openjdk/download). Local runs can use any compatible JDK 22+ matching the native library's architecture.

The runners [FormulaSmoke.java](../java/FormulaSmoke.java) and [formula_smoke.py](../python/formula_smoke.py) use only their languages' standard libraries. Java uses FFM and Python uses `ctypes.CDLL`, which releases the GIL during native calls. All formula parsing, registration, compilation and evaluation run inside the published Native AOT shared library with reflection disabled.

Each runner creates three registries, one per format. Eight workers concurrently read and register the seven files in each format into the corresponding shared registry. A completion barrier precedes compilation, since dependencies cross file boundaries. Registry registration/compilation use `OperationRegistry` synchronization. Evaluation uses independent native context handles; the handle-table lock is held only for lookups, and per-context locks allow different contexts to evaluate concurrently. Stop registry operations before releasing a registry; compiled contexts can outlive it. Release every registry and context exactly once. A sequence of parameter assignments and evaluation belongs to a single worker.

By default, 16 cases × 3 formats × 8 repetitions produce **384 JSON lines per language**, for 768 independently checked results per platform. Newton cases each reuse their context for eight successive approximations, feeding each result into `x`. Repeated tasks use separate contexts and exercise the same registered operation concurrently. Increase load with `-Repetitions 32`.

| Collection file in each format | Equations | Cases / independent reference |
| --- | --- | --- |
| `algebra` | Quadratic `a*x²+b*x+c`; discriminant `b²-4ac` | Positive and negative coefficients/inputs |
| `roots` | Both quadratic roots `(-b ± sqrt(discriminant))/(2a)` | Calls `algebra.discriminant` across files; roots 2 and 1 |
| `minors`, `matrix` | General 2×2, 3×3 and 4×4 determinants by first-row cofactor expansion | Dense (24), duplicate-row singular (0), identity (1), row-swap (-24); exact rational Gaussian elimination oracle |
| `approximation` | Newton square-root step `(x+s/x)/2`; degree-seven sine Taylor polynomial `x-x³/6+x⁵/120-x⁷/5040` | Eight iterations for sqrt(2) and sqrt(9), checked against `math.sqrt`; ±0.5 checked against `math.sin` |
| `statistics` | Gaussian density `exp(-((x-mu)/sigma)²/2)/(sigma*sqrt(2*pi))` | Standard center and shifted/scaled distribution |
| `applications` | Compound growth `P*(1+r/n)^(n*t)`; law-of-cosines side | `exp/log1p` growth reference; Cartesian `hypot` distance reference |

Equation references: [NIST Newton iteration](https://dlmf.nist.gov/3.8#i), [Johns Hopkins determinant notes](https://math.jhu.edu/~wsw/S18/201/s2017/DET.pdf). These references are documentation only; running the tests never downloads mathematical data.

[cases.tsv](cases.tsv) contains inputs, iteration counts, and feedback parameter names. It is shared by both runners and the validator, so Java needs no JSON/YAML parsing dependency. Formula documents are ordinary collections using the existing library schema, stored under `fixtures/json`, `fixtures/xml`, and `fixtures/yaml`. Regenerate them through the actual C# serializers:

```powershell
dotnet run --project samples/FormulaBuilder.SmokeFixtures -c Release -- samples/smoke/fixtures
./scripts/Update-LicenseHeaders.ps1
dotnet run --project samples/FormulaBuilder.SmokeFixtures -c Release -- samples/smoke/fixtures --check
```

The fixture check ignores only license comments and line endings, and fails on stale definitions. The script publishes `FormulaBuilder.Native` separately for the host RID, runs native ABI/validator regression checks, preserves the original Java error/lifetime example, compiles the parallel Java runner, runs both languages, captures stdout, and validates each capture with [validate_native_smoke.py](../../scripts/validate_native_smoke.py).

Runner stdout contains only result records. Failures go to stderr and produce a nonzero exit code. For example:

```json
{"language":"java","format":"json","case":"quadratic_positive","sample":0,"iterations":1,"result":25.0}
```

Captures are saved as `artifacts/native-interop/<rid>/java-results.jsonl` and `python-results.jsonl`, and uploaded by CI even on failure. The validator requires every `(format, case, sample)` exactly once, matching language/iteration counts, finite numbers and independent expected values. It rejects malformed JSON, duplicate fields/results, missing rows and incorrect results. Most cases use `1e-12` absolute/relative tolerances; compound growth allows `1e-10` absolute error, and Taylor sine allows `6e-9` absolute truncation error at ±0.5. Approximation cases are checked against the actual target functions.

To inspect raw stdout or validate a capture separately after publication:

```powershell
java --enable-native-access=ALL-UNNAMED -cp artifacts/native-interop/win-x64/java FormulaSmoke "$PWD/artifacts/native-interop/win-x64/FormulaBuilder.Native.dll" samples/smoke 8
python -B samples/python/formula_smoke.py artifacts/native-interop/win-x64/FormulaBuilder.Native.dll samples/smoke 8
python -B scripts/validate_native_smoke.py artifacts/native-interop/win-x64/python-results.jsonl --language python --smoke-directory samples/smoke --repetitions 8
```

Use `.so` on Linux or `.dylib` on macOS. `-JavaHome <JDK path>`, `-Python <executable>`, and `-ResultsDirectory <path>` configure the script without changing PATH.
