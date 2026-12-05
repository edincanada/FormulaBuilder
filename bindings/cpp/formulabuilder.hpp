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

#pragma once
#include "../c/formulabuilder.h"
#include <cstring>
#include <limits>
#include <memory>
#include <stdexcept>
#include <string>
#include <string_view>
#include <utility>
#include <vector>
#if defined(_WIN32)
#include <windows.h>
#else
#include <dlfcn.h>
#endif

namespace formulabuilder {
inline int32_t length(std::string_view text) {
    if (text.size() > static_cast<size_t>(INT32_MAX)) throw std::length_error("UTF-8 input too long");
    return static_cast<int32_t>(text.size());
}
inline const uint8_t* bytes(std::string_view text) { return reinterpret_cast<const uint8_t*>(text.data()); }
inline fb_value boolean(bool v) { return {0, 0, v ? 1u : 0u, 0}; }
inline fb_value int32(int32_t v) { return {1, 0, static_cast<uint64_t>(static_cast<int64_t>(v)), 0}; }
inline fb_value int64(int64_t v) { return {2, 0, static_cast<uint64_t>(v), 0}; }
inline fb_value single(float v) { uint32_t bits; std::memcpy(&bits, &v, 4); return {3, 0, bits, 0}; }
inline fb_value number(double v) { uint64_t bits; std::memcpy(&bits, &v, 8); return {4, 0, bits, 0}; }
inline fb_value decimal(uint64_t low, uint32_t high, bool negative, uint8_t scale) {
    if (scale > 28) throw std::invalid_argument("Decimal scale must be <= 28");
    return {5, (negative ? 0x80000000u : 0u) | (static_cast<uint32_t>(scale) << 16), low, high};
}

class api {
#if defined(_WIN32)
    HMODULE module_;
#else
    void* module_;
#endif
    template<class T> T symbol(const char* name) {
#if defined(_WIN32)
        auto address = GetProcAddress(module_, name);
#else
        auto address = dlsym(module_, name);
#endif
        if (!address) throw std::runtime_error(std::string("Missing native export: ") + name);
        return reinterpret_cast<T>(address);
    }
public:
    decltype(&fb_create_json) create;
    decltype(&fb_registry_create) registry_create;
    decltype(&fb_register_formulas) register_formulas;
    decltype(&fb_compile) compile;
    decltype(&fb_registry_release) registry_release;
    decltype(&fb_set_value) set;
    decltype(&fb_evaluate_value) evaluate;
    decltype(&fb_release) release;
    decltype(&fb_last_error) last_error;
    explicit api(const std::string& path) {
#if defined(_WIN32)
        int count = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, path.c_str(), -1, nullptr, 0);
        if (!count) throw std::invalid_argument("Invalid UTF-8 library path");
        std::vector<wchar_t> wide(count);
        MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, path.c_str(), -1, wide.data(), count);
        module_ = LoadLibraryW(wide.data());
#else
        module_ = dlopen(path.c_str(), RTLD_NOW | RTLD_LOCAL);
#endif
        if (!module_) throw std::runtime_error("Cannot load FormulaBuilder native library: " + path);
        // Intentionally never unload Native AOT libraries, even if symbol resolution fails.
        if (symbol<decltype(&fb_abi_version)>("fb_abi_version")() != FB_ABI_VERSION)
            throw std::runtime_error("Unsupported FormulaBuilder ABI");
        create = symbol<decltype(create)>("fb_create_json");
        registry_create = symbol<decltype(registry_create)>("fb_registry_create");
        register_formulas = symbol<decltype(register_formulas)>("fb_register_formulas");
        compile = symbol<decltype(compile)>("fb_compile");
        registry_release = symbol<decltype(registry_release)>("fb_registry_release");
        set = symbol<decltype(set)>("fb_set_value");
        evaluate = symbol<decltype(evaluate)>("fb_evaluate_value");
        release = symbol<decltype(release)>("fb_release");
        last_error = symbol<decltype(last_error)>("fb_last_error");
    }
    void check(int32_t status) const {
        if (!status) return;
        int count = last_error(nullptr, 0);
        if (count <= 0) throw std::runtime_error("Native call failed; error unavailable");
        std::vector<uint8_t> buffer(static_cast<size_t>(count));
        last_error(buffer.data(), count);
        throw std::runtime_error(reinterpret_cast<const char*>(buffer.data()));
    }
};

class formula {
    std::shared_ptr<api> api_;
    int64_t handle_ = 0;
public:
    formula(std::shared_ptr<api> library, int64_t handle) : api_(std::move(library)), handle_(handle) {}
    static formula from_json(std::shared_ptr<api> library, std::string_view json) {
        int64_t handle = 0;
        library->check(library->create(bytes(json), length(json), &handle));
        return formula(std::move(library), handle);
    }
    formula(const formula&) = delete;
    formula& operator=(const formula&) = delete;
    formula(formula&& other) noexcept : api_(std::move(other.api_)), handle_(std::exchange(other.handle_, 0)) {}
    formula& operator=(formula&& other) noexcept {
        if (this != &other) { close(); api_ = std::move(other.api_); handle_ = std::exchange(other.handle_, 0); }
        return *this;
    }
    ~formula() { close(); }
    void close() noexcept { if (handle_) { api_->release(handle_); handle_ = 0; } }
    void set(std::string_view name, fb_value value) { api_->check(api_->set(handle_, bytes(name), length(name), &value)); }
    fb_value evaluate() { fb_value result{}; api_->check(api_->evaluate(handle_, &result)); return result; }
};

class registry {
    std::shared_ptr<api> api_;
    int64_t handle_ = 0;
public:
    explicit registry(std::shared_ptr<api> library) : api_(std::move(library)) { api_->check(api_->registry_create(&handle_)); }
    registry(const registry&) = delete;
    registry& operator=(const registry&) = delete;
    registry(registry&& other) noexcept : api_(std::move(other.api_)), handle_(std::exchange(other.handle_, 0)) {}
    registry& operator=(registry&& other) noexcept {
        if (this != &other) { close(); api_ = std::move(other.api_); handle_ = std::exchange(other.handle_, 0); }
        return *this;
    }
    ~registry() { close(); }
    void close() noexcept { if (handle_) { api_->registry_release(handle_); handle_ = 0; } }
    void register_formulas(std::string_view format, std::string_view document) {
        api_->check(api_->register_formulas(handle_, bytes(format), length(format), bytes(document), length(document)));
    }
    formula compile(std::string_view ns, std::string_view name) {
        int64_t handle = 0;
        api_->check(api_->compile(handle_, bytes(ns), length(ns), bytes(name), length(name), &handle));
        return formula(api_, handle);
    }
};
static_assert(sizeof(fb_value) == 24, "Unexpected ABI layout");
}
