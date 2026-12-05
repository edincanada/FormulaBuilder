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

#include <cpp/formulabuilder.hpp>
#include <iostream>
#include <fstream>
using namespace formulabuilder;
int main(int argc, char** argv) {
    try {
        if (argc != 3) throw std::runtime_error("Expected native library and collection fixture");
        auto library = std::make_shared<api>(argv[1]);
        const char* types[] = {"boolean", "int32", "int64", "single", "double", "decimal"};
        fb_value values[] = {formulabuilder::boolean(true), int32(INT32_MIN), int64(INT64_MIN), single(-1.25f), number(1.23456789012345), decimal(UINT64_MAX, UINT32_MAX, true, 28)};
        for (int i = 0; i < 6; ++i) {
            auto f = formula::from_json(library, std::string("{\"name\":\"x\",\"type\":\"") + types[i] + "\"}");
            bool failed = false; try { f.evaluate(); } catch (const std::runtime_error&) { failed = true; }
            if (!failed) throw std::runtime_error("Missing parameter accepted");
            f.set("x", values[i]); auto result = f.evaluate();
            if (std::memcmp(&result, &values[i], sizeof(result))) throw std::runtime_error("Typed roundtrip failed");
            failed = false; try { f.set("unknown", values[i]); } catch (const std::runtime_error&) { failed = true; }
            if (!failed) throw std::runtime_error("Unknown parameter accepted");
            auto moved = std::move(f); moved.close(); moved.close();
        }
        std::ifstream input(argv[2]); std::string document((std::istreambuf_iterator<char>(input)), {});
        registry r(library); r.register_formulas("json", document);
        auto f = r.compile("test", "identity"); r.close();
        f.set("x", number(42)); if (f.evaluate().low != number(42).low) throw std::runtime_error("Registry lifetime failed");
        std::cout << "C++ packaged consumer passed\n";
        return 0;
    } catch (const std::exception& e) { std::cerr << e.what() << '\n'; return 1; }
}
