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
using FormulaBuilder.Serialization;
using Xunit;

namespace FormulaBuilder.Tests;

public sealed class SerializationTests
{
    private static IFormulaSerializer Serializer(string format) => FormulaSerializerRegistry.CreateDefault().Resolve(format);

    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("yaml")]
    public void UserExampleLoadsAndAcceptsRuntimeParameters(string format)
    {
        const string json = "{\"namespace\":\"arithmetic\",\"operation\":\"add\",\"operands\":[{\"name\":\"left_op\",\"type\":\"float\",\"accepts_upcasting\":true,\"accepts_downcasting\":true},{\"name\":\"right_op\",\"type\":\"float\",\"accepts_upcasting\":true,\"accepts_downcasting\":true}],\"return_settings\":{\"mode\":\"highest_precision_operand\"}}";
        var serializer = Serializer(format);
        var formula = new JsonFormulaSerializer().Deserialize(json);
        string serialized = serializer.Serialize(formula);
        var context = serializer.Deserialize(serialized).Compile().CreateContext();
        context.SetParameter("left_op", FormulaValue.From(1));
        context.SetParameter("right_op", FormulaValue.From(2.5d));
        Assert.Equal(FormulaValue.From(3.5f), context.Evaluate());
        Assert.Equal(serialized, serializer.Serialize(serializer.Deserialize(serialized)));
    }

    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("yaml")]
    public void EveryScalarRoundTripsExactly(string format)
    {
        var serializer = Serializer(format);
        var values = new[] { FormulaValue.From(true), FormulaValue.From(false), FormulaValue.From(int.MinValue), FormulaValue.From(int.MaxValue),
            FormulaValue.From(long.MinValue), FormulaValue.From(long.MaxValue), FormulaValue.From(float.Epsilon), FormulaValue.From(float.MaxValue),
            FormulaValue.From(double.Epsilon), FormulaValue.From(double.MaxValue), FormulaValue.From(decimal.MinValue), FormulaValue.From(decimal.MaxValue),
            FormulaValue.From(0.1000000000000000000000000001m), FormulaValue.From(-0.0) };
        foreach (var value in values)
        {
            string document = serializer.Serialize(new Formula(new ConstantExpression(value)));
            var result = serializer.Deserialize(document).Compile().CreateContext().Evaluate();
            Assert.True(value.Equals(result), $"{format}: {document}. Expected {value} ({value.Type}); actual {result} ({result.Type}).");
            Assert.Equal(value.Type, result.Type);
        }
    }

    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("yaml")]
    public void NestedFormulasCustomOperationsAndFixedReturnSettingsRoundTrip(string format)
    {
        var registry = OperationRegistry.CreateDefault();
        registry.Register(new OperationDefinition("my_namespace", "cube", 1, 1, static a => FormulaValue.From(Math.Pow(a[0].AsDouble(), 3))));
        var formula = new Formula(new OperationExpression("my_namespace", "cube", ReturnSettings.Fixed(FormulaType.Decimal),
            new OperationExpression("arithmetic", "add", EvaluationTests.Integer(1), EvaluationTests.Number(2))));
        var serializer = Serializer(format);
        var loaded = serializer.Deserialize(serializer.Serialize(formula));
        Assert.Equal(FormulaValue.From(27m), loaded.Compile(registry).CreateContext().Evaluate());
        Assert.Throws<FormulaException>(() => loaded.Compile());
        var constantOperation = new Formula(new OperationExpression("constant", "pi", ReturnSettings.HighestPrecisionOperand));
        Assert.Equal(Math.PI, serializer.Deserialize(serializer.Serialize(constantOperation)).Compile().CreateContext().Evaluate().AsDouble());
        var conditional = new Formula(new OperationExpression("logical", "if", ReturnSettings.Fixed(FormulaType.Double),
            EvaluationTests.Boolean(true), EvaluationTests.Integer(2), EvaluationTests.Integer(3)));
        Assert.Equal(FormulaType.Double, serializer.Deserialize(serializer.Serialize(conditional)).Compile().CreateContext().Evaluate().Type);
    }

    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("yaml")]
    public void EscapingAndCultureAreStable(string format)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            culture.NumberFormat.NumberDecimalSeparator = ",";
            CultureInfo.CurrentCulture = culture;
            const string name = "héllo: # \" ' < > & \\ \n 世界 😀";
            var serializer = Serializer(format);
            var formula = new Formula(new ParameterExpression(name, FormulaType.Decimal));
            var plan = serializer.Deserialize(serializer.Serialize(formula)).Compile();
            var context = plan.CreateContext();
            context.SetParameter(name, FormulaValue.From(1.25m));
            Assert.Equal(1.25m, context.Evaluate().AsDecimal());
            var constant = new Formula(new ConstantExpression(FormulaValue.From(1234.567m)));
            var serialized = serializer.Serialize(constant);
            Assert.Contains("1234.567", serialized, StringComparison.Ordinal);
            Assert.Equal(1234.567m, serializer.Deserialize(serialized).Compile().CreateContext().Evaluate().AsDecimal());
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Fact]
    public void HandAuthoredYamlSupportsBlockFlowQuotesAndComments()
    {
        const string yaml = "---\n# formula\nnamespace: arithmetic\noperation: add # comment\noperands:\n  - name: 'a: # it''s'\n    type: double\n  - {type: double, value: 2.5}\nreturn_settings: {mode: fixed, type: double}\n...\n";
        var context = new YamlFormulaSerializer().Deserialize(yaml).Compile().CreateContext();
        context.SetParameter("a: # it's", FormulaValue.From(1.5));
        Assert.Equal(4d, context.Evaluate().AsDouble());
        const string flow = "{namespace: arithmetic, operation: add, operands: [{type: int, value: 1}, {type: int, value: 2},],}";
        Assert.Equal(3L, new YamlFormulaSerializer().Deserialize(flow).Compile().CreateContext().Evaluate().AsInt64());
        var json = new JsonFormulaSerializer();
        const string document = "{\"type\":\"double\",\"value\":1.2}";
        Assert.Equal(1.2, new YamlFormulaSerializer().Deserialize(document).Compile().CreateContext().Evaluate().AsDouble());
        Assert.Equal(1.2, new YamlFormulaSerializer().Deserialize("\uFEFFtype: double\nvalue: 1.2").Compile().CreateContext().Evaluate().AsDouble());
        Assert.NotNull(json);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"type\":\"int\",\"type\":\"double\",\"value\":1}")]
    [InlineData("{\"type\":\"int\",\"value\":1,\"extra\":2}")]
    [InlineData("{\"type\":\"bad\",\"value\":1}")]
    [InlineData("{\"type\":\"int\",\"value\":1.5}")]
    [InlineData("{\"type\":\"int\",\"value\":999999999999999999999}")]
    [InlineData("{\"type\":\"double\",\"value\":\"NaN\"}")]
    [InlineData("{\"name\":\"x\",\"type\":\"double\",\"accepts_upcasting\":\"yes\"}")]
    [InlineData("{\"namespace\":\"a\",\"operation\":\"b\",\"operands\":{}}")]
    [InlineData("{\"namespace\":\"a\",\"operation\":\"b\",\"operands\":[],\"return_settings\":{\"mode\":\"bad\"}}")]
    [InlineData("{\"namespace\":\"a\",\"operation\":\"b\",\"operands\":[],\"return_settings\":{\"mode\":\"highest_precision_operand\",\"type\":\"int\"}}")]
    [InlineData("{\"namespace\":\"a\",\"operation\":\"b\",\"operands\":[],\"return_settings\":{\"mode\":\"fixed\"}}")]
    [InlineData("{\"type\":\"int\",\"value\":1} {}")]
    [InlineData("{\"type\":[],\"value\":1}")]
    public void MalformedJsonIsRejected(string document)
        => Assert.Throws<FormulaException>(() => new JsonFormulaSerializer().Deserialize(document));

    [Theory]
    [InlineData("")]
    [InlineData("<other />")]
    [InlineData("<formula extra='x'><type>int</type><value>1</value></formula>")]
    [InlineData("<formula xmlns='urn:bad'><type>int</type><value>1</value></formula>")]
    [InlineData("<formula><type>int</type><type>int</type><value>1</value></formula>")]
    [InlineData("<formula><type>int</type><value>1</formula>")]
    [InlineData("<!DOCTYPE formula [<!ENTITY x SYSTEM 'file:///invalid'>]><formula><type>int</type><value>&x;</value></formula>")]
    [InlineData("<formula><namespace>a</namespace><operation>b</operation><operands><other /></operands></formula>")]
    [InlineData("<formula><type><other /></type></formula>")]
    [InlineData("<formula><type>int</type><value>1</value></formula><formula />")]
    public void MalformedAndUnsafeXmlIsRejected(string document)
        => Assert.Throws<FormulaException>(() => new XmlFormulaSerializer().Deserialize(document));

    [Theory]
    [InlineData("")]
    [InlineData("type: int\nvalue: &anchor 1")]
    [InlineData("type: int\nvalue: *anchor")]
    [InlineData("type: int\nvalue: !!int 1")]
    [InlineData("type: int\nvalue: |\n  1")]
    [InlineData("type: int\nvalue: null")]
    [InlineData("type: int\nvalue: 'unterminated")]
    [InlineData("type: int\nvalue: 'bad'quote'")]
    [InlineData("type: int\nvalue: \"bad")]
    [InlineData("type: int\nvalue: 1\nvalue: 2")]
    [InlineData("type: int\n\tvalue: 1")]
    [InlineData("type: int\nvalue:")]
    [InlineData("---\ntype: int\n---\nvalue: 1")]
    [InlineData("type: int\n...\nvalue: 1")]
    [InlineData("...\n...")]
    [InlineData("{type: int value: 1}")]
    [InlineData("{type: int, value: 1")]
    [InlineData("{type: int, value: [1, 2}")]
    [InlineData("{type int, value: 1}")]
    [InlineData("{type: int, value: 1} garbage")]
    [InlineData("type int\nvalue: 1")]
    [InlineData("type: int\n value: 1")]
    [InlineData("namespace: arithmetic\noperation: add\noperands:\n  - type: int\n     value: 1")]
    public void UnsupportedAndMalformedYamlIsRejected(string document)
        => Assert.Throws<FormulaException>(() => new YamlFormulaSerializer().Deserialize(document));

    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("yaml")]
    public void LimitsApplyToReadingAndWriting(string format)
    {
        var serializer = Serializer(format);
        var formula = new Formula(new OperationExpression("arithmetic", "add", EvaluationTests.Integer(1), EvaluationTests.Integer(2)));
        string document = serializer.Serialize(formula);
        foreach (var limits in new[] { new FormulaLimits(maxDepth: 1), new FormulaLimits(maxNodes: 1), new FormulaLimits(maxOperands: 1), new FormulaLimits(maxDocumentCharacters: 2) })
        {
            Assert.Throws<FormulaException>(() => serializer.Deserialize(document, limits));
            Assert.Throws<FormulaException>(() => serializer.Serialize(formula, limits));
        }
        Assert.Throws<ArgumentNullException>(() => serializer.Deserialize(null!));
        Assert.Throws<ArgumentNullException>(() => serializer.Serialize(null!));
    }

    [Fact]
    public void SerializationFormatsAreExtensible()
    {
        var registry = FormulaSerializerRegistry.CreateDefault();
        var custom = new PrefixedJsonSerializer();
        registry.Register(custom);
        Assert.Same(custom, registry.Resolve("custom"));
        Assert.Equal("json", registry.Resolve("JSON").Format);
        Assert.Throws<ArgumentException>(() => registry.Register(custom));
        Assert.Throws<ArgumentNullException>(() => registry.Register(null!));
        Assert.Throws<FormulaException>(() => registry.Resolve("unknown"));
        var formula = new Formula(EvaluationTests.Integer(2));
        Assert.Equal(2L, custom.Deserialize(custom.Serialize(formula)).Compile().CreateContext().Evaluate().AsInt64());
    }

    private sealed class PrefixedJsonSerializer : IFormulaSerializer
    {
        public string Format => "custom";
        public string Serialize(Formula formula, FormulaLimits? limits = null) => "formula:" + new JsonFormulaSerializer().Serialize(formula, limits);
        public Formula Deserialize(string document, FormulaLimits? limits = null) => new JsonFormulaSerializer().Deserialize(document.Substring(8), limits);
    }
}
