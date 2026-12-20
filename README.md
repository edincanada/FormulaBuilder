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

# FormulaBuilder

A C# 10 library for creating, loading, saving, and repeatedly evaluating typed scalar formulas. Targets `net6.0` and `net8.0`; the .NET 8 assembly can be consumed by newer .NET applications, including Native AOT applications.

The runtime library has **no third-party package dependencies, LINQ, reflection calls, `dynamic`, expression-tree compilation, assembly scanning, or reflective serializers**. Operations are explicitly registered delegates or formula definitions. JSON uses `Utf8JsonReader`/`Utf8JsonWriter`; XML uses `XmlReader`/`XmlWriter`; YAML uses a schema-oriented reader/writer in this repository. These are ordinary BCL token APIs, rather than object serializers. Test discovery and coverage packages are development dependencies only and are not shipped with the library.

Open [the HTML developer documentation](docs/index.html) directly in your browser for usage and extension guides, a searchable reference for all 61 operations, C#/JSON/XML/YAML examples, and six nested-formula recipes. The [downloadable example bundle](docs/examples.zip) contains the complete programs and equivalent serialized documents. Everything works offline.

Regenerate the documentation with `./scripts/Build-Documentation.ps1`; use `./scripts/Build-Documentation.ps1 -Check` to detect stale output, verify every registered operation has examples, validate all serialization round trips against expected results, and compile/execute the documented C# programs. Authoring sources are under `tools/FormulaBuilder.Documentation`; generated HTML is committed under `docs`.

For Java/native interop, see the [runnable Java example](samples/java/README.md). The separate `src/FormulaBuilder.Native` project publishes a Native AOT shared library with a versioned C API; JDK 22+ calls it through its built-in Foreign Function & Memory API, without the smoke application or a JNI bridge.

The [parallel Java and Python smoke suite](samples/smoke/README.md) loads 21 JSON/XML/YAML collection files, registers formulas concurrently, and evaluates quadratics, a general 4×4 determinant, Newton iterations, Taylor sine, Gaussian density, compound growth and the law of cosines concurrently. Run `./scripts/Test-NativeInterop.ps1` to publish the host's Native AOT shared library and validate both runners' JSON-lines stdout. CI configures Windows, Linux and macOS on x64 and ARM64.

## Binaries and language bindings

See [distribution and binding instructions](DISTRIBUTION.md) for managed DLLs, Native AOT shared libraries, C++, Rust, Java and C# bindings, local package checks and tagged GitHub Releases. The guide includes Android ARM64 and x64 SDKs and the iOS device and simulator XCFramework.

## Load and evaluate

Add a project reference to `src/FormulaBuilder/FormulaBuilder.csproj`. The files in [examples](examples) show the same addition formula in all three formats, matching the structure in the original request.

```csharp
using System.IO;
using FormulaBuilder;
using FormulaBuilder.Serialization;

var serializer = new JsonFormulaSerializer();
Formula formula = serializer.Deserialize(File.ReadAllText("examples/add.json"));
CompiledFormula compiled = formula.Compile();
EvaluationContext context = compiled.CreateContext();

context.SetParameter("left_op", FormulaValue.From(2));
context.SetParameter("right_op", FormulaValue.From(3.5d));
FormulaValue result = context.Evaluate(); // Single: 5.5

context.SetParameter("left_op", FormulaValue.From(10));
result = context.Evaluate(); // Single: 13.5
```

`Compile` creates an immutable interpreter plan and resolves operations and parameter slots. It generates no code. Share a compiled formula across threads with a separate context for each concurrent caller. Contexts must not be used concurrently. Registries default to unsynchronized access: configure them before concurrent reads or compilation. Opt in at construction with `new OperationRegistry(threadSafe: true)` or `new FormulaSerializerRegistry(threadSafe: true)`, or use either registry's `CreateDefault(threadSafe: true)` overload. This synchronizes registration and resolution; operation registries also synchronize complete compilations through either compilation entry point. Batch formula registration is published as a whole. Required dependencies must be registered before compilation acquires the lock. The default mode allocates no lock object and acquires no locks, adding only a synchronization check per registry operation. Evaluation does not access registry locks in either mode. Custom operation delegates and resolved serializers remain responsible for their own thread safety. Parameter and operation names are case sensitive; format names are case insensitive.

