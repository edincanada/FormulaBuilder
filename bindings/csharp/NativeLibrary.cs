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
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace FormulaBuilder.NativeInterop;

public enum ScalarType { Boolean, Int32, Int64, Single, Double, Decimal }

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct Scalar
{
    public ScalarType Type;
    public uint Flags;
    public ulong Low;
    public ulong High;
    public static Scalar From(bool value) => new() { Type = ScalarType.Boolean, Low = value ? 1ul : 0 };
    public static Scalar From(int value) => new() { Type = ScalarType.Int32, Low = unchecked((ulong)(long)value) };
    public static Scalar From(long value) => new() { Type = ScalarType.Int64, Low = unchecked((ulong)value) };
    public static Scalar From(float value) => new() { Type = ScalarType.Single, Low = unchecked((uint)BitConverter.SingleToInt32Bits(value)) };
    public static Scalar From(double value) => new() { Type = ScalarType.Double, Low = unchecked((ulong)BitConverter.DoubleToInt64Bits(value)) };
    public static Scalar From(decimal value)
    {
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(value, bits);
        return new() { Type = ScalarType.Decimal, Flags = (uint)bits[3], Low = (uint)bits[0] | ((ulong)(uint)bits[1] << 32), High = (uint)bits[2] };
    }
    public readonly bool AsBoolean() => Type == ScalarType.Boolean ? Low != 0 : throw new InvalidOperationException("Expected Boolean.");
    public readonly long AsInt64() => Type is ScalarType.Int32 or ScalarType.Int64 ? unchecked((long)Low) : throw new InvalidOperationException("Expected integer.");
    public readonly double AsDouble() => Type switch {
        ScalarType.Single => BitConverter.Int32BitsToSingle(unchecked((int)Low)),
        ScalarType.Double => BitConverter.Int64BitsToDouble(unchecked((long)Low)),
        _ => throw new InvalidOperationException("Expected floating point.") };
    public readonly decimal AsDecimal() => Type == ScalarType.Decimal
        ? new decimal(unchecked((int)Low), unchecked((int)(Low >> 32)), unchecked((int)High), (Flags & 0x80000000u) != 0, (byte)(Flags >> 16))
        : throw new InvalidOperationException("Expected Decimal.");
}

