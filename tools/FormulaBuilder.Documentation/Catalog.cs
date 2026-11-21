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
using FormulaBuilder;

namespace FormulaBuilder.Documentation;

internal static class Catalog
{
    private const string Promotion = "Numeric operands are promoted in this order: Int32, Int64, Single, Double, Decimal. Integer and Decimal arithmetic stay in their own types; overflow is checked.";

    private static ConstantExpression D(double value) => new(FormulaValue.From(value));
    private static ConstantExpression I(int value) => new(FormulaValue.From(value));
    private static ConstantExpression M(decimal value) => new(FormulaValue.From(value));
    private static ConstantExpression B(bool value) => new(FormulaValue.From(value));
    private static ParameterExpression P(string name, FormulaType type = FormulaType.Double) => new(name, type);
    private static OperationExpression Op(string ns, string name, params Expression[] args) => new(ns, name, args);
    private static OperationExpression A(string name, params Expression[] args) => Op("arithmetic", name, args);
    private static OperationExpression S(string name, params Expression[] args) => Op("statistical", name, args);
    private static OperationExpression L(string name, params Expression[] args) => Op("logical", name, args);
    private static OperationExpression C(string name, params Expression[] args) => Op("comparison", name, args);

    internal static List<Example> Operations()
    {
        var examples = new List<Example>();
        AddConstantExamples(examples);
        AddArithmeticExamples(examples);
        AddLogicalExamples(examples);
        AddComparisonExamples(examples);
        AddTrigonometryExamples(examples);
        AddStatisticalExamples(examples);
        return examples;
    }

    private static void Add(List<Example> examples, string ns, string name, string description, string signature,
        string returns, string notes, FormulaValue expected, params Expression[] args)
        => examples.Add(new Example(ns + "-" + name, ns + "." + name, description, signature, returns, notes, Op(ns, name, args), expected));

    private static void AddConstantExamples(List<Example> examples)
    {
        Add(examples, "constant", "pi", "The ratio of a circle's circumference to its diameter.", "pi()", "Double", "No operands. Use this node wherever another expression can be used.", FormulaValue.From(System.Math.PI));
        Add(examples, "constant", "e", "Euler's number, the base of the natural logarithm.", "e()", "Double", "No operands.", FormulaValue.From(System.Math.E));
        Add(examples, "constant", "tau", "One full turn in radians: 2 × π.", "tau()", "Double", "No operands.", FormulaValue.From(System.Math.Tau));
    }

