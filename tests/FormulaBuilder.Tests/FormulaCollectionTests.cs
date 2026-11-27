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
using FormulaBuilder.Serialization;
using Xunit;

namespace FormulaBuilder.Tests;

public sealed class FormulaCollectionTests
{
    private static ParameterExpression P(string name) => new(name, FormulaType.Double);
    private static ConstantExpression C(double value) => new(FormulaValue.From(value));
    private static OperationExpression A(string name, params Expression[] args) => new("arithmetic", name, args);
    private static OperationExpression Call(string ns, string name, params Expression[] args) => new(ns, name, args);
    private static FormulaOperationDefinition Def(string name, Expression body, params ParameterExpression[] parameters)
        => new("math", name, new Formula(body), parameters);
    private static FormulaOperationDefinition Identity() => Def("identity", P("x"), P("x"));

    private static FormulaOperationDefinition[] Quadratic()
    {
        var a = P("a"); var b = P("b"); var c = P("c");
        var discriminant = Def("discriminant", A("subtract", A("multiply", b, b), A("multiply", C(4), a, c)), a, b, c);
        var quadratic = new FormulaOperationDefinition("roots", "positive", new Formula(
            A("divide", A("add", A("negate", b), A("sqrt", Call("math", "discriminant", a, b, c))), A("multiply", C(2), a))),
            new[] { a, b, c });
        return new[] { quadratic, discriminant }; // Forward dependency and mixed namespaces.
    }

    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("yaml")]
    public void QuadraticCollectionRoundTripsAndRuns(string format)
    {
        var serializer = FormulaSerializerRegistry.CreateDefault().ResolveCollection(format);
        string document = serializer.SerializeFormulas(Quadratic());
        var loaded = serializer.DeserializeFormulas(document);
        Assert.Equal(document, serializer.SerializeFormulas(loaded));
        var registry = OperationRegistry.CreateDefault();
        registry.RegisterFormulas(loaded);
        var context = registry.Compile("roots", "positive").CreateContext();
        context.SetParameter("a", FormulaValue.From(1d));
        context.SetParameter("b", FormulaValue.From(-3d));
        context.SetParameter("c", FormulaValue.From(2d));
        Assert.Equal(2d, context.Evaluate().AsDouble());
        var invocation = new Formula(Call("math", "discriminant", C(1), C(-3), C(2)));
        var single = serializer.Serialize(invocation);
        Assert.DoesNotContain("body", single);
        Assert.Equal(1d, serializer.Deserialize(single).Compile(registry).CreateContext().Evaluate().AsDouble());
        Assert.Empty(serializer.DeserializeFormulas(serializer.SerializeFormulas(Array.Empty<FormulaOperationDefinition>())));
    }

    [Fact]
    public void ArgumentsAreEvaluatedOnceAndAreLocalToEachInvocation()
    {
        var registry = OperationRegistry.CreateDefault();
        int calls = 0;
        registry.Register(new OperationDefinition("test", "next", 0, 0, _ => FormulaValue.From((double)++calls)));
        registry.RegisterFormula(Def("twice", A("add", P("x"), P("x")), P("x")));
        var formula = new Formula(A("add", Call("math", "twice", Call("test", "next")), Call("math", "twice", Call("test", "next")), P("x")));
        var compiled = formula.Compile(registry);
        Assert.Equal(1, compiled.ParameterCount);
        var context = compiled.CreateContext();
        context.SetParameter("x", FormulaValue.From(10d));
        Assert.Equal(16d, context.Evaluate().AsDouble());
        Assert.Equal(2, calls);
        registry.RegisterFormula(Identity());
        var nested = new Formula(Call("math", "identity", Call("math", "identity", C(8)))).Compile(registry);
        Assert.Equal(8d, nested.CreateContext().Evaluate().AsDouble());
    }

    [Fact]
    public void ContextsAreIndependentAndWarmEvaluationDoesNotAllocate()
    {
        var registry = OperationRegistry.CreateDefault();
        registry.RegisterFormula(Identity());
        var compiled = registry.Compile("math", "identity");
        Parallel.For(0, 32, i => {
            var context = compiled.CreateContext();
            context.SetParameter("x", FormulaValue.From((double)i));
            Assert.Equal((double)i, context.Evaluate().AsDouble());
        });
        var warm = compiled.CreateContext();
        warm.SetParameter("x", FormulaValue.From(2d));
        for (int i = 0; i < 10000; i++) warm.Evaluate();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) warm.Evaluate();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void ScopedParametersAndOperandCountsAreValidated()
    {
        var registry = OperationRegistry.CreateDefault();
        registry.RegisterFormula(Identity());
        Assert.Throws<FormulaException>(() => new Formula(Call("math", "identity")).Compile(registry));
        Assert.Throws<FormulaException>(() => registry.Compile("math", "identity", new FormulaLimits(maxOperands: 1, maxNodes: 1)));
        registry.RegisterFormula(Def("missing", P("oops")));
        Assert.Contains("Undeclared", Assert.Throws<FormulaException>(() => registry.Compile("math", "missing")).Message);
        registry.RegisterFormula(Def("conflict", new ParameterExpression("x", FormulaType.Int32), P("x")));
        Assert.Contains("conflicting", Assert.Throws<FormulaException>(() => registry.Compile("math", "conflict")).Message);
        registry.RegisterFormula(Def("unknown", Call("math", "absent")));
        Assert.Contains("math.absent", Assert.Throws<FormulaException>(() => registry.Compile("math", "unknown")).Message);
        Assert.Throws<FormulaException>(() => registry.ResolveFormula("missing", "missing"));
    }

    [Fact]
    public void CircularDependenciesIncludeTheCallPath()
    {
        var registry = OperationRegistry.CreateDefault();
        registry.RegisterFormula(Def("self", Call("math", "self")));
        Assert.Contains("math.self -> math.self", Assert.Throws<FormulaException>(() => registry.Compile("math", "self")).Message);
        registry.RegisterFormula(Def("a", Call("math", "b")));
        registry.RegisterFormula(Def("b", Call("math", "a")));
        Assert.Contains("math.a -> math.b -> math.a", Assert.Throws<FormulaException>(() => registry.Compile("math", "a")).Message);
    }

    [Fact]
    public void LimitsIncludeExpandedBodies()
    {
        var registry = OperationRegistry.CreateDefault();
        registry.RegisterFormula(Identity());
        registry.RegisterFormula(Def("outer", Call("math", "identity", P("x")), P("x")));
        Assert.Throws<FormulaException>(() => registry.Compile("math", "outer", new FormulaLimits(maxDepth: 2)));
        Assert.Throws<FormulaException>(() => registry.Compile("math", "outer", new FormulaLimits(maxNodes: 4)));
        registry.RegisterFormula(Def("many", C(1), P("a"), P("b")));
        Assert.Throws<FormulaException>(() => registry.Compile("math", "many", new FormulaLimits(maxOperands: 1)));
    }

    [Fact]
    public void CallsHonorConversionsReturnSettingsAndShortCircuiting()
    {
        var registry = OperationRegistry.CreateDefault();
        var integer = new ParameterExpression("x", FormulaType.Int32, false, false);
        registry.RegisterFormula(new FormulaOperationDefinition("math", "int", new Formula(integer), new[] { integer }));
        Assert.Throws<FormulaException>(() => new Formula(Call("math", "int", C(1.5))).Compile(registry).CreateContext().Evaluate());
        registry.RegisterFormula(new FormulaOperationDefinition("math", "fixed", new Formula(C(1.5)), Array.Empty<ParameterExpression>(), ReturnSettings.Fixed(FormulaType.Decimal)));
        Assert.Equal(FormulaType.Decimal, registry.Compile("math", "fixed").CreateContext().Evaluate().Type);
        var overridden = new Formula(new OperationExpression("math", "fixed", ReturnSettings.Fixed(FormulaType.Single)));
        Assert.Equal(FormulaType.Single, overridden.Compile(registry).CreateContext().Evaluate().Type);
        registry.RegisterFormula(new FormulaOperationDefinition("math", "promoted", new Formula(C(2)), new[] { integer }, ReturnSettings.HighestPrecisionOperand));
        Assert.Equal(FormulaType.Int32, new Formula(Call("math", "promoted", new ConstantExpression(FormulaValue.From(1)))).Compile(registry).CreateContext().Evaluate().Type);
        registry.RegisterFormula(Def("safe", new OperationExpression("logical", "if", new ConstantExpression(FormulaValue.From(true)), C(7), A("divide", C(1), C(0)))));
        Assert.Equal(7d, registry.Compile("math", "safe").CreateContext().Evaluate().AsDouble());
    }

    [Fact]
    public void RegistrationIsAtomicAndDefinitionsAreImmutable()
    {
        var registry = OperationRegistry.CreateDefault();
        var identity = Identity();
        var parameters = new[] { P("x") };
        var definition = new FormulaOperationDefinition("math", "copy", new Formula(P("x")), parameters);
        parameters[0] = P("changed");
        Assert.Equal("x", definition.Parameters[0].Name);
        registry.RegisterFormula(identity);
        Assert.Same(identity, registry.ResolveFormula("math", "identity"));
        Assert.Throws<ArgumentException>(() => registry.RegisterFormulas(new[] { definition, identity }));
        Assert.Throws<FormulaException>(() => registry.ResolveFormula("math", "copy"));
        Assert.Throws<ArgumentException>(() => registry.RegisterFormula(identity));
        registry.RegisterFormula(new FormulaOperationDefinition("test", "custom", new Formula(C(1)), Array.Empty<ParameterExpression>()));
        Assert.Throws<ArgumentException>(() => registry.Register(new OperationDefinition("test", "custom", 0, 0, _ => FormulaValue.From(1))));
        Assert.Throws<ArgumentException>(() => registry.RegisterFormula(new FormulaOperationDefinition("arithmetic", "add", new Formula(C(1)), Array.Empty<ParameterExpression>())));
        Assert.Throws<ArgumentNullException>(() => registry.RegisterFormula(null!));
        Assert.Throws<ArgumentNullException>(() => registry.RegisterFormulas(null!));
        var fresh = OperationRegistry.CreateDefault();
        Assert.Throws<ArgumentException>(() => fresh.RegisterFormulas(new[] { identity, identity }));
        Assert.Throws<FormulaException>(() => fresh.ResolveFormula("math", "identity"));
        Assert.Throws<ArgumentException>(() => fresh.RegisterFormulas(new FormulaOperationDefinition[] { null! }));
        Assert.Throws<ArgumentException>(() => Def("", C(1)));
        Assert.Throws<ArgumentNullException>(() => new FormulaOperationDefinition("a", "b", null!, Array.Empty<ParameterExpression>()));
        Assert.Throws<ArgumentNullException>(() => new FormulaOperationDefinition("a", "b", new Formula(C(1)), null!));
        Assert.Throws<ArgumentException>(() => Def("dup", C(1), P("x"), P("x")));
        Assert.Throws<ArgumentException>(() => Def("null", C(1), new ParameterExpression[] { null! }));
    }

    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("yaml")]
    public void CollectionSerializationEnforcesLimitsAndPreservesReturnSettings(string format)
    {
        var serializer = FormulaSerializerRegistry.CreateDefault().ResolveCollection(format);
        var formulas = new[] { new FormulaOperationDefinition("math", "fixed", new Formula(C(4)), Array.Empty<ParameterExpression>(), ReturnSettings.Fixed(FormulaType.Decimal)) };
        var loaded = serializer.DeserializeFormulas(serializer.SerializeFormulas(formulas));
        Assert.Equal(FormulaType.Decimal, loaded[0].DefaultReturnSettings!.Value.Type);
        Assert.Throws<ArgumentNullException>(() => serializer.SerializeFormulas(null!));
        Assert.Throws<ArgumentNullException>(() => serializer.DeserializeFormulas(null!));
        Assert.Throws<FormulaException>(() => serializer.SerializeFormulas(Quadratic(), new FormulaLimits(maxOperands: 1)));
        Assert.Throws<FormulaException>(() => serializer.DeserializeFormulas(serializer.SerializeFormulas(Quadratic()), new FormulaLimits(maxOperands: 1)));
        Assert.Throws<FormulaException>(() => serializer.SerializeFormulas(formulas, new FormulaLimits(maxDocumentCharacters: 5)));
        Assert.Throws<FormulaException>(() => serializer.DeserializeFormulas(serializer.SerializeFormulas(formulas), new FormulaLimits(maxDocumentCharacters: 5)));
        Assert.Throws<FormulaException>(() => serializer.SerializeFormulas(formulas, new FormulaLimits(maxNodes: 1)));
        Assert.Throws<FormulaException>(() => serializer.DeserializeFormulas(serializer.SerializeFormulas(formulas), new FormulaLimits(maxNodes: 1)));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"formulas\":{}}")]
    [InlineData("[{}]")]
    [InlineData("[{\"namespace\":\"x\",\"name\":\"y\",\"parameters\":{},\"body\":{}}]")]
    [InlineData("[{\"namespace\":\"x\",\"name\":\"\",\"parameters\":[],\"body\":{\"type\":\"int\",\"value\":1}}]")]
    public void InvalidCollectionDocumentsAreRejected(string document)
        => Assert.Throws<FormulaException>(() => new JsonFormulaSerializer().DeserializeFormulas(document));

    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("yaml")]
    public void ArraysAndListsSerializeWithoutCollectionSemantics(string format)
    {
        var serializer = FormulaSerializerRegistry.CreateDefault().ResolveCollection(format);
        var identity = Identity();
        var formulas = new System.Collections.Generic.List<FormulaOperationDefinition> { identity, identity };
        var loaded = serializer.DeserializeFormulas(serializer.SerializeFormulas(formulas));
        Assert.Equal(2, loaded.Length);
        var registry = OperationRegistry.CreateDefault();
        Assert.Throws<ArgumentException>(() => registry.RegisterFormulas(loaded));
        Assert.Throws<FormulaException>(() => registry.ResolveFormula("math", "identity"));
        Assert.Throws<ArgumentException>(() => serializer.SerializeFormulas(new FormulaOperationDefinition[] { null! }));
    }

    [Fact]
    public void XmlRejectsWrongCollectionChildrenAndDtds()
    {
        var serializer = new XmlFormulaSerializer();
        Assert.Throws<FormulaException>(() => serializer.DeserializeFormulas("<formula/>"));
        Assert.Throws<FormulaException>(() => serializer.DeserializeFormulas("<formulas><operand/></formulas>"));
        Assert.Throws<FormulaException>(() => serializer.DeserializeFormulas("<!DOCTYPE formulas [<!ENTITY x 'x'>]><formulas/>"));
    }
}
