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

#ifdef __cplusplus
extern "C" {
#endif
/* Return 0 on success, 1 on failure. UTF-8 input lengths exclude a terminating NUL. */
int32_t fb_create_json(const uint8_t* json, int32_t length, int64_t* handle);
/* One shared registry per format/group. Load all dependencies before compiling.
   Registration and compilation are synchronized; parsing runs outside registry locks.
   Formats: json, xml, yaml. Each document contains an ordinary collection of definitions. */
int32_t fb_registry_create(int64_t* handle);
int32_t fb_register_formulas(int64_t registry, const uint8_t* format, int32_t format_length,
    const uint8_t* document, int32_t document_length);
/* Returns an independent mutable context. Concurrent evaluations use separate handles. */
int32_t fb_compile(int64_t registry, const uint8_t* ns, int32_t ns_length,
    const uint8_t* name, int32_t name_length, int64_t* handle);
/* Compiled contexts remain valid after registry release. Stop registry operations before release. */
int32_t fb_registry_release(int64_t registry);
int32_t fb_set_double(int64_t handle, const uint8_t* name, int32_t name_length, double value);
int32_t fb_evaluate_double(int64_t handle, double* result);
int32_t fb_release(int64_t handle);
/* Read on the same thread immediately after a failed call.
   Returns required capacity including NUL, or -1 for invalid arguments.
   Use buffer=NULL, capacity=0 to query size. A supplied buffer is NUL-terminated.
   If too small, the message is truncated at a UTF-8 character boundary. */
int32_t fb_last_error(uint8_t* buffer, int32_t capacity);
#ifdef __cplusplus
}
#endif
#endif
