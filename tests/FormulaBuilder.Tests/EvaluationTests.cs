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
using System.Threading.Tasks;
using Xunit;

namespace FormulaBuilder.Tests;

public sealed class EvaluationTests
{
    internal static ConstantExpression Number(double value) => new(FormulaValue.From(value));
    internal static ConstantExpression Integer(int value) => new(FormulaValue.From(value));
    internal static ConstantExpression Boolean(bool value) => new(FormulaValue.From(value));
    internal static FormulaValue Run(string ns, string op, params Expression[] operands)
        => new Formula(new OperationExpression(ns, op, operands)).Compile().CreateContext().Evaluate();

    [Fact]
    public void NestedFormulaCanBeReusedWithNewParameters()
    {
        var x = new ParameterExpression("x", FormulaType.Double);
        var formula = new Formula(new OperationExpression("arithmetic", "multiply",
            new OperationExpression("arithmetic", "add", x, Number(2)), x));
        var compiled = formula.Compile();
        var context = compiled.CreateContext();
        Assert.Equal(1, compiled.ParameterCount);
        Assert.Equal("x", compiled.GetParameter(0).Name);
        context.SetParameter("x", FormulaValue.From(3));
        Assert.Equal(15d, context.Evaluate().AsDouble());
        context.SetParameter(0, FormulaValue.From(5d));
        Assert.Equal(35d, compiled.Evaluate(context).AsDouble());
        context.ClearParameters();
        Assert.Throws<FormulaException>(() => context.Evaluate());
    }

    [Theory]
    [InlineData("arithmetic", "add", 8d, 2d, 10d)]
    [InlineData("arithmetic", "subtract", 8d, 2d, 6d)]
    [InlineData("arithmetic", "multiply", 8d, 2d, 16d)]
    [InlineData("arithmetic", "divide", 8d, 2d, 4d)]
    [InlineData("arithmetic", "remainder", 9d, 2d, 1d)]
    [InlineData("arithmetic", "power", 3d, 2d, 9d)]
    [InlineData("arithmetic", "log", 8d, 2d, 3d)]
    [InlineData("arithmetic", "min", 8d, 2d, 2d)]
    [InlineData("arithmetic", "max", 8d, 2d, 8d)]
    [InlineData("trigonometry", "atan2", 0d, 1d, 0d)]
    [InlineData("statistical", "mean", 8d, 2d, 5d)]
    [InlineData("statistical", "sum", 8d, 2d, 10d)]
    [InlineData("statistical", "median", 8d, 2d, 5d)]
    [InlineData("statistical", "min", 8d, 2d, 2d)]
    [InlineData("statistical", "max", 8d, 2d, 8d)]
    [InlineData("statistical", "count", 8d, 2d, 2d)]
    [InlineData("statistical", "variance", 8d, 2d, 9d)]
    [InlineData("statistical", "variance_sample", 8d, 2d, 18d)]
    [InlineData("statistical", "stddev", 8d, 2d, 3d)]
    public void BinaryMath(string ns, string op, double left, double right, double expected)
        => Assert.Equal(expected, Run(ns, op, Number(left), Number(right)).AsDouble(), 1e-12);

    [Theory]
    [InlineData("arithmetic", "negate", 2d, -2d)]
    [InlineData("arithmetic", "abs", -2d, 2d)]
    [InlineData("arithmetic", "abs", 2d, 2d)]
    [InlineData("arithmetic", "sign", -2d, -1d)]
    [InlineData("arithmetic", "sqrt", 9d, 3d)]
    [InlineData("arithmetic", "cbrt", 8d, 2d)]
    [InlineData("arithmetic", "exp", 0d, 1d)]
    [InlineData("arithmetic", "log", 1d, 0d)]
    [InlineData("arithmetic", "log2", 8d, 3d)]
    [InlineData("arithmetic", "log10", 100d, 2d)]
    [InlineData("arithmetic", "floor", 2.7, 2d)]
    [InlineData("arithmetic", "ceiling", 2.3, 3d)]
    [InlineData("arithmetic", "truncate", -2.7, -2d)]
    [InlineData("arithmetic", "round", 2.5, 2d)]
    [InlineData("trigonometry", "sin", 0d, 0d)]
    [InlineData("trigonometry", "cos", 0d, 1d)]
    [InlineData("trigonometry", "tan", 0d, 0d)]
    [InlineData("trigonometry", "asin", 0d, 0d)]
    [InlineData("trigonometry", "acos", 1d, 0d)]
    [InlineData("trigonometry", "atan", 0d, 0d)]
    [InlineData("trigonometry", "sinh", 0d, 0d)]
    [InlineData("trigonometry", "cosh", 0d, 1d)]
    [InlineData("trigonometry", "tanh", 0d, 0d)]
    [InlineData("trigonometry", "asinh", 0d, 0d)]
    [InlineData("trigonometry", "acosh", 1d, 0d)]
    [InlineData("trigonometry", "atanh", 0d, 0d)]
    [InlineData("trigonometry", "to_radians", 180d, Math.PI)]
    [InlineData("trigonometry", "to_degrees", Math.PI, 180d)]
    public void UnaryMath(string ns, string op, double input, double expected)
        => Assert.Equal(expected, Run(ns, op, Number(input)).AsDouble(), 1e-12);