    private static void AddArithmeticExamples(List<Example> examples)
    {
        void Math(string name, string description, string signature, string notes, double expected, params Expression[] args)
            => Add(examples, "arithmetic", name, description, signature, "Double for this example; see the type rules below.", notes, FormulaValue.From(expected), args);
        Math("add", "Add two or more numbers.", "add(a, b, …)", Promotion, 11, D(8), D(2), D(1));
        Math("subtract", "Subtract the second number from the first.", "subtract(left, right)", Promotion, 6, D(8), D(2));
        Math("multiply", "Multiply two or more numbers.", "multiply(a, b, …)", Promotion, 24, D(3), D(4), D(2));
        Math("divide", "Divide the first number by the second.", "divide(numerator, denominator)", "A zero denominator raises FormulaException. Integer operands use truncating integer division; use Double or Decimal operands for a fractional quotient. " + Promotion, 3.5, D(7), D(2));
        Math("remainder", "Return the remainder after division.", "remainder(left, right)", "Uses C# remainder semantics: the result has the sign of the left operand. A zero right operand is an error. " + Promotion, 1, D(9), D(4));
        Math("negate", "Reverse a number's sign.", "negate(value)", "Preserves the operand type. Negating the minimum Int32 or Int64 overflows.", -5, D(5));
        Math("abs", "Return the nonnegative magnitude.", "abs(value)", "Preserves the operand type. The magnitude of the minimum Int32 or Int64 cannot fit in that type.", 5, D(-5));
        Add(examples, "arithmetic", "sign", "Return −1, 0, or 1 according to the sign.", "sign(value)", "Int32", "Accepts one numeric operand.", FormulaValue.From(-1), D(-5));
        Math("power", "Raise a base to an exponent.", "power(base, exponent)", "Returns Double even for integer inputs. A negative base with a fractional exponent is outside the real-valued domain.", 8, D(2), D(3));
        Math("sqrt", "Return the square root.", "sqrt(value)", "Requires value ≥ 0. Returns Double.", 3, D(9));
        Math("cbrt", "Return the real cube root.", "cbrt(value)", "Negative values are accepted. Returns Double.", 3, D(27));
        Math("exp", "Compute e raised to a power.", "exp(value)", "Returns Double. Overflow to infinity is an error.", System.Math.E, D(1));
        Math("log", "Return a natural logarithm or a logarithm with an explicit base.", "log(value [, base])", "value must be positive; an explicit base must be positive and different from 1. Returns Double. The next example shows the optional base.", 1, Op("constant", "e"));
        examples.Add(new Example("arithmetic-log-base", "arithmetic.log · explicit base", "The two-operand form of log.", "log(8, 2)", "Double", "The second operand is the logarithm base.", A("log", D(8), D(2)), FormulaValue.From(3d)));
        Math("log2", "Return the base-2 logarithm.", "log2(value)", "Requires value > 0. Returns Double.", 3, D(8));
        Math("log10", "Return the base-10 logarithm.", "log10(value)", "Requires value > 0. Returns Double.", 3, D(1000));
        Math("floor", "Round toward negative infinity.", "floor(value)", "Preserves the operand type. floor(−2.8) is −3.", 2, D(2.8));
        Math("ceiling", "Round toward positive infinity.", "ceiling(value)", "Preserves the operand type. ceiling(−2.8) is −2.", 3, D(2.2));
        Math("truncate", "Discard the fractional part toward zero.", "truncate(value)", "Preserves the operand type; differs from floor for negative values.", -2, D(-2.8));
        Math("round", "Round to the nearest value using midpoint-to-even.", "round(value [, digits])", "The default is zero fractional digits: 2.5 rounds to 2, and 3.5 rounds to 4. The optional digits operand must be Int32 or Int64, in 0–15 for Single/Double and 0–28 for Decimal. Preserves the first operand's type.", 2, D(2.5));
        examples.Add(new Example("arithmetic-round-digits", "arithmetic.round · fractional digits", "The two-operand form of round.", "round(1.2345, 2)", "Double", "digits is an integer operand, not a floating-point value.", A("round", D(1.2345), I(2)), FormulaValue.From(1.23d)));
        Math("min", "Return the smallest of one or more numbers.", "min(a, …)", Promotion, 2, D(7), D(2), D(9));
        Math("max", "Return the largest of one or more numbers.", "max(a, …)", Promotion, 9, D(7), D(2), D(9));
        Math("clamp", "Constrain a number to an inclusive range.", "clamp(value, minimum, maximum)", "minimum must not exceed maximum. " + Promotion, 10, D(15), D(0), D(10));
    }

    private static void AddLogicalExamples(List<Example> examples)
    {
        Add(examples, "logical", "and", "True only if all Boolean operands are true.", "and(a, …)", "Boolean", "Requires at least one operand. Evaluates left to right and stops at the first false operand; later operands are not evaluated.", FormulaValue.From(false), B(true), B(false));
        Add(examples, "logical", "or", "True if any Boolean operand is true.", "or(a, …)", "Boolean", "Requires at least one operand. Evaluates left to right and stops at the first true operand.", FormulaValue.From(true), B(false), B(true));
        Add(examples, "logical", "not", "Invert a Boolean.", "not(value)", "Boolean", "Numeric values are not implicitly converted to Boolean.", FormulaValue.From(true), B(false));
        Add(examples, "logical", "xor", "True when exactly one of two Boolean values is true.", "xor(left, right)", "Boolean", "Both operands are always evaluated.", FormulaValue.From(true), B(true), B(false));
        Add(examples, "logical", "if", "Select one of two expressions using a Boolean condition.", "if(condition, whenTrue, whenFalse)", "The selected branch's type", "Only the selected branch is evaluated. Branches may have different scalar types. Highest-precision return mode also uses only the selected branch's type.", FormulaValue.From(7), B(true), I(7), I(9));
    }

