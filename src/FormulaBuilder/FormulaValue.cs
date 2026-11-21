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
using System.Globalization;

namespace FormulaBuilder;

// This order defines numeric promotion. Boolean is never converted to a number.
public enum FormulaType { Boolean, Int32, Int64, Single, Double, Decimal }

/// <summary>An unboxed, immutable scalar. Floating point values must be finite.</summary>
public readonly struct FormulaValue : IEquatable<FormulaValue>
{
    private readonly long _integer;
    private readonly double _floating;
    private readonly decimal _decimal;
    public FormulaType Type { get; }
    public bool IsNumeric => Type != FormulaType.Boolean;

    private FormulaValue(FormulaType type, long integer = 0, double floating = 0, decimal decimalValue = 0)
    { Type = type; _integer = integer; _floating = floating; _decimal = decimalValue; }

    public static FormulaValue From(bool value) => new(FormulaType.Boolean, integer: value ? 1 : 0);
    public static FormulaValue From(int value) => new(FormulaType.Int32, integer: value);
    public static FormulaValue From(long value) => new(FormulaType.Int64, integer: value);
    public static FormulaValue From(float value) => float.IsFinite(value) ? new(FormulaType.Single, floating: value) : throw new ArithmeticException("A scalar must be finite.");
    public static FormulaValue From(double value) => double.IsFinite(value) ? new(FormulaType.Double, floating: value) : throw new ArithmeticException("A scalar must be finite.");
    public static FormulaValue From(decimal value) => new(FormulaType.Decimal, decimalValue: value);

    public bool AsBoolean() => Type == FormulaType.Boolean ? _integer != 0 : throw new InvalidOperationException("Expected a Boolean.");
    public long AsInt64() => Type is FormulaType.Int32 or FormulaType.Int64 ? _integer : throw new InvalidOperationException("Expected an integer.");
    public double AsDouble() => Type switch
    {
        FormulaType.Int32 or FormulaType.Int64 => _integer,
        FormulaType.Single or FormulaType.Double => _floating,
        FormulaType.Decimal => (double)_decimal,
        _ => throw new InvalidOperationException("Expected a number.")
    };
    public decimal AsDecimal() => Type switch
    {
        FormulaType.Int32 or FormulaType.Int64 => _integer,
        FormulaType.Single => checked((decimal)(float)_floating),
        FormulaType.Double => checked((decimal)_floating),
        FormulaType.Decimal => _decimal,
        _ => throw new InvalidOperationException("Expected a number.")
    };

    /// <summary>Converts numeric types. Downcasts truncate fractional integers; overflow always throws.</summary>
    public FormulaValue ConvertTo(FormulaType type, bool acceptsUpcasting = true, bool acceptsDowncasting = false)
    {
        if ((uint)type > (uint)FormulaType.Decimal) throw new ArgumentOutOfRangeException(nameof(type));
        if (Type == type) return this;
        if (!IsNumeric || type == FormulaType.Boolean) throw new InvalidOperationException("Boolean/numeric conversion is not supported.");
        if (type > Type ? !acceptsUpcasting : !acceptsDowncasting)
            throw new InvalidOperationException($"Conversion from {Type} to {type} is disabled.");
        return type switch
        {
            FormulaType.Int32 => From(ToInt32Checked()),
            FormulaType.Int64 => From(ToInt64Checked()),
            FormulaType.Single => From(ToSingle()),
            FormulaType.Double => From(AsDouble()),
            FormulaType.Decimal => From(AsDecimal()),
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };
    }

    private int ToInt32Checked() => Type switch
    {
        FormulaType.Int32 or FormulaType.Int64 => checked((int)_integer),
        FormulaType.Single or FormulaType.Double => checked((int)_floating),
        FormulaType.Decimal => checked((int)_decimal),
        _ => throw new InvalidOperationException("Expected a number.")
    };
    private long ToInt64Checked() => Type switch
    {
        FormulaType.Int32 or FormulaType.Int64 => _integer,
        FormulaType.Single or FormulaType.Double => checked((long)_floating),
        FormulaType.Decimal => checked((long)_decimal),
        _ => throw new InvalidOperationException("Expected a number.")
    };
    private float ToSingle() => Type switch
    {
        FormulaType.Int32 or FormulaType.Int64 => _integer,
        FormulaType.Single or FormulaType.Double => (float)_floating,
        FormulaType.Decimal => (float)_decimal,
        _ => throw new InvalidOperationException("Expected a number.")
    };

    public static FormulaValue Parse(FormulaType type, string text) => type switch
    {
        FormulaType.Boolean => From(bool.Parse(text)),
        FormulaType.Int32 => From(int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture)),
        FormulaType.Int64 => From(long.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture)),
        FormulaType.Single => From(float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)),
        FormulaType.Double => From(double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)),
        FormulaType.Decimal => From(decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)),
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    public override string ToString() => Type switch
    {
        FormulaType.Boolean => _integer == 0 ? "false" : "true",
        FormulaType.Int32 or FormulaType.Int64 => _integer.ToString(CultureInfo.InvariantCulture),
        FormulaType.Single => ((float)_floating).ToString("R", CultureInfo.InvariantCulture),
        FormulaType.Double => _floating.ToString("R", CultureInfo.InvariantCulture),
        FormulaType.Decimal => _decimal.ToString(CultureInfo.InvariantCulture),
        _ => throw new InvalidOperationException("Invalid scalar type.")
    };
    public bool Equals(FormulaValue other) => Type == other.Type && _integer == other._integer && _floating == other._floating && _decimal == other._decimal;
    public override bool Equals(object? obj) => obj is FormulaValue other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Type, _integer, _floating, _decimal);
    public static bool operator ==(FormulaValue left, FormulaValue right) => left.Equals(right);
    public static bool operator !=(FormulaValue left, FormulaValue right) => !left.Equals(right);
}