    [Fact]
    public void ConstantsAndStatistics()
    {
        Assert.Equal(Math.PI, Run("constant", "pi").AsDouble());
        Assert.Equal(Math.E, Run("constant", "e").AsDouble());
        Assert.Equal(Math.Tau, Run("constant", "tau").AsDouble());
        Assert.Equal(Math.Sqrt(18), Run("statistical", "stddev_sample", Number(2), Number(8)).AsDouble(), 1e-12);
        Assert.Equal(2d, Run("statistical", "median", Integer(9), Integer(2), Integer(1)).AsDouble());
        Assert.Equal(2d, Run("statistical", "median", Integer(2), Integer(2), Integer(2), Integer(3)).AsDouble());
        Assert.Equal(7d, Run("statistical", "median", Integer(7)).AsDouble());
        Assert.Equal(0d, Run("statistical", "variance", Integer(7)).AsDouble());
        Assert.Equal(3d, Run("arithmetic", "clamp", Number(5), Number(1), Number(3)).AsDouble());
        Assert.Equal(1d, Run("arithmetic", "clamp", Number(0), Number(1), Number(3)).AsDouble());
        Assert.Equal(2d, Run("arithmetic", "clamp", Number(2), Number(1), Number(3)).AsDouble());
        Assert.Equal(1.23, Run("arithmetic", "round", Number(1.234), Integer(2)).AsDouble());
    }

    [Fact]
    public void MeanAndMedianHandleExtremeFiniteValues()
    {
        Assert.Equal(0d, Run("statistical", "mean", Number(double.MaxValue), Number(-double.MaxValue)).AsDouble());
        Assert.Equal(double.MaxValue, Run("statistical", "mean", Number(double.MaxValue), Number(double.MaxValue)).AsDouble());
        Assert.Equal(double.Epsilon, Run("statistical", "median", Number(double.Epsilon)).AsDouble());
        Assert.Equal(double.MaxValue, Run("statistical", "median", Number(double.MaxValue), Number(double.MaxValue)).AsDouble());
        Assert.Equal(0d, Run("statistical", "median", Number(double.MaxValue), Number(-double.MaxValue)).AsDouble());
        Assert.Equal(0d, Run("statistical", "median", Number(-double.Epsilon), Number(double.Epsilon * 2)).AsDouble());
    }

    [Fact]
    public void IntegerAndDecimalArithmeticRemainExact()
    {
        var big = new ConstantExpression(FormulaValue.From(9007199254740993L));
        Assert.Equal(9007199254740994L, Run("arithmetic", "add", big, Integer(1)).AsInt64());
        Assert.False(Run("comparison", "equal", big, new ConstantExpression(FormulaValue.From(9007199254740992L))).AsBoolean());
        Assert.Equal(2L, Run("arithmetic", "divide", Integer(5), Integer(2)).AsInt64());
        var a = new ConstantExpression(FormulaValue.From(0.1m));
        var b = new ConstantExpression(FormulaValue.From(0.2m));
        Assert.Equal(0.3m, Run("arithmetic", "add", a, b).AsDecimal());
        Assert.Equal(FormulaType.Decimal, Run("arithmetic", "add", a, Number(0.2)).Type);
        foreach (var type in new[] { FormulaType.Int32, FormulaType.Int64, FormulaType.Single, FormulaType.Double, FormulaType.Decimal })
        {
            Expression N(int n) => new ConstantExpression(FormulaValue.From(n).ConvertTo(type));
            Assert.Equal(7d, Run("arithmetic", "add", N(5), N(2)).AsDouble());
            Assert.Equal(3d, Run("arithmetic", "subtract", N(5), N(2)).AsDouble());
            Assert.Equal(10d, Run("arithmetic", "multiply", N(5), N(2)).AsDouble());
            Assert.Equal(1d, Run("arithmetic", "remainder", N(5), N(2)).AsDouble());
            Assert.Equal(-5d, Run("arithmetic", "negate", N(5)).AsDouble());
            Assert.Equal(5d, Run("arithmetic", "abs", N(-5)).AsDouble());
            Assert.Equal(type, Run("arithmetic", "add", N(5), N(2)).Type);
            Assert.Equal(5d, Run("arithmetic", "floor", N(5)).AsDouble());
        }
        foreach (string op in new[] { "floor", "ceiling", "truncate", "round" })
        {
            Assert.Equal(2m, Run("arithmetic", op, new ConstantExpression(FormulaValue.From(2m))).AsDecimal());
            Assert.Equal(2d, Run("arithmetic", op, new ConstantExpression(FormulaValue.From(2f))).AsDouble());
        }
    }

