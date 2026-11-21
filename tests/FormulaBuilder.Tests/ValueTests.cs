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
using Xunit;

namespace FormulaBuilder.Tests;

public sealed class ValueTests
{
    [Fact]
    public void NumericConversionMatrixAndRoundTripText()
    {
        foreach (var source in new[] { FormulaType.Int32, FormulaType.Int64, FormulaType.Single, FormulaType.Double, FormulaType.Decimal })
        {
            var original = FormulaValue.From(3).ConvertTo(source);
            Assert.True(original.IsNumeric);
            Assert.Equal(original, FormulaValue.Parse(source, original.ToString()));
            foreach (var target in new[] { FormulaType.Int32, FormulaType.Int64, FormulaType.Single, FormulaType.Double, FormulaType.Decimal })
                Assert.Equal(3d, original.ConvertTo(target, true, true).AsDouble());
        }
        Assert.Equal(3L, FormulaValue.From(3.9).ConvertTo(FormulaType.Int64, true, true).AsInt64());
        Assert.Throws<InvalidOperationException>(() => FormulaValue.From(3d).ConvertTo(FormulaType.Int32));
        Assert.Throws<InvalidOperationException>(() => FormulaValue.From(3).ConvertTo(FormulaType.Int64, false));
        Assert.Throws<OverflowException>(() => FormulaValue.From(double.MaxValue).ConvertTo(FormulaType.Int32, true, true));
        Assert.Throws<ArithmeticException>(() => FormulaValue.From(double.MaxValue).ConvertTo(FormulaType.Single, true, true));
        Assert.Throws<InvalidOperationException>(() => FormulaValue.From(true).ConvertTo(FormulaType.Int32));
        Assert.Throws<InvalidOperationException>(() => FormulaValue.From(1).ConvertTo(FormulaType.Boolean));
        Assert.Throws<ArgumentOutOfRangeException>(() => FormulaValue.From(1).ConvertTo((FormulaType)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => FormulaValue.Parse((FormulaType)99, "1"));
        Assert.Throws<InvalidOperationException>(() => FormulaValue.From(true).AsDouble());
        Assert.Throws<InvalidOperationException>(() => FormulaValue.From(true).AsDecimal());
        Assert.Throws<InvalidOperationException>(() => FormulaValue.From(1d).AsInt64());
        Assert.Throws<InvalidOperationException>(() => FormulaValue.From(1).AsBoolean());
        Assert.Throws<ArithmeticException>(() => FormulaValue.From(float.NaN));
        Assert.Throws<ArithmeticException>(() => FormulaValue.From(double.PositiveInfinity));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1.1f)]
    [InlineData(-1.1f)]
    [InlineData(16777215f)]
    [InlineData(float.Epsilon)]
    public void SingleToDecimalConversionsMatchTypedCSharpCasts(float value)
    {
        // A parameter keeps the expected cast on the target runtime instead of the compiler's host runtime.
        var expected = checked((decimal)value);
        var original = FormulaValue.From(value);
        Assert.Equal(expected, original.AsDecimal());
        Assert.Equal(FormulaValue.From(expected), original.ConvertTo(FormulaType.Decimal));
    }

    [Fact]
    public void CheckedNumericConversionsMatchTypedCSharpCasts()
    {
        Assert.Equal(16777215L, FormulaValue.From(16777215f).ConvertTo(FormulaType.Int64, true, true).AsInt64());
        Assert.Equal(999999999999999L, FormulaValue.From(999999999999999.9).ConvertTo(FormulaType.Int64, true, true).AsInt64());
        Assert.Equal(FormulaValue.From((float)decimal.MaxValue), FormulaValue.From(decimal.MaxValue).ConvertTo(FormulaType.Single, true, true));
        Assert.Equal(FormulaValue.From((float)long.MaxValue), FormulaValue.From(long.MaxValue).ConvertTo(FormulaType.Single));
        Assert.Throws<OverflowException>(() => FormulaValue.From((double)long.MaxValue).ConvertTo(FormulaType.Int64, true, true));
        Assert.Throws<OverflowException>(() => FormulaValue.From(long.MaxValue).ConvertTo(FormulaType.Int32, true, true));
        Assert.Throws<OverflowException>(() => FormulaValue.From(decimal.MaxValue).ConvertTo(FormulaType.Int64, true, true));
    }

    [Fact]
    public void EqualityIsTyped()
    {
        var a = FormulaValue.From(1);
        Assert.True(a == FormulaValue.From(1));
        Assert.True(a != FormulaValue.From(1d));
        Assert.True(a.Equals((object)FormulaValue.From(1)));
        Assert.False(a.Equals(null));
        Assert.Equal(a.GetHashCode(), FormulaValue.From(1).GetHashCode());
        Assert.Equal(FormulaValue.From(true), FormulaValue.Parse(FormulaType.Boolean, "true"));
        Assert.False(default(FormulaValue).AsBoolean());
    }

    [Fact]
    public void PublicConstructorsRejectInvalidArguments()
    {
        Assert.Throws<ArgumentNullException>(() => new Formula(null!));
        Assert.Throws<ArgumentException>(() => new ParameterExpression("", FormulaType.Int32));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ParameterExpression("x", (FormulaType)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => ReturnSettings.Fixed((FormulaType)99));
        Assert.Throws<ArgumentException>(() => new OperationExpression("", "add"));
        Assert.Throws<ArgumentException>(() => new OperationExpression("x", ""));
        Assert.Throws<ArgumentNullException>(() => new OperationExpression("x", "y", (Expression[])null!));
        Assert.Throws<ArgumentException>(() => new OperationExpression("x", "y", new Expression[] { null! }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FormulaLimits(maxDepth: 257));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FormulaLimits(maxNodes: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FormulaLimits(maxOperands: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FormulaLimits(maxDocumentCharacters: 0));
        Assert.Throws<ArgumentException>(() => new OperationDefinition("", "y", 0, 0, static _ => default));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OperationDefinition("x", "y", 2, 1, static _ => default));
        Assert.Throws<ArgumentNullException>(() => new OperationDefinition("x", "y", 0, 0, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OperationDefinition("x", "y", 0, 0, static _ => default, strategy: (EvaluationStrategy)99));
        Assert.Throws<ArgumentException>(() => new OperationDefinition("x", "y", 0, 0, static _ => default, strategy: EvaluationStrategy.Conditional));
        Assert.Throws<ArgumentException>(() => new OperationDefinition("x", "y", 0, 0, static _ => default, strategy: EvaluationStrategy.And));
        Assert.Throws<ArgumentNullException>(() => new OperationRegistry().Register(null!));
    }
}