    private static void AddComparisonExamples(List<Example> examples)
    {
        void Compare(string name, string description, double left, double right)
            => Add(examples, "comparison", name, description, name + "(left, right)", "Boolean", "Numeric operands are promoted before comparison. Equality uses exact comparison rather than an epsilon; equal/not_equal also support Boolean pairs. Boolean/numeric mixing is an error.", FormulaValue.From(true), D(left), D(right));
        Compare("equal", "Test whether two values are equal.", 2, 2);
        Compare("not_equal", "Test whether two values differ.", 2, 3);
        Compare("less", "Test left < right.", 2, 3);
        Compare("less_or_equal", "Test left ≤ right.", 3, 3);
        Compare("greater", "Test left > right.", 3, 2);
        Compare("greater_or_equal", "Test left ≥ right.", 3, 3);
    }

    private static void AddTrigonometryExamples(List<Example> examples)
    {
        const string radians = "Angles are in radians. Nonfinite results and invalid domains raise FormulaException.";
        void Trig(string name, string description, string signature, string notes, double expected, params Expression[] args)
            => Add(examples, "trigonometry", name, description, signature, "Double", notes, FormulaValue.From(expected), args);
        Trig("sin", "Return the sine of an angle.", "sin(radians)", radians, 0.479425538604203, D(0.5));
        Trig("cos", "Return the cosine of an angle.", "cos(radians)", radians, 0.8775825618903728, D(0.5));
        Trig("tan", "Return the tangent of an angle.", "tan(radians)", radians + " Values close to odd multiples of π/2 can be very large due to floating-point approximation.", 0.5463024898437905, D(0.5));
        Trig("asin", "Return the inverse sine.", "asin(value)", "Requires −1 ≤ value ≤ 1. Result is in radians.", System.Math.PI / 6, D(0.5));
        Trig("acos", "Return the inverse cosine.", "acos(value)", "Requires −1 ≤ value ≤ 1. Result is in radians.", System.Math.PI / 3, D(0.5));
        Trig("atan", "Return the inverse tangent.", "atan(value)", "Result is in radians.", System.Math.PI / 4, D(1));
        Trig("atan2", "Return the quadrant-aware angle from a vector.", "atan2(y, x)", "Operand order is y, then x. Result is in radians.", System.Math.PI / 4, D(1), D(1));
        Trig("sinh", "Return the hyperbolic sine.", "sinh(value)", "Returns Double; nonfinite results are errors.", 1.1752011936438014, D(1));
        Trig("cosh", "Return the hyperbolic cosine.", "cosh(value)", "Returns Double; nonfinite results are errors.", 1.5430806348152437, D(1));
        Trig("tanh", "Return the hyperbolic tangent.", "tanh(value)", "Accepts a finite numeric operand.", 0.7615941559557649, D(1));
        Trig("asinh", "Return the inverse hyperbolic sine.", "asinh(value)", "Accepts negative, zero, and positive finite values.", 0.881373587019543, D(1));
        Trig("acosh", "Return the inverse hyperbolic cosine.", "acosh(value)", "Requires value ≥ 1.", 1.3169578969248166, D(2));
        Trig("atanh", "Return the inverse hyperbolic tangent.", "atanh(value)", "Requires −1 < value < 1.", 0.5493061443340548, D(0.5));
        Trig("to_radians", "Convert an angle from degrees to radians.", "to_radians(degrees)", "Computes degrees × π / 180.", System.Math.PI, D(180));
        Trig("to_degrees", "Convert an angle from radians to degrees.", "to_degrees(radians)", "Computes radians × 180 / π.", 180, Op("constant", "pi"));
    }