Reuse contexts to avoid allocations. Resolve `compiled.GetParameterIndex(name)` once and call `SetParameter(index, value)` to avoid repeated name lookups. Successful built-in evaluation and parameter updates allocate no managed memory after context creation. Parsing, serialization, compilation, context creation, and exceptional failures allocate. Caller-provided operations/formats own their allocation and AOT behavior. Median uses allocation-free rank selection, with O(n²) time; other aggregate operations are O(n).

## Create and serialize

Expressions are immutable. Constants store unboxed values, parameters declare runtime inputs, and operations contain nested expression operands.

```csharp
var formula = new Formula(new OperationExpression("arithmetic", "multiply",
    new OperationExpression("arithmetic", "add",
        new ParameterExpression("x", FormulaType.Double),
        new ConstantExpression(FormulaValue.From(2d))),
    new ConstantExpression(FormulaValue.From(3d))));

string json = new JsonFormulaSerializer().Serialize(formula);
string xml = new XmlFormulaSerializer().Serialize(formula);
string yaml = new YamlFormulaSerializer().Serialize(formula);
```

## Types and conversions

| Document type | C# type | FormulaType |
| --- | --- | --- |
| `bool` | `bool` | Boolean |
| `int` | `int` | Int32 |
| `long` | `long` | Int64 |
| `float` | `float` | Single |
| `double` | `double` | Double |
| `decimal` | `decimal` | Decimal |

Input aliases `boolean`, `int32`, `int64`, and `single` are also accepted. There are no strings, arrays, dates, complex numbers, null values, or implicit Boolean/numeric conversions. Statistical operations accept a variable number of scalar expressions.

Numeric promotion is ordered `Int32 < Int64 < Single < Double < Decimal`. This is a documented precedence rule, **not a promise that every upcast is lossless**: for example, large integers lose precision in Single/Double and Double can exceed Decimal's range. Use Decimal operands for exact decimal arithmetic. Integer and Decimal arithmetic remain in their own types. Integer division truncates toward zero; integer/decimal overflow throws. Floating-point values must be finite; NaN, infinity, invalid math domains, division by zero, and nonfinite results are errors.

A parameter converts its assigned value to its declared type. `accepts_upcasting` defaults to `true`; `accepts_downcasting` defaults to `false`. Set both explicitly for strict contracts. Downcasts may round floating-point values or truncate fractional integers, but overflow is always checked. Repeated declarations of the same parameter must have identical types and conversion flags. Assignment conversion errors are reported immediately; missing parameters in an evaluated branch fail at evaluation. Unselected lazy branches do not require parameter values.

An operation's natural result type applies unless `return_settings` is supplied. Arithmetic, sum, min, max, and clamp promote their operands. Transcendentals, mean, median, variance, and standard deviation return Double. Count/sign return Int32; comparisons and logical operations return Boolean. Rounding preserves the input type.

```json
"return_settings": { "mode": "highest_precision_operand" }
```

This converts the **finished result** to the highest promoted operand type. It considers operand values after parameter conversion, not the original caller inputs. It can intentionally truncate a mean to an integer. For an operation with no operands it preserves the natural result type. For `logical.if`, it uses only the selected branch. Boolean/numeric conversion remains prohibited.

```json
"return_settings": { "mode": "fixed", "type": "decimal" }
```

Fixed mode converts the finished result to the named type, allowing numeric upcasts and downcasts. Return settings do not change the operation's intermediate arithmetic: to compute `5 / 2` as `2.5`, supply floating-point or Decimal operands rather than integers.

## Built-in operations

