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

import java.lang.foreign.Arena;
import java.lang.foreign.FunctionDescriptor;
import java.lang.foreign.Linker;
import java.lang.foreign.MemorySegment;
import java.lang.foreign.SymbolLookup;
import java.lang.invoke.MethodHandle;
import java.nio.charset.StandardCharsets;
import java.nio.file.Path;

import static java.lang.foreign.ValueLayout.ADDRESS;
import static java.lang.foreign.ValueLayout.JAVA_DOUBLE;
import static java.lang.foreign.ValueLayout.JAVA_INT;
import static java.lang.foreign.ValueLayout.JAVA_LONG;

// Requires JDK 22 or newer. No JNI glue or third-party Java packages.
public final class FormulaExample {
    private static MethodHandle bind(Linker linker, SymbolLookup library,
                                     String symbol, FunctionDescriptor signature) {
        return linker.downcallHandle(library.find(symbol).orElseThrow(), signature);
    }

    private static void check(int status, MethodHandle lastError, Arena arena) throws Throwable {
        if (status == 0) return;
        int capacity = (int) lastError.invokeExact(MemorySegment.NULL, 0);
        if (capacity <= 0) throw new IllegalStateException("Native call failed; error unavailable");
        MemorySegment message = arena.allocate(capacity);
        int required = (int) lastError.invokeExact(message, capacity);
        if (required <= 0) throw new IllegalStateException("Cannot read native error");
        throw new IllegalStateException(message.getString(0));
    }

    private static void set(MethodHandle setter, MethodHandle lastError, Arena arena,
                            long handle, String name, double value) throws Throwable {
        MemorySegment utf8 = arena.allocateFrom(name);
        int length = name.getBytes(StandardCharsets.UTF_8).length;
        check((int) setter.invokeExact(handle, utf8, length, value), lastError, arena);
    }

    public static void main(String[] args) throws Throwable {
        if (args.length != 1) throw new IllegalArgumentException("Pass the absolute native library path");
        Linker linker = Linker.nativeLinker();
        // Keep the library loaded until process exit. Native AOT libraries cannot be unloaded.
        SymbolLookup library = SymbolLookup.libraryLookup(Path.of(args[0]).toAbsolutePath(), Arena.global());
        MethodHandle create = bind(linker, library, "fb_create_json",
            FunctionDescriptor.of(JAVA_INT, ADDRESS, JAVA_INT, ADDRESS));
        MethodHandle setDouble = bind(linker, library, "fb_set_double",
            FunctionDescriptor.of(JAVA_INT, JAVA_LONG, ADDRESS, JAVA_INT, JAVA_DOUBLE));
        MethodHandle evaluate = bind(linker, library, "fb_evaluate_double",
            FunctionDescriptor.of(JAVA_INT, JAVA_LONG, ADDRESS));
        MethodHandle release = bind(linker, library, "fb_release",
            FunctionDescriptor.of(JAVA_INT, JAVA_LONG));
        MethodHandle lastError = bind(linker, library, "fb_last_error",
            FunctionDescriptor.of(JAVA_INT, ADDRESS, JAVA_INT));

        String json = """
            {
              "namespace": "arithmetic",
              "operation": "multiply",
              "operands": [
                {
                  "namespace": "arithmetic",
                  "operation": "add",
                  "operands": [
                    { "name": "x", "type": "double" },
                    { "type": "double", "value": 2 }
                  ]
                },
                { "name": "scale", "type": "double" }
              ]
            }
            """;

        try (Arena arena = Arena.ofConfined()) {
            MemorySegment input = arena.allocateFrom(json);
            MemorySegment handleOut = arena.allocate(JAVA_LONG);
            check((int) create.invokeExact(input, json.getBytes(StandardCharsets.UTF_8).length, handleOut), lastError, arena);
            long handle = handleOut.get(JAVA_LONG, 0);
            try {
                MemorySegment resultOut = arena.allocate(JAVA_DOUBLE);
                set(setDouble, lastError, arena, handle, "x", 3.0);
                set(setDouble, lastError, arena, handle, "scale", 4.0);
                check((int) evaluate.invokeExact(handle, resultOut), lastError, arena);
                double result = resultOut.get(JAVA_DOUBLE, 0);
                System.out.println("(3 + 2) * 4 = " + result); // 20.0
                if (result != 20.0) throw new AssertionError("Unexpected first result");

                // Reuse the native formula/context, changing only a parameter.
                set(setDouble, lastError, arena, handle, "x", 10.0);
                check((int) evaluate.invokeExact(handle, resultOut), lastError, arena);
                result = resultOut.get(JAVA_DOUBLE, 0);
                System.out.println("(10 + 2) * 4 = " + result); // 48.0
                if (result != 48.0) throw new AssertionError("Unexpected second result");

                // Errors become status codes and text, never managed exceptions across the ABI.
                try {
                    set(setDouble, lastError, arena, handle, "unknown", 1.0);
                    throw new AssertionError("Expected an unknown-parameter failure");
                } catch (IllegalStateException expected) {
                    System.out.println("Expected error: " + expected.getMessage());
                }
            } finally {
                check((int) release.invokeExact(handle), lastError, arena);
            }
            int staleHandle = (int) evaluate.invokeExact(handle, arena.allocate(JAVA_DOUBLE));
            if (staleHandle == 0) throw new AssertionError("Released handles must be rejected");
            System.out.println("Released handle rejected correctly.");
        }
    }
}
