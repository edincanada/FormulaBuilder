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
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.concurrent.Callable;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;

import static java.lang.foreign.ValueLayout.ADDRESS;
import static java.lang.foreign.ValueLayout.JAVA_DOUBLE;
import static java.lang.foreign.ValueLayout.JAVA_INT;
import static java.lang.foreign.ValueLayout.JAVA_LONG;

/** JDK 22+; all formula parsing, registration, compilation and evaluation happen in Native AOT. */
public final class FormulaSmoke {
    private static final int WORKERS = 8;
    private static final String[] FORMATS = { "json", "xml", "yaml" };

    private static final class Native {
        private final Linker linker = Linker.nativeLinker();
        private final SymbolLookup library;
        private final MethodHandle create, register, compile, set, evaluate, release, releaseRegistry, error;

        Native(Path path) {
            // Native AOT shared libraries must stay loaded until process exit.
            library = SymbolLookup.libraryLookup(path.toAbsolutePath(), Arena.global());
            create = bind("fb_registry_create", FunctionDescriptor.of(JAVA_INT, ADDRESS));
            register = bind("fb_register_formulas", FunctionDescriptor.of(JAVA_INT, JAVA_LONG, ADDRESS, JAVA_INT, ADDRESS, JAVA_INT));
            compile = bind("fb_compile", FunctionDescriptor.of(JAVA_INT, JAVA_LONG, ADDRESS, JAVA_INT, ADDRESS, JAVA_INT, ADDRESS));
            set = bind("fb_set_double", FunctionDescriptor.of(JAVA_INT, JAVA_LONG, ADDRESS, JAVA_INT, JAVA_DOUBLE));
            evaluate = bind("fb_evaluate_double", FunctionDescriptor.of(JAVA_INT, JAVA_LONG, ADDRESS));
            release = bind("fb_release", FunctionDescriptor.of(JAVA_INT, JAVA_LONG));
            releaseRegistry = bind("fb_registry_release", FunctionDescriptor.of(JAVA_INT, JAVA_LONG));
            error = bind("fb_last_error", FunctionDescriptor.of(JAVA_INT, ADDRESS, JAVA_INT));
        }

        private MethodHandle bind(String name, FunctionDescriptor signature) {
            return linker.downcallHandle(library.find(name).orElseThrow(), signature);
        }

        private int status(MethodHandle method, Object... args) {
            try { return (int) method.invokeWithArguments(args); }
            catch (Throwable failure) { throw new IllegalStateException("Native invocation failed", failure); }
        }

        private void check(int code) {
            if (code == 0) return;
            // Last error is thread local: retrieve it immediately on this worker.
            try (Arena arena = Arena.ofConfined()) {
                int size = status(error, MemorySegment.NULL, 0);
                if (size <= 0) throw new IllegalStateException("Native error unavailable");
                MemorySegment message = arena.allocate(size);
                if (status(error, message, size) != size) throw new IllegalStateException("Cannot read native error");
                throw new IllegalStateException(message.getString(0));
            }
        }

        long createRegistry() {
            try (Arena arena = Arena.ofConfined()) {
                MemorySegment result = arena.allocate(JAVA_LONG);
                check(status(create, result));
                return result.get(JAVA_LONG, 0);
            }
        }

        void register(long registry, String format, Path path) throws Exception {
            byte[] bytes = Files.readAllBytes(path);
            try (Arena arena = Arena.ofConfined()) {
                check(status(register, registry, arena.allocateFrom(format), format.length(),
                    arena.allocateFrom(java.lang.foreign.ValueLayout.JAVA_BYTE, bytes), bytes.length));
            }
        }

        long compile(long registry, TestCase test, Arena arena) {
            MemorySegment result = arena.allocate(JAVA_LONG);
            check(status(compile, registry, arena.allocateFrom(test.namespace), utf8Length(test.namespace),
                arena.allocateFrom(test.formula), utf8Length(test.formula), result));
            return result.get(JAVA_LONG, 0);
        }

        void set(long handle, String name, double value, Arena arena) {
            check(status(set, handle, arena.allocateFrom(name), utf8Length(name), value));
        }

        double evaluate(long handle, MemorySegment result) {
            check(status(evaluate, handle, result));
            return result.get(JAVA_DOUBLE, 0);
        }

        void release(long handle) { check(status(release, handle)); }
        void releaseRegistry(long handle) { check(status(releaseRegistry, handle)); }
        private static int utf8Length(String value) { return value.getBytes(StandardCharsets.UTF_8).length; }
    }

