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

#ifndef FORMULABUILDER_NATIVE_H
#define FORMULABUILDER_NATIVE_H
#include <stdint.h>

#if defined(_WIN32)
#define FB_CALL __cdecl
#else
#define FB_CALL
#endif
#define FB_ABI_VERSION 1

typedef enum fb_type {
    FB_BOOLEAN = 0, FB_INT32 = 1, FB_INT64 = 2,
    FB_SINGLE = 3, FB_DOUBLE = 4, FB_DECIMAL = 5
} fb_type;

/* 24 bytes, alignment 8 on supported 64-bit platforms. Native endian.
   type: 0 Boolean, 1 Int32, 2 Int64, 3 Single, 4 Double, 5 Decimal.
   Boolean: low=0/1. Integers: sign-extended into low. Single/Double:
   low holds IEEE bits (Single upper 32 bits zero). Other fields zero.
   Decimal: unsigned 96-bit coefficient = low + (high << 64); high <= UINT32_MAX.
   flags: bit 31 sign, bits 16..23 scale (0..28); other bits zero. */
typedef struct fb_value {
    int32_t type;
    uint32_t flags;
    uint64_t low;
    uint64_t high;
} fb_value;

#ifdef __cplusplus
extern "C" {
#endif
int32_t FB_CALL fb_abi_version(void);
int32_t FB_CALL fb_set_value(int64_t handle, const uint8_t* name, int32_t name_length, const fb_value* value);
int32_t FB_CALL fb_evaluate_value(int64_t handle, fb_value* result);
/* Return 0 on success, 1 on failure. UTF-8 input lengths exclude a terminating NUL. */
int32_t FB_CALL fb_create_json(const uint8_t* json, int32_t length, int64_t* handle);
/* One shared registry per format/group. Load all dependencies before compiling.
   Registration and compilation are synchronized; parsing runs outside registry locks.
   Formats: json, xml, yaml. Each document contains an ordinary collection of definitions. */
int32_t FB_CALL fb_registry_create(int64_t* handle);
int32_t FB_CALL fb_register_formulas(int64_t registry, const uint8_t* format, int32_t format_length,
    const uint8_t* document, int32_t document_length);
/* Returns an independent mutable context. Concurrent evaluations use separate handles. */
int32_t FB_CALL fb_compile(int64_t registry, const uint8_t* ns, int32_t ns_length,
    const uint8_t* name, int32_t name_length, int64_t* handle);
/* Compiled contexts remain valid after registry release. Stop registry operations before release. */
int32_t FB_CALL fb_registry_release(int64_t registry);
int32_t FB_CALL fb_set_double(int64_t handle, const uint8_t* name, int32_t name_length, double value);
int32_t FB_CALL fb_evaluate_double(int64_t handle, double* result);
int32_t FB_CALL fb_release(int64_t handle);
/* Read on the same thread immediately after a failed call.
   Returns required capacity including NUL, or -1 for invalid arguments.
   Use buffer=NULL, capacity=0 to query size. A supplied buffer is NUL-terminated.
   If too small, the message is truncated at a UTF-8 character boundary. */
int32_t FB_CALL fb_last_error(uint8_t* buffer, int32_t capacity);
#ifdef __cplusplus
}
#endif
#endif