    private static void AddStatisticalExamples(List<Example> examples)
    {
        void Stats(string name, string description, string returns, string notes, FormulaValue expected)
            => Add(examples, "statistical", name, description, name + "(a, …)", returns, notes, expected, D(2), D(4), D(6), D(8));
        const string scalars = "Each observation is a separate scalar operand; collection-valued parameters are not supported. ";
        Stats("count", "Count numeric observations.", "Int32", scalars + "Requires at least one numeric operand, even though only the count is returned.", FormulaValue.From(4));
        Stats("sum", "Add numeric observations.", "Promoted numeric type", scalars + Promotion, FormulaValue.From(20d));
        Stats("mean", "Compute the arithmetic mean.", "Double", scalars + "Uses an incremental mean. Requires at least one observation.", FormulaValue.From(5d));
        Stats("median", "Compute the middle value, averaging the two central values for even counts.", "Double", scalars + "Requires at least one observation. Uses O(n²) rank selection without allocating or sorting caller storage.", FormulaValue.From(5d));
        Stats("min", "Return the smallest observation.", "Promoted numeric type", scalars + "Same numeric behavior as arithmetic.min.", FormulaValue.From(2d));
        Stats("max", "Return the largest observation.", "Promoted numeric type", scalars + "Same numeric behavior as arithmetic.max.", FormulaValue.From(8d));
        Stats("variance", "Compute population variance.", "Double", scalars + "Uses Σ(x − mean)² / n with an incremental algorithm. Requires at least one observation; a singleton has variance zero.", FormulaValue.From(5d));
        Stats("variance_sample", "Compute sample variance.", "Double", scalars + "Uses denominator n − 1. Requires at least two observations.", FormulaValue.From(20d / 3));
        Stats("stddev", "Compute population standard deviation.", "Double", scalars + "The square root of population variance. Requires at least one observation.", FormulaValue.From(System.Math.Sqrt(5)));
        Stats("stddev_sample", "Compute sample standard deviation.", "Double", scalars + "The square root of sample variance. Requires at least two observations.", FormulaValue.From(System.Math.Sqrt(20d / 3)));
    }

    internal static List<Example> Recipes()
        => new()
        {
            GuardedDivisionRecipe(), DecimalPricingRecipe(), NormalizedScoreRecipe(),
            ClampedWaveRecipe(), DistanceRecipe(), WeightedMeanRecipe()
        };

    private static Example GuardedDivisionRecipe()
    {
        var denominator = P("denominator");
        return new Example("recipe-guarded-division", "Guarded division", "Return zero when the denominator is zero. The numerator is deliberately left unassigned in this example: the skipped branch never reads it.",
            "denominator != 0 ? numerator / denominator : 0", "Double", "After a zero-denominator evaluation, set numerator and a nonzero denominator on the same context to evaluate a quotient.",
            L("if", C("not_equal", denominator, D(0)), A("divide", P("numerator"), denominator), D(0)), FormulaValue.From(0d)).Bind("denominator", FormulaValue.From(0d));
    }

    private static Example DecimalPricingRecipe()
    {
        var subtotal = P("subtotal", FormulaType.Decimal);
        var discount = L("if", L("and", C("greater_or_equal", subtotal, M(100m)), P("isMember", FormulaType.Boolean)), M(0.15m), M(0.05m));
        return new Example("recipe-decimal-pricing", "Decimal pricing with a conditional discount", "Apply a 15% discount to members with a subtotal of at least 100; otherwise apply 5%. Add tax and round to two decimal places.",
            "round(subtotal × (1 − discount) × (1 + taxRate), 2)", "Decimal", "All monetary operands use Decimal. The round digits operand uses Int32. This is an illustrative pricing rule.",
            A("round", A("multiply", subtotal, A("subtract", M(1m), discount), A("add", M(1m), P("taxRate", FormulaType.Decimal))), I(2)), FormulaValue.From(114.24m))
            .Bind("subtotal", FormulaValue.From(120m)).Bind("isMember", FormulaValue.From(true)).Bind("taxRate", FormulaValue.From(0.12m));
    }

    private static Example NormalizedScoreRecipe()
    {
        var deviation = S("stddev", P("a"), P("b"), P("c"));
        return new Example("recipe-normalized-score", "Normalized score with a zero-spread guard", "Combine mean, population standard deviation, subtraction, division, and a conditional to normalize a value against three observations.",
            "stddev(a, b, c) > 0 ? (value − mean(a, b, c)) / stddev(a, b, c) : 0", "Double", "Repeated parameter declarations use the same type and conversion flags. A zero-spread dataset returns zero.",
            L("if", C("greater", deviation, D(0)), A("divide", A("subtract", P("value"), S("mean", P("a"), P("b"), P("c"))), deviation), D(0)), FormulaValue.From(System.Math.Sqrt(1.5)))
            .Bind("a", FormulaValue.From(10d)).Bind("b", FormulaValue.From(20d)).Bind("c", FormulaValue.From(30d)).Bind("value", FormulaValue.From(30d));
    }