    private record TestCase(String id, String namespace, String formula, int iterations,
                            String feedback, Map<String, Double> parameters) {
        static TestCase parse(String line) {
            String[] fields = line.split("\t", -1);
            if (fields.length != 6) throw new IllegalArgumentException("Invalid case: " + line);
            Map<String, Double> parameters = new LinkedHashMap<>();
            for (String pair : fields[5].split(";")) {
                String[] parts = pair.split("=", 2);
                parameters.put(parts[0], Double.parseDouble(parts[1]));
            }
            int iterations = Integer.parseInt(fields[3]);
            if (iterations < 1) throw new IllegalArgumentException("Invalid iteration count");
            return new TestCase(fields[0], fields[1], fields[2], iterations, fields[4], parameters);
        }
    }

    private static String evaluate(Native nativeApi, long registry, String format, TestCase test, int sample) {
        try (Arena arena = Arena.ofConfined()) {
            long handle = nativeApi.compile(registry, test, arena);
            try {
                for (var parameter : test.parameters.entrySet())
                    nativeApi.set(handle, parameter.getKey(), parameter.getValue(), arena);
                MemorySegment result = arena.allocate(JAVA_DOUBLE);
                double value = 0;
                for (int iteration = 0; iteration < test.iterations; iteration++) {
                    value = nativeApi.evaluate(handle, result);
                    if (!test.feedback.equals("-") && iteration + 1 < test.iterations)
                        nativeApi.set(handle, test.feedback, value, arena);
                }
                if (!Double.isFinite(value)) throw new AssertionError("Nonfinite result");
                return "{\"language\":\"java\",\"format\":\"" + format + "\",\"case\":\"" + test.id
                    + "\",\"sample\":" + sample + ",\"iterations\":" + test.iterations + ",\"result\":" + value + "}";
            } finally { nativeApi.release(handle); }
        }
    }

    private static <T> List<T> parallel(ExecutorService pool, List<Callable<T>> tasks) throws Exception {
        CountDownLatch ready = new CountDownLatch(Math.min(WORKERS, tasks.size()));
        CountDownLatch start = new CountDownLatch(1);
        List<Future<T>> futures = new ArrayList<>();
        for (Callable<T> task : tasks) futures.add(pool.submit(() -> {
            ready.countDown();
            start.await();
            return task.call();
        }));
        ready.await();
        start.countDown();
        List<T> results = new ArrayList<>();
        Exception failure = null;
        for (Future<T> future : futures) {
            try { results.add(future.get()); }
            catch (Exception error) { if (failure == null) failure = error; }
        }
        if (failure != null) throw failure;
        return results;
    }

    public static void main(String[] args) throws Exception {
        if (args.length != 3) throw new IllegalArgumentException("Usage: FormulaSmoke <library> <smoke directory> <repetitions>");
        int repetitions = Integer.parseInt(args[2]);
        if (repetitions < 1) throw new IllegalArgumentException("Repetitions must be positive");
        Path root = Path.of(args[1]);
        List<TestCase> cases = Files.readAllLines(root.resolve("cases.tsv")).stream().skip(1)
            .filter(line -> !line.isBlank()).map(TestCase::parse).toList();
        Native nativeApi = new Native(Path.of(args[0]));
        Map<String, Long> registries = new LinkedHashMap<>();
        try {
            try (ExecutorService pool = Executors.newFixedThreadPool(WORKERS)) {
                List<Callable<Void>> loads = new ArrayList<>();
                for (String format : FORMATS) {
                    long registry = nativeApi.createRegistry();
                    registries.put(format, registry);
                    try (var files = Files.list(root.resolve("fixtures").resolve(format))) {
                        for (Path file : files.filter(path -> path.toString().endsWith("." + format)).sorted().toList())
                            loads.add(() -> { nativeApi.register(registry, format, file); return null; });
                    }
                }
                parallel(pool, loads); // Complete every registration before resolving dependencies.
                List<Callable<String>> evaluations = new ArrayList<>();
                for (String format : FORMATS)
                    for (TestCase test : cases)
                        for (int sample = 0; sample < repetitions; sample++) {
                            int current = sample;
                            evaluations.add(() -> evaluate(nativeApi, registries.get(format), format, test, current));
                        }
                for (String result : parallel(pool, evaluations)) System.out.println(result);
            }
        } finally {
            for (long registry : registries.values()) nativeApi.releaseRegistry(registry);
        }
    }
}