| Namespace | Operations |
| --- | --- |
| `constant` | `pi`, `e`, `tau` (zero operands) |
| `arithmetic` | `add`, `subtract`, `multiply`, `divide`, `remainder`, `negate`, `abs`, `sign`, `power`, `sqrt`, `cbrt`, `exp`, `log`, `log2`, `log10`, `floor`, `ceiling`, `truncate`, `round`, `min`, `max`, `clamp` |
| `comparison` | `equal`, `not_equal`, `less`, `less_or_equal`, `greater`, `greater_or_equal` |
| `logical` | `and`, `or`, `not`, `xor`, `if` |
| `trigonometry` | `sin`, `cos`, `tan`, `asin`, `acos`, `atan`, `atan2`, `sinh`, `cosh`, `tanh`, `asinh`, `acosh`, `atanh`, `to_radians`, `to_degrees` |
| `statistical` | `count`, `sum`, `mean`, `median`, `min`, `max`, `variance`, `variance_sample`, `stddev`, `stddev_sample` |

Trigonometry uses radians; `atan2` takes `(y, x)`. `log(x)` is natural logarithm; `log(x, base)` supplies a base. `round(value[, digits])` uses midpoint-to-even and an integer digits operand (0–15 for Single/Double, 0–28 for Decimal). `clamp(value, minimum, maximum)` rejects inverted bounds.

`add` and `multiply` require at least two operands. Aggregates/min/max require at least one; sample variance/deviation require at least two. Mean and variance use incremental algorithms; all statistical results still have the limits of Double arithmetic. `variance`/`stddev` use the population denominator; `_sample` uses n−1. `and` and `or` evaluate operands left to right with short circuiting. `if(condition, trueExpression, falseExpression)` evaluates only one branch. `xor` is eager. Equality compares Boolean pairs or promoted numeric pairs; it does not apply an epsilon.

## Formula operations and serialization

Reusable formulas are named operations with an ordered parameter signature and an expression body. Invoke them with the same `namespace`, `operation`, and `operands` structure as built-ins. Serialize arrays or lists of definitions directly; definitions can share a namespace or use different namespaces.

The [quadratic JSON](examples/quadratic-formulas.json), [XML](examples/quadratic-formulas.xml), and [YAML](examples/quadratic-formulas.yaml) documents each contain `roots.positive`, which calls `math.discriminant`. Load and run one as follows:

```csharp
var serializer = FormulaSerializerRegistry.CreateDefault().ResolveCollection("json");
var formulas = serializer.DeserializeFormulas(File.ReadAllText("examples/quadratic-formulas.json"));
var operations = OperationRegistry.CreateDefault();
operations.RegisterFormulas(formulas);
var context = operations.Compile("roots", "positive").CreateContext();
context.SetParameter("a", FormulaValue.From(1d));
context.SetParameter("b", FormulaValue.From(-3d));
context.SetParameter("c", FormulaValue.From(2d));
Console.WriteLine(context.Evaluate()); // 2
string saved = serializer.SerializeFormulas(formulas);
```

Use `new FormulaOperationDefinition(namespace, name, body, parameters, defaultReturnSettings?)` and `RegisterFormula` to register an individual definition. `parameters` is an ordered array of `ParameterExpression` declarations. Operand positions bind to that order. Arguments are evaluated once eagerly, converted using those declarations, and stored in local parameter slots. Repeated parameter references in the body must match their declaration; undeclared parameters are rejected. Definition return settings apply unless the invocation overrides them; otherwise the body's natural result type is preserved.

JSON/YAML documents contain an array of definitions with `namespace`, `name`, `parameters`, `body`, and optional `return_settings`. XML uses a `<formulas>` root containing `<formula>...</formula>` elements; signatures use `<parameters><parameter>...</parameter></parameters>`. Each definition includes its own namespace explicitly.

Registration is atomic and rejects duplicate operation identities across formula and delegate operations. Dependencies resolve during compilation, so files and definitions may be registered in any order. Register all required formulas before compiling. Missing operations and circular dependencies fail compilation. Calls retain their operation identities when serialized; loading does not read other files or URLs. Node/depth limits apply across expanded calls during compilation, and collection document node limits include every definition, parameter declaration, and body. Compiled plans retain resolved definitions and allocate execution storage per context, supporting independent concurrent contexts and zero-allocation warmed evaluation.

Existing single-formula documents and `IFormulaSerializer` implementations remain supported. Collection support is available through `IFormulaCollectionSerializer`, implemented by all three built-in formats.

## Add an operation