    [Theory]
    [InlineData("equal", 2d, 2d, true)]
    [InlineData("not_equal", 2d, 3d, true)]
    [InlineData("less", 2d, 3d, true)]
    [InlineData("less_or_equal", 2d, 2d, true)]
    [InlineData("greater", 3d, 2d, true)]
    [InlineData("greater_or_equal", 3d, 3d, true)]
    [InlineData("greater", 2d, 3d, false)]
    public void Comparisons(string op, double l, double r, bool expected)
        => Assert.Equal(expected, Run("comparison", op, Number(l), Number(r)).AsBoolean());

    [Fact]
    public void LogicalOperationsAndConditionalsAreLazy()
    {
        var missing = new ParameterExpression("unused", FormulaType.Boolean);
        Assert.False(Run("logical", "and", Boolean(false), missing).AsBoolean());
        Assert.True(Run("logical", "or", Boolean(true), missing).AsBoolean());
        Assert.True(Run("logical", "and", Boolean(true), Boolean(true)).AsBoolean());
        Assert.False(Run("logical", "or", Boolean(false), Boolean(false)).AsBoolean());
        Assert.True(Run("logical", "xor", Boolean(true), Boolean(false)).AsBoolean());
        Assert.True(Run("logical", "not", Boolean(false)).AsBoolean());
        Assert.True(Run("comparison", "equal", Boolean(true), Boolean(true)).AsBoolean());
        var invalid = new OperationExpression("arithmetic", "divide", Integer(1), Integer(0));
        Assert.Equal(3L, Run("logical", "if", Boolean(true), Integer(3), invalid).AsInt64());
        Assert.Equal(4L, Run("logical", "if", Boolean(false), invalid, Integer(4)).AsInt64());
    }

    [Fact]
    public void ReturnSettingsAndParameterConversion()
    {
        var call = new OperationExpression("arithmetic", "add", ReturnSettings.Fixed(FormulaType.Decimal), Integer(2), Number(3));
        Assert.Equal(FormulaType.Decimal, new Formula(call).Compile().CreateContext().Evaluate().Type);
        call = new OperationExpression("statistical", "mean", ReturnSettings.HighestPrecisionOperand, Integer(2), Integer(3));
        Assert.Equal(FormulaValue.From(2), new Formula(call).Compile().CreateContext().Evaluate());
        var p = new Formula(new ParameterExpression("p", FormulaType.Single, true, true)).Compile().CreateContext();
        p.SetParameter("p", FormulaValue.From(4.25));
        Assert.Equal(FormulaValue.From(4.25f), p.Evaluate());
        var strict = new Formula(new ParameterExpression("p", FormulaType.Single, false, false)).Compile().CreateContext();
        Assert.Throws<InvalidOperationException>(() => strict.SetParameter("p", FormulaValue.From(2)));
        Assert.Throws<InvalidOperationException>(() => strict.SetParameter("p", FormulaValue.From(2d)));
    }

    [Fact]
    public void CustomOperationsAreExplicitAndCanHaveDefaultReturnSettings()
    {
        var registry = OperationRegistry.CreateDefault();
        var definition = new OperationDefinition("custom", "square", 1, 1, static a => FormulaValue.From(a[0].AsDouble() * a[0].AsDouble()), ReturnSettings.Fixed(FormulaType.Decimal));
        registry.Register(definition);
        var plan = new Formula(new OperationExpression("custom", "square", Integer(4))).Compile(registry);
        Assert.Equal(FormulaValue.From(16m), plan.CreateContext().Evaluate());
        Assert.Throws<ArgumentException>(() => registry.Register(definition));
        Assert.Throws<FormulaException>(() => registry.Resolve("unknown", "x"));
    }

