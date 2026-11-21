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

namespace FormulaBuilder;

internal static class BuiltInOperations
{
    internal static void Register(OperationRegistry registry)
    {
        RegisterConstants(registry);
        RegisterArithmetic(registry);
        RegisterLogical(registry);
        RegisterComparisons(registry);
        RegisterTrigonometry(registry);
        RegisterStatistics(registry);
    }

    private static void Add(OperationRegistry registry, string ns, string name, int min, int max,
        OperationEvaluator evaluate, ReturnSettings? returns = null, EvaluationStrategy strategy = EvaluationStrategy.Eager)
        => registry.Register(new OperationDefinition(ns, name, min, max, evaluate, returns, strategy));

    private static void RegisterConstants(OperationRegistry registry)
    {
        Add(registry, "constant", "pi", 0, 0, static _ => FormulaValue.From(Math.PI));
        Add(registry, "constant", "e", 0, 0, static _ => FormulaValue.From(Math.E));
        Add(registry, "constant", "tau", 0, 0, static _ => FormulaValue.From(Math.Tau));
    }

    private static void RegisterArithmetic(OperationRegistry registry)
    {
        Add(registry, "arithmetic", "add", 2, int.MaxValue, static a => Fold(a, '+'));
        Add(registry, "arithmetic", "subtract", 2, 2, static a => Fold(a, '-'));
        Add(registry, "arithmetic", "multiply", 2, int.MaxValue, static a => Fold(a, '*'));
        Add(registry, "arithmetic", "divide", 2, 2, static a => Fold(a, '/'));
        Add(registry, "arithmetic", "remainder", 2, 2, static a => Fold(a, '%'));
        Add(registry, "arithmetic", "negate", 1, 1, static a => Negate(a[0]));
        Add(registry, "arithmetic", "abs", 1, 1, static a => Compare(a[0], FormulaValue.From(0)) < 0 ? Negate(a[0]) : RequireNumber(a[0]));
        Add(registry, "arithmetic", "sign", 1, 1, static a => FormulaValue.From(Compare(a[0], FormulaValue.From(0))));
        Add(registry, "arithmetic", "power", 2, 2, static a => FormulaValue.From(Math.Pow(a[0].AsDouble(), a[1].AsDouble())));
        Add(registry, "arithmetic", "sqrt", 1, 1, static a => FormulaValue.From(Math.Sqrt(a[0].AsDouble())));
        Add(registry, "arithmetic", "cbrt", 1, 1, static a => FormulaValue.From(Math.Cbrt(a[0].AsDouble())));
        Add(registry, "arithmetic", "exp", 1, 1, static a => FormulaValue.From(Math.Exp(a[0].AsDouble())));
        Add(registry, "arithmetic", "log", 1, 2, static a => FormulaValue.From(a.Length == 1 ? Math.Log(a[0].AsDouble()) : Math.Log(a[0].AsDouble(), a[1].AsDouble())));
        Add(registry, "arithmetic", "log2", 1, 1, static a => FormulaValue.From(Math.Log2(a[0].AsDouble())));
        Add(registry, "arithmetic", "log10", 1, 1, static a => FormulaValue.From(Math.Log10(a[0].AsDouble())));
        Add(registry, "arithmetic", "floor", 1, 1, static a => Round(a[0], 0, 'f'));
        Add(registry, "arithmetic", "ceiling", 1, 1, static a => Round(a[0], 0, 'c'));
        Add(registry, "arithmetic", "truncate", 1, 1, static a => Round(a[0], 0, 't'));
        Add(registry, "arithmetic", "round", 1, 2, static a => Round(a[0], a.Length == 1 ? 0 : checked((int)a[1].AsInt64()), 'r'));
        Add(registry, "arithmetic", "min", 1, int.MaxValue, static a => Extreme(a, false));
        Add(registry, "arithmetic", "max", 1, int.MaxValue, static a => Extreme(a, true));
        Add(registry, "arithmetic", "clamp", 3, 3, static a => Clamp(a));
    }

