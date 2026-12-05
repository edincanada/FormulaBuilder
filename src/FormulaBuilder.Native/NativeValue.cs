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
using System.Runtime.InteropServices;

namespace FormulaBuilder.Native;

/// <summary>Fixed 24-byte scalar wire representation. No managed references or platform-sized fields.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct NativeValue
{
    public int Type;
    public uint Flags;
    public ulong Low;
    public ulong High;

    internal readonly FormulaValue ToScalar()
    {
        if (Type == 5)
        {
            if ((Flags & 0x7f00ffffu) != 0 || ((Flags >> 16) & 255) > 28 || High > uint.MaxValue)
                throw new ArgumentException("Invalid Decimal representation.");
            return FormulaValue.From(new decimal(unchecked((int)Low), unchecked((int)(Low >> 32)),
                unchecked((int)High), (Flags & 0x80000000u) != 0, (byte)(Flags >> 16)));
        }
        if (Flags != 0 || High != 0) throw new ArgumentException("Unused scalar fields must be zero.");
        return Type switch
        {
            0 when Low <= 1 => FormulaValue.From(Low != 0),
            1 when unchecked((long)Low) is >= int.MinValue and <= int.MaxValue => FormulaValue.From(unchecked((int)Low)),
            2 => FormulaValue.From(unchecked((long)Low)),
            3 when Low <= uint.MaxValue => FormulaValue.From(BitConverter.Int32BitsToSingle(unchecked((int)Low))),
            4 => FormulaValue.From(BitConverter.Int64BitsToDouble(unchecked((long)Low))),
            _ => throw new ArgumentException("Invalid scalar type or payload.")
        };
    }

    internal static NativeValue FromScalar(FormulaValue value)
    {
        var result = new NativeValue { Type = (int)value.Type };
        switch (value.Type)
        {
            case FormulaType.Boolean: result.Low = value.AsBoolean() ? 1ul : 0; break;
            case FormulaType.Int32:
            case FormulaType.Int64: result.Low = unchecked((ulong)value.AsInt64()); break;
            case FormulaType.Single: result.Low = unchecked((uint)BitConverter.SingleToInt32Bits((float)value.AsDouble())); break;
            case FormulaType.Double: result.Low = unchecked((ulong)BitConverter.DoubleToInt64Bits(value.AsDouble())); break;
            case FormulaType.Decimal:
                Span<int> bits = stackalloc int[4];
                decimal.GetBits(value.AsDecimal(), bits);
                result.Low = (uint)bits[0] | ((ulong)(uint)bits[1] << 32);
                result.High = (uint)bits[2];
                result.Flags = (uint)bits[3];
                break;
        }
        return result;
    }
}
