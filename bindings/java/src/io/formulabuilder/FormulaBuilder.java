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

package io.formulabuilder;

import java.lang.foreign.*;
import java.lang.invoke.MethodHandle;
import java.math.BigDecimal;
import java.math.BigInteger;
import java.nio.charset.StandardCharsets;
import java.nio.file.Path;
import static java.lang.foreign.ValueLayout.*;

/** ABI-v1 binding. Native library is loaded for process lifetime; handles must be closed. */
public final class FormulaBuilder {
    public record Scalar(int type, int flags, long low, long high) {
        public static Scalar of(boolean v) { return new Scalar(0, 0, v ? 1 : 0, 0); }
        public static Scalar of(int v) { return new Scalar(1, 0, v, 0); }
        public static Scalar of(long v) { return new Scalar(2, 0, v, 0); }
        public static Scalar of(float v) { return new Scalar(3, 0, Integer.toUnsignedLong(Float.floatToRawIntBits(v)), 0); }
        public static Scalar of(double v) { return new Scalar(4, 0, Double.doubleToRawLongBits(v), 0); }
        public static Scalar of(BigDecimal v) {
            if (v.scale() < 0) v = v.setScale(0);
            BigInteger coefficient = v.unscaledValue().abs();
            if (v.scale() > 28 || coefficient.bitLength() > 96) throw new IllegalArgumentException("Decimal exceeds 96 bits or scale 28");
            return new Scalar(5, (v.signum() < 0 ? 0x80000000 : 0) | (v.scale() << 16), coefficient.longValue(), coefficient.shiftRight(64).longValue());
        }
        public boolean asBoolean() { if (type != 0) throw new IllegalStateException("Expected Boolean"); return low != 0; }
        public long asLong() { if (type != 1 && type != 2) throw new IllegalStateException("Expected integer"); return low; }
        public double asDouble() {
            return switch (type) { case 3 -> Float.intBitsToFloat((int)low); case 4 -> Double.longBitsToDouble(low);
                default -> throw new IllegalStateException("Expected floating point"); };
        }
        public BigDecimal asDecimal() {
            if (type != 5) throw new IllegalStateException("Expected Decimal");
            BigInteger coefficient = new BigInteger(Long.toUnsignedString(low)).add(BigInteger.valueOf(high).shiftLeft(64));
            if (flags < 0) coefficient = coefficient.negate();
            return new BigDecimal(coefficient, (flags >>> 16) & 255);
        }
        private void write(MemorySegment p) { p.set(JAVA_INT, 0, type); p.set(JAVA_INT, 4, flags); p.set(JAVA_LONG, 8, low); p.set(JAVA_LONG, 16, high); }
        private static Scalar read(MemorySegment p) { return new Scalar(p.get(JAVA_INT, 0), p.get(JAVA_INT, 4), p.get(JAVA_LONG, 8), p.get(JAVA_LONG, 16)); }
    }
    private final MethodHandle create, registryCreate, register, compile, registryRelease, set, evaluate, release, error;
    private final Linker linker = Linker.nativeLinker();
    private final SymbolLookup symbols;
    public FormulaBuilder(Path path) {
        symbols = SymbolLookup.libraryLookup(path.toAbsolutePath(), Arena.global());
        if (call(bind("fb_abi_version", JAVA_INT)) != 1) throw new IllegalArgumentException("Unsupported FormulaBuilder ABI");
        create = bind("fb_create_json", JAVA_INT, ADDRESS, JAVA_INT, ADDRESS);
        registryCreate = bind("fb_registry_create", JAVA_INT, ADDRESS);
        register = bind("fb_register_formulas", JAVA_INT, JAVA_LONG, ADDRESS, JAVA_INT, ADDRESS, JAVA_INT);
        compile = bind("fb_compile", JAVA_INT, JAVA_LONG, ADDRESS, JAVA_INT, ADDRESS, JAVA_INT, ADDRESS);
        registryRelease = bind("fb_registry_release", JAVA_INT, JAVA_LONG);
        set = bind("fb_set_value", JAVA_INT, JAVA_LONG, ADDRESS, JAVA_INT, ADDRESS);
        evaluate = bind("fb_evaluate_value", JAVA_INT, JAVA_LONG, ADDRESS);
        release = bind("fb_release", JAVA_INT, JAVA_LONG);
        error = bind("fb_last_error", JAVA_INT, ADDRESS, JAVA_INT);
    }
    private MethodHandle bind(String name, MemoryLayout result, MemoryLayout... args) {
        return linker.downcallHandle(symbols.find(name).orElseThrow(() -> new UnsatisfiedLinkError(name)), FunctionDescriptor.of(result, args));
    }
    private static int call(MethodHandle handle, Object... args) {
        try { return (int)handle.invokeWithArguments(args); }
        catch (RuntimeException | Error e) { throw e; }
        catch (Throwable e) { throw new IllegalStateException("Native invocation failed", e); }
    }
    private void check(int status) {
        if (status == 0) return;
        int size = call(error, MemorySegment.NULL, 0);
        if (size <= 0) throw new IllegalStateException("Native error unavailable");
        try (Arena arena = Arena.ofConfined()) {
            MemorySegment buffer = arena.allocate(size);
            call(error, buffer, size);
            throw new IllegalStateException(buffer.getString(0, StandardCharsets.UTF_8));
        }
    }
    private static MemorySegment utf8(Arena arena, String text) { return arena.allocateFrom(text, StandardCharsets.UTF_8); }
    private static int length(MemorySegment text) { return Math.toIntExact(text.byteSize() - 1); }
    public Formula createJson(String json) {
        try (Arena a = Arena.ofConfined()) {
            MemorySegment text = utf8(a, json), out = a.allocate(JAVA_LONG);
            check(call(create, text, length(text), out));
            return new Formula(out.get(JAVA_LONG, 0));
        }
    }
    public Registry createRegistry() {
        try (Arena a = Arena.ofConfined()) {
            MemorySegment out = a.allocate(JAVA_LONG);
            check(call(registryCreate, out)); return new Registry(out.get(JAVA_LONG, 0));
        }
    }
    public final class Formula implements AutoCloseable {
        private long handle;
        private Formula(long handle) { this.handle = handle; }
        private long handle() { if (handle == 0) throw new IllegalStateException("Formula closed"); return handle; }
        public void set(String name, Scalar value) {
            try (Arena a = Arena.ofConfined()) {
                MemorySegment n = utf8(a, name), v = a.allocate(24, 8); value.write(v);
                check(call(FormulaBuilder.this.set, handle(), n, length(n), v));
            }
        }
        public Scalar evaluate() {
            try (Arena a = Arena.ofConfined()) {
                MemorySegment out = a.allocate(24, 8);
                check(call(FormulaBuilder.this.evaluate, handle(), out)); return Scalar.read(out);
            }
        }
        @Override public void close() { if (handle != 0) { check(call(release, handle)); handle = 0; } }
    }
    public final class Registry implements AutoCloseable {
        private long handle;
        private Registry(long handle) { this.handle = handle; }
        private long handle() { if (handle == 0) throw new IllegalStateException("Registry closed"); return handle; }
        public void register(String format, String document) {
            try (Arena a = Arena.ofConfined()) {
                MemorySegment f = utf8(a, format), d = utf8(a, document);
                check(call(FormulaBuilder.this.register, handle(), f, length(f), d, length(d)));
            }
        }
        public Formula compile(String namespace, String name) {
            try (Arena a = Arena.ofConfined()) {
                MemorySegment ns = utf8(a, namespace), n = utf8(a, name), out = a.allocate(JAVA_LONG);
                check(call(FormulaBuilder.this.compile, handle(), ns, length(ns), n, length(n), out));
                return new Formula(out.get(JAVA_LONG, 0));
            }
        }
        @Override public void close() { if (handle != 0) { check(call(registryRelease, handle)); handle = 0; } }
    }
}