    private static void RegisterLogical(OperationRegistry registry)
    {
        Add(registry, "logical", "and", 1, int.MaxValue, static _ => default, strategy: EvaluationStrategy.And);
        Add(registry, "logical", "or", 1, int.MaxValue, static _ => default, strategy: EvaluationStrategy.Or);
        Add(registry, "logical", "not", 1, 1, static a => FormulaValue.From(!a[0].AsBoolean()));
        Add(registry, "logical", "xor", 2, 2, static a => FormulaValue.From(a[0].AsBoolean() ^ a[1].AsBoolean()));
        Add(registry, "logical", "if", 3, 3, static _ => default, strategy: EvaluationStrategy.Conditional);
    }

    private static void RegisterComparisons(OperationRegistry registry)
    {
        Add(registry, "comparison", "equal", 2, 2, static a => FormulaValue.From(Equal(a[0], a[1])));
        Add(registry, "comparison", "not_equal", 2, 2, static a => FormulaValue.From(!Equal(a[0], a[1])));
        Add(registry, "comparison", "less", 2, 2, static a => FormulaValue.From(Compare(a[0], a[1]) < 0));
        Add(registry, "comparison", "less_or_equal", 2, 2, static a => FormulaValue.From(Compare(a[0], a[1]) <= 0));
        Add(registry, "comparison", "greater", 2, 2, static a => FormulaValue.From(Compare(a[0], a[1]) > 0));
        Add(registry, "comparison", "greater_or_equal", 2, 2, static a => FormulaValue.From(Compare(a[0], a[1]) >= 0));
    }

    private static void RegisterTrigonometry(OperationRegistry registry)
    {
        Add(registry, "trigonometry", "sin", 1, 1, static a => FormulaValue.From(Math.Sin(a[0].AsDouble())));
        Add(registry, "trigonometry", "cos", 1, 1, static a => FormulaValue.From(Math.Cos(a[0].AsDouble())));
        Add(registry, "trigonometry", "tan", 1, 1, static a => FormulaValue.From(Math.Tan(a[0].AsDouble())));
        Add(registry, "trigonometry", "asin", 1, 1, static a => FormulaValue.From(Math.Asin(a[0].AsDouble())));
        Add(registry, "trigonometry", "acos", 1, 1, static a => FormulaValue.From(Math.Acos(a[0].AsDouble())));
        Add(registry, "trigonometry", "atan", 1, 1, static a => FormulaValue.From(Math.Atan(a[0].AsDouble())));
        Add(registry, "trigonometry", "atan2", 2, 2, static a => FormulaValue.From(Math.Atan2(a[0].AsDouble(), a[1].AsDouble())));
        Add(registry, "trigonometry", "sinh", 1, 1, static a => FormulaValue.From(Math.Sinh(a[0].AsDouble())));
        Add(registry, "trigonometry", "cosh", 1, 1, static a => FormulaValue.From(Math.Cosh(a[0].AsDouble())));
        Add(registry, "trigonometry", "tanh", 1, 1, static a => FormulaValue.From(Math.Tanh(a[0].AsDouble())));
        Add(registry, "trigonometry", "asinh", 1, 1, static a => FormulaValue.From(Math.Asinh(a[0].AsDouble())));
        Add(registry, "trigonometry", "acosh", 1, 1, static a => FormulaValue.From(Math.Acosh(a[0].AsDouble())));
        Add(registry, "trigonometry", "atanh", 1, 1, static a => FormulaValue.From(Math.Atanh(a[0].AsDouble())));
        Add(registry, "trigonometry", "to_radians", 1, 1, static a => FormulaValue.From(a[0].AsDouble() * (Math.PI / 180)));
        Add(registry, "trigonometry", "to_degrees", 1, 1, static a => FormulaValue.From(a[0].AsDouble() * (180 / Math.PI)));
    }

