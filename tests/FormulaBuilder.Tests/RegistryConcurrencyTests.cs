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
using System.Threading;
using System.Threading.Tasks;
using FormulaBuilder.Serialization;
using Xunit;

namespace FormulaBuilder.Tests;

public sealed class RegistryConcurrencyTests
{
    private static FormulaOperationDefinition Definition(string name, Expression? body = null)
        => new("test", name, new Formula(body ?? new ConstantExpression(FormulaValue.From(7d))), Array.Empty<ParameterExpression>());

    private static OperationDefinition Operation(string name)
        => new("test", name, 0, 0, _ => FormulaValue.From(7d));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothModesPreserveRegistrationAndValidation(bool threadSafe)
    {
        var registry = OperationRegistry.CreateDefault(threadSafe);
        var definition = Definition("constant");
        registry.RegisterFormula(definition);
        Assert.Same(definition, registry.ResolveFormula("test", "constant"));
        Assert.Equal(7d, registry.Compile("test", "constant").CreateContext().Evaluate().AsDouble());
        var call = new Formula(new OperationExpression("test", "constant", Array.Empty<Expression>()));
        Assert.Equal(7d, call.Compile(registry).CreateContext().Evaluate().AsDouble());
        Assert.Throws<ArgumentException>(() => registry.Register(Operation("constant")));
        Assert.Throws<ArgumentException>(() => registry.RegisterFormula(definition));
        Assert.Throws<ArgumentException>(() => registry.RegisterFormulas(new[] { Definition("pending"), definition }));
        Assert.Throws<FormulaException>(() => registry.ResolveFormula("test", "pending"));
        Assert.Throws<FormulaException>(() => registry.ResolveFormula("test", "missing"));
        Assert.Throws<FormulaException>(() => registry.Resolve("test", "missing"));
        Assert.Throws<ArgumentNullException>(() => registry.Register(null!));
        Assert.Throws<ArgumentNullException>(() => registry.RegisterFormula(null!));
        Assert.Throws<ArgumentNullException>(() => registry.RegisterFormulas(null!));

        var serializers = FormulaSerializerRegistry.CreateDefault(threadSafe);
        Assert.IsType<JsonFormulaSerializer>(serializers.ResolveCollection("JSON"));
        Assert.Throws<ArgumentException>(() => serializers.Register(new JsonFormulaSerializer()));
        Assert.Throws<ArgumentNullException>(() => serializers.Register(null!));
        Assert.Throws<FormulaException>(() => serializers.Resolve("missing"));
    }

    [Fact]
    public void ConcurrentRegistrationAndCompilationPreserveEveryDefinition()
    {
        var registry = new OperationRegistry(threadSafe: true);
        Parallel.For(0, 200, i =>
        {
            string name = "operation" + i;
            registry.Register(Operation(name));
            Assert.Equal(name, registry.Resolve("test", name).Name);
            string dependency = "dependency" + i;
            string root = "root" + i;
            registry.RegisterFormulas(new[]
            {
                Definition(root, new OperationExpression("test", dependency, Array.Empty<Expression>())),
                Definition(dependency)
            });
            Assert.Equal(7d, registry.Compile("test", root).CreateContext().Evaluate().AsDouble());
            var call = new Formula(new OperationExpression("test", root, Array.Empty<Expression>()));
            Assert.Equal(7d, call.Compile(registry).CreateContext().Evaluate().AsDouble());
        });
        for (int i = 0; i < 200; i++)
        {
            Assert.Equal("operation" + i, registry.Resolve("test", "operation" + i).Name);
            Assert.Equal("root" + i, registry.ResolveFormula("test", "root" + i).Name);
        }
    }

    [Fact]
    public void ReadersObserveCompleteBatchesDuringRegistration()
    {
        var registry = new OperationRegistry(true);
        using var start = new Barrier(2);
        Parallel.Invoke(
            () =>
            {
                start.SignalAndWait();
                for (int i = 0; i < 200; i++)
                    registry.RegisterFormulas(new[]
                    {
                        Definition("root" + i, new OperationExpression("test", "dependency" + i, Array.Empty<Expression>())),
                        Definition("dependency" + i)
                    });
            },
            () =>
            {
                start.SignalAndWait();
                for (int pass = 0; pass < 10; pass++)
                    for (int i = 0; i < 200; i++)
                    {
                        try { registry.ResolveFormula("test", "root" + i); }
                        catch (FormulaException) { continue; } // The batch may not have been registered yet.
                        Assert.Equal(7d, registry.Compile("test", "root" + i).CreateContext().Evaluate().AsDouble());
                    }
            });
    }

    [Fact]
    public void CompetingDelegateAndFormulaRegistrationsHaveOneWinner()
    {
        var registry = new OperationRegistry(true);
        int winners = 0;
        Parallel.For(0, 100, i =>
        {
            try
            {
                if (i % 2 == 0) registry.Register(Operation("same"));
                else registry.RegisterFormulas(new[] { Definition("same"), Definition("companion") });
                Interlocked.Increment(ref winners);
            }
            catch (ArgumentException) { }
        });
        Assert.Equal(1, winners);
        bool formulaWon;
        try { registry.ResolveFormula("test", "same"); formulaWon = true; }
        catch (FormulaException) { formulaWon = false; }
        if (formulaWon) Assert.Equal("companion", registry.ResolveFormula("test", "companion").Name);
        else
        {
            Assert.Equal("same", registry.Resolve("test", "same").Name);
            Assert.Throws<FormulaException>(() => registry.ResolveFormula("test", "companion"));
        }
    }

    private sealed class NamedSerializer : IFormulaSerializer
    {
        public string Format { get; }
        public NamedSerializer(string format) { Format = format; }
        public string Serialize(Formula formula, FormulaLimits? limits = null) => throw new NotSupportedException();
        public Formula Deserialize(string document, FormulaLimits? limits = null) => throw new NotSupportedException();
    }

    [Fact]
    public void ConcurrentSerializerRegistrationsAndLookupsPreserveIdentity()
    {
        var registry = new FormulaSerializerRegistry(true);
        Parallel.For(0, 200, i =>
        {
            var serializer = new NamedSerializer("format" + i);
            registry.Register(serializer);
            Assert.Same(serializer, registry.Resolve("FORMAT" + i));
        });
        int winners = 0;
        Parallel.For(0, 100, i =>
        {
            try
            {
                registry.Register(new NamedSerializer(i % 2 == 0 ? "same" : "SAME"));
                Interlocked.Increment(ref winners);
            }
            catch (ArgumentException) { }
        });
        Assert.Equal(1, winners);
    }
}