```csharp
OperationRegistry operations = OperationRegistry.CreateDefault();
operations.Register(new OperationDefinition("custom", "square", 1, 1,
    static args => FormulaValue.From(args[0].AsDouble() * args[0].AsDouble())));

var formula = new Formula(new OperationExpression("custom", "square",
    new ParameterExpression("x", FormulaType.Double)));
var compiled = formula.Compile(operations);
```

The evaluator receives a `ReadOnlySpan<FormulaValue>` backed by context storage. It must not retain that span. Validate numeric/Boolean requirements inside the evaluator; arity is validated during compilation. Definitions can provide default return settings. `EvaluationStrategy.And`, `Or`, and `Conditional` opt into interpreter-provided lazy semantics; these strategies use the interpreter's logical behavior instead of invoking the delegate. Use the default eager strategy for custom calculations. Registration rejects duplicate names. Deserialization preserves operation names without invoking or resolving them, so a custom operation can round-trip before its registry is supplied to `Compile`.

## Add a format

Implement `IFormulaSerializer` (`Format`, `Serialize`, `Deserialize`) using the public expression model, then register an instance:

```csharp
var formats = FormulaSerializerRegistry.CreateDefault();
formats.Register(new MyFormulaSerializer());
string document = formats.Resolve("my-format").Serialize(formula);
```

Custom formats do not need to register CLR types or modify the evaluator. Honor `FormulaLimits` in custom readers/writers and avoid reflective APIs for AOT use.

## Document structure and limits

The document root is an expression. Operations have `namespace`, `operation`, `operands`, and optional `return_settings`. Parameters have `name`, `type`, and optional conversion flags. Constants have `type` and `value`, e.g. `{ "type": "decimal", "value": 0.125 }`. Values are written as JSON numbers/Booleans, with type metadata preserving the exact scalar type. Numeric parsing uses invariant culture. Unknown/duplicate fields and unknown types/modes are rejected.

XML uses `<formula>` as the root, child elements for fields, and repeated `<operand>` elements inside `<operands>`. It has no attributes or XML namespaces; DTDs and external entities are prohibited.

YAML supports block mappings/sequences (including indentless sequences), flow mappings/sequences over one or multiple lines, comments, plain scalars, single quotes with doubled apostrophes, JSON-compatible double quotes, and an optional `---`/`...` document boundary. Emitted YAML uses quoted strings. It deliberately rejects tags, anchors, aliases, directives, multiline scalar syntax (`|`/`>`), null values, and multiple documents. This is a **formula-oriented YAML subset**, not a general-purpose YAML implementation.

Default limits: 64 expression levels, 10,000 expression nodes, 1,024 operands per operation, and 1,048,576 document characters. Supply `FormulaLimits` to serializers and `Compile` to change them (depth cannot exceed 256). Readers also bound syntax depth/node counts. Serialization uses temporary syntax storage; the document character limit is checked after output construction. These limits constrain ordinary inputs but are not a streaming memory quota. Compile validates operation availability, arity, parameter consistency, and structural limits. `FormulaException` reports document/compilation/evaluation errors; invalid API arguments and parameter conversions use normal .NET exceptions. Evaluation wraps arithmetic/type errors and preserves their inner exceptions; arbitrary exceptions thrown by custom delegates propagate.

## Build, test, coverage, and AOT

Run `./scripts/Update-LicenseHeaders.ps1` with PowerShell 7 and Git to add or repair Apache 2.0 headers, or add `-Check` to report differences without writing files (CI uses this mode). The copyright year comes from each file's local filesystem last-modified date, not the current year or Git history. Updates preserve the last-modified timestamp, encoding/BOM, and existing line endings. A fresh checkout gives files new filesystem dates; run the updater after checkout when the year changes.

In VS Code, press `Ctrl+Shift+P`, choose **Tasks: Run Task**, then **Copyright: Check headers**. The task runs the checker with `-Check` and displays its results in the terminal.