    private static void RegisterStatistics(OperationRegistry registry)
    {
        Add(registry, "statistical", "count", 1, int.MaxValue, static a => { Promote(a); return FormulaValue.From(a.Length); });
        Add(registry, "statistical", "sum", 1, int.MaxValue, static a => Fold(a, '+'));
        Add(registry, "statistical", "mean", 1, int.MaxValue, static a => FormulaValue.From(Mean(a)));
        Add(registry, "statistical", "median", 1, int.MaxValue, static a => FormulaValue.From(Median(a)));
        Add(registry, "statistical", "min", 1, int.MaxValue, static a => Extreme(a, false));
        Add(registry, "statistical", "max", 1, int.MaxValue, static a => Extreme(a, true));
        Add(registry, "statistical", "variance", 1, int.MaxValue, static a => FormulaValue.From(Variance(a, false)));
        Add(registry, "statistical", "variance_sample", 2, int.MaxValue, static a => FormulaValue.From(Variance(a, true)));
        Add(registry, "statistical", "stddev", 1, int.MaxValue, static a => FormulaValue.From(Math.Sqrt(Variance(a, false))));
        Add(registry, "statistical", "stddev_sample", 2, int.MaxValue, static a => FormulaValue.From(Math.Sqrt(Variance(a, true))));
    }

    private static FormulaValue RequireNumber(FormulaValue value) => value.IsNumeric ? value : throw new InvalidOperationException("Expected a number.");
    private static FormulaType Promote(ReadOnlySpan<FormulaValue> values)
    {
        FormulaType type = FormulaType.Int32;
        for (int i = 0; i < values.Length; i++)
        {
            RequireNumber(values[i]);
            if (values[i].Type > type) type = values[i].Type;
        }
        return type;
    }
    private static FormulaValue Fold(ReadOnlySpan<FormulaValue> values, char operation)
    {
        FormulaType type = Promote(values);
        var result = values[0].ConvertTo(type);
        for (int i = 1; i < values.Length; i++)
        {
            var right = values[i].ConvertTo(type);
            result = type switch
            {
                FormulaType.Decimal => CalculateDecimal(result, right, operation),
                FormulaType.Int32 or FormulaType.Int64 => CalculateInteger(result, right, operation, type),
                _ => CalculateFloatingPoint(result, right, operation, type)
            };
        }
        return result;
    }

    private static FormulaValue CalculateDecimal(FormulaValue left, FormulaValue right, char operation)
    {
        decimal l = left.AsDecimal(), r = right.AsDecimal();
        return FormulaValue.From(operation switch
        {
            '+' => checked(l + r), '-' => checked(l - r), '*' => checked(l * r),
            '/' => l / r, _ => l % r
        });
    }

    private static FormulaValue CalculateInteger(FormulaValue left, FormulaValue right, char operation, FormulaType type)
    {
        long l = left.AsInt64(), r = right.AsInt64();
        long result = operation switch
        {
            '+' => checked(l + r), '-' => checked(l - r), '*' => checked(l * r),
            '/' => l / r, _ => l % r
        };
        return type == FormulaType.Int32 ? FormulaValue.From(checked((int)result)) : FormulaValue.From(result);
    }

    private static FormulaValue CalculateFloatingPoint(FormulaValue left, FormulaValue right, char operation, FormulaType type)
    {
        double l = left.AsDouble(), r = right.AsDouble();
        if (r == 0 && operation is '/' or '%') throw new DivideByZeroException();
        double result = operation switch
        {
            '+' => l + r, '-' => l - r, '*' => l * r, '/' => l / r, _ => l % r
        };
        return type == FormulaType.Single ? FormulaValue.From((float)result) : FormulaValue.From(result);
    }

