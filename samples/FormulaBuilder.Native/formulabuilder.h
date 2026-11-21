#ifndef FORMULABUILDER_NATIVE_H
#define FORMULABUILDER_NATIVE_H
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif
/* Return 0 on success, 1 on failure. UTF-8 input lengths exclude a terminating NUL. */
int32_t fb_create_json(const uint8_t* json, int32_t length, int64_t* handle);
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
