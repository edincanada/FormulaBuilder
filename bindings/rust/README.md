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

# FormulaBuilder Rust binding

Dependency-free, explicit-path bindings to the FormulaBuilder ABI-v1 Native AOT shared library. Download the matching platform SDK from the project's GitHub Release and add this directory as a path dependency. See the SDK's DISTRIBUTION.md for deployment and ABI details.

```rust,no_run
use formulabuilder::{Library, Value};
fn main() -> Result<(), String> {
    let lib = Library::load("/absolute/path/to/FormulaBuilder.Native.so")?;
    let mut formula = lib.create_json(r#"{"name":"x","type":"double"}"#)?;
    formula.set("x", Value::double(42.0))?;
    assert_eq!(formula.evaluate()?, Value::double(42.0));
    Ok(())
}
```

Formula and Registry release native handles on Drop. Handles are intentionally single-threaded; each worker loads a Library and creates its own contexts. Libraries remain loaded until process exit. Decimal uses an exact 96-bit coefficient plus scale 0..28.