    private static FormulaValue Negate(FormulaValue value) => value.Type switch
    {
        FormulaType.Int32 => FormulaValue.From(checked(-(int)value.AsInt64())),
        FormulaType.Int64 => FormulaValue.From(checked(-value.AsInt64())),
        FormulaType.Single => FormulaValue.From(-(float)value.AsDouble()),
        FormulaType.Double => FormulaValue.From(-value.AsDouble()),
        FormulaType.Decimal => FormulaValue.From(-value.AsDecimal()),
        _ => throw new InvalidOperationException("Expected a number.")
    };
    private static int Compare(FormulaValue left, FormulaValue right)
    {
        RequireNumber(left); RequireNumber(right);
        FormulaType type = left.Type > right.Type ? left.Type : right.Type;
        if (type == FormulaType.Decimal) return left.AsDecimal().CompareTo(right.AsDecimal());
        if (type is FormulaType.Int32 or FormulaType.Int64) return left.AsInt64().CompareTo(right.AsInt64());
        return left.ConvertTo(type).AsDouble().CompareTo(right.ConvertTo(type).AsDouble());
    }
    private static bool Equal(FormulaValue left, FormulaValue right)
    {
        if (!left.IsNumeric || !right.IsNumeric) return left.AsBoolean() == right.AsBoolean();
        return Compare(left, right) == 0;
    }
    private static FormulaValue Extreme(ReadOnlySpan<FormulaValue> a, bool maximum)
    {
        FormulaType type = Promote(a);
        var result = a[0];
        for (int i = 1; i < a.Length; i++) if (maximum ? Compare(a[i], result) > 0 : Compare(a[i], result) < 0) result = a[i];
        return result.ConvertTo(type);
    }
    private static FormulaValue Clamp(ReadOnlySpan<FormulaValue> a)
    {
        FormulaType type = Promote(a);
        if (Compare(a[1], a[2]) > 0) throw new ArgumentException("Clamp minimum exceeds maximum.");
        return (Compare(a[0], a[1]) < 0 ? a[1] : Compare(a[0], a[2]) > 0 ? a[2] : a[0]).ConvertTo(type);
    }
    private static FormulaValue Round(FormulaValue value, int digits, char mode)
    {
        RequireNumber(value);
        if (digits < 0 || digits > (value.Type == FormulaType.Decimal ? 28 : 15)) throw new ArgumentOutOfRangeException(nameof(digits));
        if (value.Type is FormulaType.Int32 or FormulaType.Int64) return value;
        if (value.Type == FormulaType.Decimal)
        {
            decimal n = value.AsDecimal();
            return FormulaValue.From(mode switch { 'f' => Math.Floor(n), 'c' => Math.Ceiling(n), 't' => Math.Truncate(n), _ => Math.Round(n, digits, MidpointRounding.ToEven) });
        }
        double d = value.AsDouble();
        double rounded = mode switch { 'f' => Math.Floor(d), 'c' => Math.Ceiling(d), 't' => Math.Truncate(d), _ => Math.Round(d, digits, MidpointRounding.ToEven) };
        return value.Type == FormulaType.Single ? FormulaValue.From((float)rounded) : FormulaValue.From(rounded);
    }
    private static double Mean(ReadOnlySpan<FormulaValue> a)
    {
        double mean = 0;
        for (int i = 0; i < a.Length; i++)
        {
            double x = a[i].AsDouble();
            // Opposite signs can overflow x - mean even when the mean is finite.
            mean = Math.Sign(x) == Math.Sign(mean)
                ? mean + (x - mean) / (i + 1)
                : mean * (i / (i + 1d)) + x / (i + 1);
        }
        return mean;
    }
    private static double Variance(ReadOnlySpan<FormulaValue> a, bool sample)
    {
        double mean = 0, m2 = 0;
        for (int i = 0; i < a.Length; i++)
        {
            double x = a[i].AsDouble(), delta = x - mean;
            mean += delta / (i + 1);
            m2 += delta * (x - mean);
        }
        return m2 / (sample ? a.Length - 1 : a.Length);
    }
    // Select ranks without allocating or modifying caller-owned operand storage.
    private static double Median(ReadOnlySpan<FormulaValue> a)
    {
        Promote(a);
        double lower = 0, upper = 0;
        int lowerRank = (a.Length - 1) / 2, upperRank = a.Length / 2;
        for (int i = 0; i < a.Length; i++)
        {
            CountRanks(a, a[i], out int below, out int equal);
            if (below <= lowerRank && lowerRank < below + equal) lower = a[i].AsDouble();
            if (below <= upperRank && upperRank < below + equal) upper = a[i].AsDouble();
        }
        if (lower == upper) return lower;
        return Math.Sign(lower) == Math.Sign(upper) ? lower + (upper - lower) / 2 : (lower + upper) / 2;
    }

    private static void CountRanks(ReadOnlySpan<FormulaValue> values, FormulaValue candidate, out int below, out int equal)
    {
        below = 0;
        equal = 0;
        for (int i = 0; i < values.Length; i++)
        {
            int comparison = Compare(values[i], candidate);
            if (comparison < 0) below++;
            else if (comparison == 0) equal++;
        }
    }
}