The updater includes tracked and new nonignored files: C#, Java, Python, C headers, JavaScript, CSS, PowerShell, C# `.cs.txt` snippets, HTML, XML/MSBuild/runsettings, YAML/workflows, Markdown, and `.gitignore`. It uses `/* */`, `<# #>`, `<!-- -->`, or `#` as appropriate, keeping shebangs and XML declarations first. JSON has no comment syntax and is skipped, along with archives, solution metadata, and ignored build outputs. Existing leading copyright notices for Ed Arvelaez are repaired in place; other leading comments are retained. Run `./scripts/Test-LicenseHeaders.ps1` for the isolated script regression checks.

Install a .NET SDK capable of targeting .NET 8 or newer, plus .NET 6 and .NET 8 runtimes to run both test targets. C# language version is pinned to 10.0. .NET 6 is included for C# 10-era compatibility; use a supported runtime for production applications.

```powershell
dotnet build FormulaBuilder.sln -c Release
./scripts/Check-Source.ps1
./scripts/Test.ps1
dotnet run --project samples/FormulaBuilder.AotSmoke -c Release
dotnet publish samples/FormulaBuilder.AotSmoke -c Release -r win-x64 -p:PublishAot=true -o artifacts/aot
./artifacts/aot/FormulaBuilder.AotSmoke.exe
```

`Test.ps1` runs both target frameworks, writes Cobertura reports under `artifacts/coverage`, and enforces 95% line / 85% branch coverage per target. xUnit and Coverlet are isolated to the test project. `Check-Source.ps1` is a source-level regression tripwire for prohibited APIs; Native AOT publication provides the compiler check. AOT/trim warnings are errors. The smoke executable disables default JSON reflective serialization and Native AOT reflection metadata (`IlcDisableReflection`), and verifies all three formats plus a custom operation. Native publication requires the platform's native compiler/linker; Windows needs Visual Studio C++ build tools. On Linux use `-r linux-x64` and run `./artifacts/aot/FormulaBuilder.AotSmoke`.

The Native AOT jobs also compile every shared unit-test source file into a native test executable for their platform. `tests/FormulaBuilder.AotTests` uses the xUnit 4 AOT packages and .NET 10; this does not change the library's .NET 6/8 targets or C# 10 source. Run `./scripts/Test-Aot.ps1 -RuntimeIdentifier win-x64` on Windows, or use `-RuntimeIdentifier linux-x64` on Linux. This runs the managed baseline first, restores the repository-pinned coverage tools, publishes with coverage instrumentation, and executes the native binary. CI reuses its earlier managed run through `-ManagedResultsDirectory`.

Native runs must pass all tests and match the managed case count for each test method on both targets. Only FormulaBuilder library code appears in the coverage reports, and every runtime source file must be present. Native line coverage must reach 95%; native branch coverage must reach 85% when the collector supplies branch data. When it supplies no branch data, the summary explicitly reports native branches as unavailable, and the managed 85% branch gate remains in effect. An empty branch count is never interpreted as 100% coverage. Different collectors and AOT trimming can produce different coverable line totals, so managed and native percentages are reported separately.

Each native run writes raw and filtered Cobertura XML, xUnit results, a Markdown summary, and an HTML report under `artifacts/coverage/native-<rid>/<run>/`. GitHub Actions shows the native summary and uploads the reports in that job's `coverage-<rid>-native-aot` artifact, including on failure. The original uninstrumented native smoke executable and Java interop checks still run separately. The AOT test compiler/runtime is pinned to patched .NET 10.0.14; the SDK must support .NET 10.

The smoke project pins a patched .NET 8 native compiler/runtime (8.0.34) because older installed SDKs may select vulnerable compiler packages. The pin is local to the sample and may be updated using `NativeAotRuntimeVersion`; see [the .NET advisory](https://github.com/advisories/GHSA-p3jp-9v83-76w9). The runtime library itself adds no package references. Its .NET 8 target enables [AOT compatibility analysis](https://learn.microsoft.com/dotnet/core/deploying/native-aot/). The CI workflow configures tests/coverage and native smoke executables on Windows and Linux x64, plus parallel Java/Python interop smoke tests on Windows, Linux and macOS for both x64 and ARM64. The [Android SDK workflow](DISTRIBUTION.md#android-native-sdks) runs the shared unit suite and packaged consumers for ARM64 and x64 on an emulator.
