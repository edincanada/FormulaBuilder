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

import io.formulabuilder.FormulaBuilder;
import io.formulabuilder.FormulaBuilder.Scalar;
import java.nio.file.*;
import java.math.BigDecimal;
public final class Consumer {
    public static void main(String[] args) throws Exception {
        var library = new FormulaBuilder(Path.of(args[0]));
        String[] types = {"boolean", "int32", "int64", "single", "double", "decimal"};
        Scalar[] values = {Scalar.of(true), Scalar.of(Integer.MIN_VALUE), Scalar.of(Long.MIN_VALUE), Scalar.of(-1.25f), Scalar.of(1.23456789012345), Scalar.of(new BigDecimal("-7.9228162514264337593543950335"))};
        for (int i = 0; i < types.length; ++i) {
            try (var f = library.createJson("{\"name\":\"x\",\"type\":\"" + types[i] + "\"}")) {
                boolean failed = false;
                try { f.evaluate(); } catch (IllegalStateException e) { failed = true; }
                if (!failed) throw new AssertionError("Missing parameter accepted");
                f.set("x", values[i]); if (!f.evaluate().equals(values[i])) throw new AssertionError("Typed roundtrip failed: " + types[i]);
                failed = false;
                try { f.set("unknown", values[i]); } catch (IllegalStateException e) { failed = true; }
                if (!failed) throw new AssertionError("Unknown parameter accepted");
            }
        }
        var registry = library.createRegistry();
        registry.register("json", Files.readString(Path.of(args[1])));
        try (var f = registry.compile("test", "identity")) {
            registry.close(); registry.close();
            f.set("x", Scalar.of(42.0)); if (f.evaluate().asDouble() != 42) throw new AssertionError("Registry lifetime failed");
        }
        System.out.println("Java packaged consumer passed");
    }
}