/// <summary>Explicitly loads an ABI-v1 library for process lifetime. No reflection or marshalling stubs.</summary>
public sealed unsafe class NativeLibrary
{
    private readonly delegate* unmanaged[Cdecl]<int> _version;
    private readonly delegate* unmanaged[Cdecl]<byte*, int, long*, int> _create;
    private readonly delegate* unmanaged[Cdecl]<long*, int> _registryCreate;
    private readonly delegate* unmanaged[Cdecl]<long, byte*, int, byte*, int, int> _register;
    private readonly delegate* unmanaged[Cdecl]<long, byte*, int, byte*, int, long*, int> _compile;
    private readonly delegate* unmanaged[Cdecl]<long, int> _registryRelease;
    private readonly delegate* unmanaged[Cdecl]<long, byte*, int, Scalar*, int> _set;
    private readonly delegate* unmanaged[Cdecl]<long, Scalar*, int> _evaluate;
    private readonly delegate* unmanaged[Cdecl]<long, int> _release;
    private readonly delegate* unmanaged[Cdecl]<byte*, int, int> _error;
    public NativeLibrary(string path)
    {
        nint module = System.Runtime.InteropServices.NativeLibrary.Load(System.IO.Path.GetFullPath(path));
        _version = (delegate* unmanaged[Cdecl]<int>)Symbol(module, "fb_abi_version");
        if (_version() != 1) throw new NotSupportedException("Unsupported FormulaBuilder ABI.");
        _create = (delegate* unmanaged[Cdecl]<byte*, int, long*, int>)Symbol(module, "fb_create_json");
        _registryCreate = (delegate* unmanaged[Cdecl]<long*, int>)Symbol(module, "fb_registry_create");
        _register = (delegate* unmanaged[Cdecl]<long, byte*, int, byte*, int, int>)Symbol(module, "fb_register_formulas");
        _compile = (delegate* unmanaged[Cdecl]<long, byte*, int, byte*, int, long*, int>)Symbol(module, "fb_compile");
        _registryRelease = (delegate* unmanaged[Cdecl]<long, int>)Symbol(module, "fb_registry_release");
        _set = (delegate* unmanaged[Cdecl]<long, byte*, int, Scalar*, int>)Symbol(module, "fb_set_value");
        _evaluate = (delegate* unmanaged[Cdecl]<long, Scalar*, int>)Symbol(module, "fb_evaluate_value");
        _release = (delegate* unmanaged[Cdecl]<long, int>)Symbol(module, "fb_release");
        _error = (delegate* unmanaged[Cdecl]<byte*, int, int>)Symbol(module, "fb_last_error");
    }
    private static nint Symbol(nint module, string name) => System.Runtime.InteropServices.NativeLibrary.GetExport(module, name);
    private void Check(int status)
    {
        if (status == 0) return;
        int length = _error(null, 0);
        if (length <= 0) throw new InvalidOperationException("Native error unavailable.");
        byte[] buffer = new byte[length];
        fixed (byte* p = buffer) _error(p, length);
        throw new InvalidOperationException(Encoding.UTF8.GetString(buffer, 0, length - 1));
    }
    public NativeFormula CreateJson(string json)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json); long handle;
        fixed (byte* p = bytes) Check(_create(p, bytes.Length, &handle));
        return new NativeFormula(this, handle);
    }
    public NativeRegistry CreateRegistry() { long handle; Check(_registryCreate(&handle)); return new NativeRegistry(this, handle); }
    internal void Register(long handle, string format, string document)
    {
        byte[] f = Encoding.UTF8.GetBytes(format), d = Encoding.UTF8.GetBytes(document);
        fixed (byte* fp = f, dp = d) Check(_register(handle, fp, f.Length, dp, d.Length));
    }
    internal NativeFormula Compile(long registry, string ns, string name)
    {
        byte[] n = Encoding.UTF8.GetBytes(ns), m = Encoding.UTF8.GetBytes(name); long handle;
        fixed (byte* np = n, mp = m) Check(_compile(registry, np, n.Length, mp, m.Length, &handle));
        return new NativeFormula(this, handle);
    }
    internal void Set(long handle, string name, Scalar value)
    {
        byte[] n = Encoding.UTF8.GetBytes(name);
        fixed (byte* p = n) Check(_set(handle, p, n.Length, &value));
    }
    internal Scalar Evaluate(long handle) { Scalar result; Check(_evaluate(handle, &result)); return result; }
    internal void Release(long handle, bool registry) => Check(registry ? _registryRelease(handle) : _release(handle));
}

public sealed class NativeFormula : IDisposable
{
    private readonly NativeLibrary _library;
    private long _handle;
    internal NativeFormula(NativeLibrary library, long handle) { _library = library; _handle = handle; }
    ~NativeFormula() { try { Dispose(); } catch { /* Finalizers cannot report errors. */ } }
    private long Handle => _handle != 0 ? _handle : throw new ObjectDisposedException(nameof(NativeFormula));
    public void Set(string name, Scalar value) => _library.Set(Handle, name, value);
    public Scalar Evaluate() => _library.Evaluate(Handle);
    public void Dispose() { if (_handle == 0) return; _library.Release(_handle, false); _handle = 0; GC.SuppressFinalize(this); }
}
public sealed class NativeRegistry : IDisposable
{
    private readonly NativeLibrary _library;
    private long _handle;
    internal NativeRegistry(NativeLibrary library, long handle) { _library = library; _handle = handle; }
    ~NativeRegistry() { try { Dispose(); } catch { /* Finalizers cannot report errors. */ } }
    private long Handle => _handle != 0 ? _handle : throw new ObjectDisposedException(nameof(NativeRegistry));
    public void Register(string format, string document) => _library.Register(Handle, format, document);
    public NativeFormula Compile(string ns, string name) => _library.Compile(Handle, ns, name);
    public void Dispose() { if (_handle == 0) return; _library.Release(_handle, true); _handle = 0; GC.SuppressFinalize(this); }
}