    [Fact]
    public void CompiledFormulaCanBeSharedAcrossContexts()
    {
        var plan = new Formula(new OperationExpression("arithmetic", "multiply", new ParameterExpression("x", FormulaType.Int32), Integer(2))).Compile();
        Parallel.For(0, 100, i =>
        {
            var context = plan.CreateContext(); context.SetParameter("x", FormulaValue.From(i));
            Assert.Equal(i * 2L, context.Evaluate().AsInt64());
        });
    }

    [Fact]
    public void WarmEvaluationDoesNotAllocate()
    {
        var context = new Formula(new OperationExpression("arithmetic", "add", new ParameterExpression("x", FormulaType.Double), Number(2))).Compile().CreateContext();
        context.SetParameter(0, FormulaValue.From(4d));
        for (int i = 0; i < 1000; i++) context.Evaluate();
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) { context.SetParameter(0, FormulaValue.From((double)i)); context.Evaluate(); }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(0L, bytes);
    }

    [Fact]
    public void BadFormulasAndEvaluationErrorsAreReported()
    {
        Assert.Throws<FormulaException>(() => Run("arithmetic", "add", Integer(1)));
        Assert.Throws<FormulaException>(() => Run("unknown", "x"));
        Assert.Throws<FormulaException>(() => Run("arithmetic", "divide", Integer(1), Integer(0)));
        Assert.Throws<FormulaException>(() => Run("arithmetic", "divide", Number(1), Number(0)));
        Assert.Throws<FormulaException>(() => Run("arithmetic", "add", Integer(int.MaxValue), Integer(1)));
        Assert.Throws<FormulaException>(() => Run("arithmetic", "sqrt", Integer(-1)));
        Assert.Throws<FormulaException>(() => Run("arithmetic", "add", Boolean(true), Integer(1)));
        Assert.Throws<FormulaException>(() => Run("arithmetic", "clamp", Integer(2), Integer(3), Integer(1)));
        Assert.Throws<FormulaException>(() => Run("arithmetic", "round", Number(2), Integer(-1)));
        Assert.Throws<FormulaException>(() => Run("logical", "and", Integer(1)));
        Assert.Throws<FormulaException>(() => Run("comparison", "equal", Boolean(true), Integer(1)));
        Assert.Throws<FormulaException>(() => Run("statistical", "variance_sample", Integer(1)));
        var bad = new Formula(new OperationExpression("arithmetic", "add", new ParameterExpression("x", FormulaType.Int32), new ParameterExpression("x", FormulaType.Double)));
        Assert.Throws<FormulaException>(() => bad.Compile());
        var a = new Formula(Integer(1)).Compile(); var b = new Formula(Integer(1)).Compile();
        Assert.Throws<ArgumentException>(() => a.Evaluate(b.CreateContext()));
        Assert.Throws<ArgumentNullException>(() => a.Evaluate(null!));
        Assert.Throws<ArgumentException>(() => a.GetParameterIndex("missing"));
        Assert.Throws<ArgumentOutOfRangeException>(() => a.CreateContext().SetParameter(0, FormulaValue.From(1)));
        Assert.Throws<FormulaException>(() => new Formula(new OperationExpression("arithmetic", "negate", Integer(1))).Compile(limits: new FormulaLimits(maxDepth: 1)));
        Assert.Throws<FormulaException>(() => new Formula(new OperationExpression("arithmetic", "negate", Integer(1))).Compile(limits: new FormulaLimits(maxNodes: 1)));
        Assert.Throws<FormulaException>(() => new Formula(new OperationExpression("arithmetic", "add", Integer(1), Integer(2))).Compile(limits: new FormulaLimits(maxOperands: 1)));
    }

    [Fact]
    public void ExpressionOperandsAreDefensivelyCopied()
    {
        var operands = new Expression[] { Integer(1), Integer(2) };
        var call = new OperationExpression("arithmetic", "add", operands);
        operands[0] = Integer(99);
        Assert.Equal(3L, new Formula(call).Compile().CreateContext().Evaluate().AsInt64());
    }
}
