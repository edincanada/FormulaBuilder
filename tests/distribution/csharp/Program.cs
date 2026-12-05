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

using FormulaBuilder.NativeInterop;
var library = new NativeLibrary(Path.Combine(AppContext.BaseDirectory, "FormulaBuilder.Native" + (OperatingSystem.IsWindows() ? ".dll" : OperatingSystem.IsMacOS() ? ".dylib" : ".so")));
string[] types = { "boolean", "int32", "int64", "single", "double", "decimal" };
Scalar[] values = { Scalar.From(true), Scalar.From(int.MinValue), Scalar.From(long.MinValue), Scalar.From(-1.25f), Scalar.From(1.23456789012345), Scalar.From(-7.9228162514264337593543950335m) };
for (int i = 0; i < types.Length; i++)
{
    using var f = library.CreateJson("{\"name\":\"x\",\"type\":\"" + types[i] + "\"}");
    bool failed = false; try { f.Evaluate(); } catch (InvalidOperationException) { failed = true; }
    if (!failed) throw new Exception("Missing parameter accepted.");
    f.Set("x", values[i]); var v = f.Evaluate();
    if (v.Type != values[i].Type || v.Low != values[i].Low || v.High != values[i].High || v.Flags != values[i].Flags) throw new Exception("Typed roundtrip failed.");
    failed = false; try { f.Set("unknown", values[i]); } catch (InvalidOperationException) { failed = true; }
    if (!failed) throw new Exception("Unknown parameter accepted.");
    f.Dispose(); f.Dispose();
    try { f.Evaluate(); throw new Exception("Disposed handle accepted."); } catch (ObjectDisposedException) { }
}
using var registry = library.CreateRegistry();
registry.Register("json", File.ReadAllText(args[0]));
using var formula = registry.Compile("test", "identity"); registry.Dispose();
formula.Set("x", Scalar.From(42.0)); if (formula.Evaluate().AsDouble() != 42) throw new Exception("Registry lifetime failed.");
Console.WriteLine("C# native packaged consumer passed");
