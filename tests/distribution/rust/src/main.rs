/*
 * Copyright 2026 Ed Arvelaez
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

use formulabuilder::{Library, Value};
fn main() -> Result<(), String> {
    let args: Vec<String> = std::env::args().collect();
    let library = Library::load(&args[1])?;
    let types = ["boolean", "int32", "int64", "single", "double", "decimal"];
    let values = [Value::boolean(true), Value::int32(i32::MIN), Value::int64(i64::MIN), Value::single(-1.25), Value::double(1.23456789012345), Value::decimal((1u128 << 96) - 1, true, 28)?];
    assert_eq!(std::mem::size_of::<Value>(), 24);
    for (kind, value) in types.iter().zip(values) {
        let mut f = library.create_json(&format!("{{\"name\":\"x\",\"type\":\"{kind}\"}}"))?;
        assert!(f.evaluate().is_err()); f.set("x", value)?; assert_eq!(f.evaluate()?, value);
        assert!(f.set("unknown", value).is_err());
    }
    let mut registry = library.create_registry()?;
    registry.register("json", &std::fs::read_to_string(&args[2]).map_err(|e| e.to_string())?)?;
    let mut formula = registry.compile("test", "identity")?; drop(registry);
    formula.set("x", Value::double(42.0))?; assert_eq!(formula.evaluate()?, Value::double(42.0));
    println!("Rust packaged consumer passed"); Ok(())
}
