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
using System.Runtime.CompilerServices;
using System.Text;
using FormulaBuilder.Serialization;

namespace FormulaBuilder.Native;

/// <summary>Version 1 C ABI: serialized formulas, shared registries, and typed scalar values.</summary>
public static unsafe class Exports
{
    private static readonly object Gate = new();
    private sealed class ContextEntry
    {
        internal readonly object Gate = new();
        internal readonly EvaluationContext Context;
        internal bool Released;
        internal ContextEntry(EvaluationContext context) => Context = context;
    }
    private static readonly Dictionary<long, ContextEntry> Contexts = new();
    private static readonly Dictionary<long, OperationRegistry> Registries = new();
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static long _nextHandle;
    [ThreadStatic] private static string? _lastError;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) }, EntryPoint = "fb_create_json")]
    public static int CreateJson(byte* json, int length, long* handle)
    {
        try
        {
            if (handle == null) throw new ArgumentException("Null output handle.");
            *handle = 0;
            string document = ReadUtf8(json, length);
            var context = new JsonFormulaSerializer().Deserialize(document).Compile().CreateContext();
            *handle = AddContext(context);
            _lastError = null;
            return 0;
        }
        catch (Exception error) { _lastError = error.Message; return 1; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) }, EntryPoint = "fb_registry_create")]
    public static int CreateRegistry(long* handle)
    {
        try
        {
            if (handle == null) throw new ArgumentException("Null output handle.");
            *handle = 0;
            var registry = OperationRegistry.CreateDefault(threadSafe: true);
            lock (Gate)
            {
                long token = checked(_nextHandle + 1);
                Registries.Add(token, registry);
                _nextHandle = token;
                *handle = token;
            }
            _lastError = null;
            return 0;
        }
        catch (Exception error) { _lastError = error.Message; return 1; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) }, EntryPoint = "fb_register_formulas")]
    public static int RegisterFormulas(long handle, byte* format, int formatLength, byte* document, int documentLength)
    {
        try
        {
            var registry = GetRegistry(handle);
            // Each call owns its parser. Only publication into the shared registry is locked.
            var serializer = FormulaSerializerRegistry.CreateDefault().ResolveCollection(ReadUtf8(format, formatLength));
            registry.RegisterFormulas(serializer.DeserializeFormulas(ReadUtf8(document, documentLength)));
            _lastError = null;
            return 0;
        }
        catch (Exception error) { _lastError = error.Message; return 1; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) }, EntryPoint = "fb_compile")]
    public static int Compile(long registry, byte* ns, int nsLength, byte* name, int nameLength, long* handle)
    {
        try
        {
            if (handle == null) throw new ArgumentException("Null output handle.");
            *handle = 0;
            var compiled = GetRegistry(registry).Compile(ReadUtf8(ns, nsLength), ReadUtf8(name, nameLength));
            *handle = AddContext(compiled.CreateContext());
            _lastError = null;
            return 0;
        }
        catch (Exception error) { _lastError = error.Message; return 1; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) }, EntryPoint = "fb_registry_release")]
    public static int ReleaseRegistry(long handle)
    {
        try
        {
            lock (Gate)
                if (!Registries.Remove(handle)) throw new ArgumentException("Invalid or released registry handle.");
            _lastError = null;
            return 0;
        }
        catch (Exception error) { _lastError = error.Message; return 1; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) }, EntryPoint = "fb_set_double")]
    public static int SetDouble(long handle, byte* name, int nameLength, double value)
    {
        try
        {
            string parameter = ReadUtf8(name, nameLength);
            var entry = GetContext(handle);
            lock (entry.Gate)
            {
                EnsureActive(entry);
                entry.Context.SetParameter(parameter, FormulaValue.From(value));
            }
            _lastError = null;
            return 0;
        }
        catch (Exception error) { _lastError = error.Message; return 1; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) }, EntryPoint = "fb_evaluate_double")]
    public static int EvaluateDouble(long handle, double* result)
    {
        try
        {
            if (result == null) throw new ArgumentException("Null result buffer.");
            *result = 0;
            var entry = GetContext(handle);
            lock (entry.Gate)
            {
                EnsureActive(entry);
                *result = entry.Context.Evaluate().AsDouble();
            }
            _lastError = null;
            return 0;
        }
        catch (Exception error) { _lastError = error.Message; return 1; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) }, EntryPoint = "fb_release")]
    public static int Release(long handle)
    {
        try
        {
            ContextEntry entry;
            lock (Gate)
                if (!Contexts.Remove(handle, out entry!)) throw new ArgumentException("Invalid or released formula handle.");
            lock (entry.Gate) entry.Released = true;
            _lastError = null;
            return 0;
        }
        catch (Exception error) { _lastError = error.Message; return 1; }
    }

    /// <summary>Returns required UTF-8 capacity including NUL, or -1 for invalid arguments.</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) }, EntryPoint = "fb_last_error")]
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

    // ABI version is independent of the package version. New compatible exports retain version 1.
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) }, EntryPoint = "fb_abi_version")]
    public static int AbiVersion() => 1;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) }, EntryPoint = "fb_set_value")]
    public static int SetValue(long handle, byte* name, int nameLength, NativeValue* value)
    {
        try
        {
            if (value == null) throw new ArgumentException("Null value buffer.");
            string parameter = ReadUtf8(name, nameLength);
            var scalar = value->ToScalar();
            var entry = GetContext(handle);
            lock (entry.Gate)
            {
                EnsureActive(entry);
                entry.Context.SetParameter(parameter, scalar);
            }
            _lastError = null;
            return 0;
        }
        catch (Exception error) { _lastError = error.Message; return 1; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) }, EntryPoint = "fb_evaluate_value")]
    public static int EvaluateValue(long handle, NativeValue* result)
    {
        try
        {
            if (result == null) throw new ArgumentException("Null result buffer.");
            *result = default;
            var entry = GetContext(handle);
            lock (entry.Gate)
            {
                EnsureActive(entry);
                *result = NativeValue.FromScalar(entry.Context.Evaluate());
            }
            _lastError = null;
            return 0;
        }
        catch (Exception error) { _lastError = error.Message; return 1; }
    }

    private static string ReadUtf8(byte* text, int length)
    {
        if (text == null || length <= 0 || length > FormulaLimits.Default.MaxDocumentCharacters)
            throw new ArgumentException("Invalid UTF-8 buffer or length (maximum 1 MiB).");
        return Utf8.GetString(new ReadOnlySpan<byte>(text, length));
    }
    private static long AddContext(EvaluationContext context)
    {
        var entry = new ContextEntry(context);
        lock (Gate)
        {
            long token = checked(_nextHandle + 1);
            Contexts.Add(token, entry);
            _nextHandle = token;
            return token;
        }
    }
    private static ContextEntry GetContext(long handle)
    {
        lock (Gate) return Contexts.TryGetValue(handle, out var context)
            ? context : throw new ArgumentException("Invalid or released formula handle.");
    }
    private static OperationRegistry GetRegistry(long handle)
    {
        lock (Gate) return Registries.TryGetValue(handle, out var registry)
            ? registry : throw new ArgumentException("Invalid or released registry handle.");
    }
    private static void EnsureActive(ContextEntry entry)
    {
        if (entry.Released) throw new ArgumentException("Invalid or released formula handle.");
    }
}
