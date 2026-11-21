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

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using FormulaBuilder.Serialization;

namespace FormulaBuilder.Native;

/// <summary>A small C ABI demonstration: JSON input and Double parameters/results.</summary>
public static unsafe class Exports
{
    private static readonly object Gate = new();
    private static readonly Dictionary<long, EvaluationContext> Contexts = new();
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static long _nextHandle;
    [ThreadStatic] private static string? _lastError;

    [UnmanagedCallersOnly(EntryPoint = "fb_create_json")]
    public static int CreateJson(byte* json, int length, long* handle)
    {
        try
        {
            if (handle == null) throw new ArgumentException("Null output handle.");
            *handle = 0;
            string document = ReadUtf8(json, length);
            var context = new JsonFormulaSerializer().Deserialize(document).Compile().CreateContext();
            lock (Gate)
            {
                long token = checked(_nextHandle + 1);
                Contexts.Add(token, context);
                _nextHandle = token;
                *handle = token;
            }
            _lastError = null;
            return 0;
        }
        catch (Exception error) { _lastError = error.Message; return 1; }
    }

    [UnmanagedCallersOnly(EntryPoint = "fb_set_double")]
    public static int SetDouble(long handle, byte* name, int nameLength, double value)
    {
        try
        {
            string parameter = ReadUtf8(name, nameLength);
            lock (Gate) GetContext(handle).SetParameter(parameter, FormulaValue.From(value));
            _lastError = null;
            return 0;
        }
        catch (Exception error) { _lastError = error.Message; return 1; }
    }

    [UnmanagedCallersOnly(EntryPoint = "fb_evaluate_double")]
    public static int EvaluateDouble(long handle, double* result)
    {
        try
        {
            if (result == null) throw new ArgumentException("Null result buffer.");
            *result = 0;
            lock (Gate) *result = GetContext(handle).Evaluate().AsDouble();
            _lastError = null;
            return 0;
        }
        catch (Exception error) { _lastError = error.Message; return 1; }
    }

    [UnmanagedCallersOnly(EntryPoint = "fb_release")]
    public static int Release(long handle)
    {
        try
        {
            lock (Gate)
                if (!Contexts.Remove(handle)) throw new ArgumentException("Invalid or released formula handle.");
            _lastError = null;
            return 0;
        }
        catch (Exception error) { _lastError = error.Message; return 1; }
    }

    /// <summary>Returns required UTF-8 capacity including NUL, or -1 for invalid arguments.</summary>
    [UnmanagedCallersOnly(EntryPoint = "fb_last_error")]
    public static int LastError(byte* buffer, int capacity)
    {
        try
        {
            if (capacity < 0 || (capacity > 0 && buffer == null)) return -1;
            string message = _lastError ?? "";
            byte[] encoded = Utf8.GetBytes(message);
            int required = checked(encoded.Length + 1);
            if (capacity > 0)
            {
                int count = Math.Min(encoded.Length, capacity - 1);
                // A continuation byte at the cut means the preceding character is incomplete.
                while (count > 0 && count < encoded.Length && (encoded[count] & 0xc0) == 0x80) count--;
                encoded.AsSpan(0, count).CopyTo(new Span<byte>(buffer, count));
                buffer[count] = 0;
            }
            return required;
        }
        catch (Exception) { if (buffer != null && capacity > 0) buffer[0] = 0; return -1; }
    }

    private static string ReadUtf8(byte* text, int length)
    {
        if (text == null || length <= 0 || length > FormulaLimits.Default.MaxDocumentCharacters)
            throw new ArgumentException("Invalid UTF-8 buffer or length (maximum 1 MiB).");
        return Utf8.GetString(new ReadOnlySpan<byte>(text, length));
    }
    private static EvaluationContext GetContext(long handle) => Contexts.TryGetValue(handle, out var context)
        ? context : throw new ArgumentException("Invalid or released formula handle.");
}