    private static Example ClampedWaveRecipe()
    {
        return new Example("recipe-clamped-wave", "Clamped sine wave in degrees", "Convert a degree input into radians, apply sine, scale and offset the wave, then clamp the result to a range.",
            "clamp(offset + amplitude × sin(to_radians(angle)), −2, 2)", "Double", "At 30°, amplitude 4, and offset 1, the unbounded value is about 3; clamping returns 2.",
            A("clamp", A("add", P("offset"), A("multiply", P("amplitude"), Op("trigonometry", "sin", Op("trigonometry", "to_radians", P("angle"))))), D(-2), D(2)), FormulaValue.From(2d))
            .Bind("angle", FormulaValue.From(30d)).Bind("amplitude", FormulaValue.From(4d)).Bind("offset", FormulaValue.From(1d));
    }

    private static Example DistanceRecipe()
    {
        return new Example("recipe-distance", "Distance between two points", "Build the Euclidean distance from subtraction, exponentiation, addition, and square root.",
            "sqrt((x2 − x1)² + (y2 − y1)²)", "Double", "Points (1, 2) and (4, 6) produce a distance of 5. Very large intermediate squares can overflow Double.",
            A("sqrt", A("add", A("power", A("subtract", P("x2"), P("x1")), D(2)), A("power", A("subtract", P("y2"), P("y1")), D(2)))), FormulaValue.From(5d))
            .Bind("x1", FormulaValue.From(1d)).Bind("y1", FormulaValue.From(2d)).Bind("x2", FormulaValue.From(4d)).Bind("y2", FormulaValue.From(6d));
    }

    private static Example WeightedMeanRecipe()
    {
        var weights = S("sum", P("w1"), P("w2"), P("w3"));
        return new Example("recipe-weighted-mean", "Weighted mean with explicit scalar inputs", "Multiply each observation by its weight, sum the products, and divide by the sum of the weights. Return zero for a zero total weight.",
            "sum(weights) != 0 ? sum(v1 × w1, v2 × w2, v3 × w3) / sum(weights) : 0", "Double", "Here sum(weights) is shorthand for sum(w1, w2, w3); the serialized formula contains individual scalar operands.",
            L("if", C("not_equal", weights, D(0)), A("divide", S("sum", A("multiply", P("v1"), P("w1")), A("multiply", P("v2"), P("w2")), A("multiply", P("v3"), P("w3"))), weights), D(0)), FormulaValue.From(22.5d))
            .Bind("v1", FormulaValue.From(10d)).Bind("v2", FormulaValue.From(20d)).Bind("v3", FormulaValue.From(40d))
            .Bind("w1", FormulaValue.From(1d)).Bind("w2", FormulaValue.From(2d)).Bind("w3", FormulaValue.From(1d));
    }

    internal static Example CustomOperation()
    {
        var example = new Example("custom-square", "A custom square operation", "Explicitly register a namespaced operation, create a parameterized formula, and evaluate it. The same registration is needed when compiling the deserialized examples.",
            "custom.square(x)", "Double", "The default strategy is eager. The delegate receives a borrowed ReadOnlySpan<FormulaValue>; it must not retain that span.",
            Op("custom", "square", P("x")), FormulaValue.From(16d)).Bind("x", FormulaValue.From(4d));
        example.RegistrySetup = "var operations = OperationRegistry.CreateDefault();\noperations.Register(new OperationDefinition(\n    \"custom\", \"square\", 1, 1,\n    static args => FormulaValue.From(args[0].AsDouble() * args[0].AsDouble())));\n\n";
        example.ConfigureRegistry = static registry => registry.Register(new OperationDefinition("custom", "square", 1, 1,
            static args => FormulaValue.From(args[0].AsDouble() * args[0].AsDouble())));
        return example;
    }

    internal static Example GettingStarted() => new Example("getting-started", "Your first formula", "Add two named parameters, using the Single type and accepting numeric conversions in both directions.",
        "left_op + right_op", "Single", "Both assignments are converted to Single before addition. Reuse the context with different values for later evaluations.",
        new OperationExpression("arithmetic", "add", ReturnSettings.HighestPrecisionOperand,
            new ParameterExpression("left_op", FormulaType.Single, true, true), new ParameterExpression("right_op", FormulaType.Single, true, true)), FormulaValue.From(5.5f))
        .Bind("left_op", FormulaValue.From(2)).Bind("right_op", FormulaValue.From(3.5d));
}
