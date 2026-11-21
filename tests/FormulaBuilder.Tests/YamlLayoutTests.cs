using FormulaBuilder.Serialization;
using Xunit;

namespace FormulaBuilder.Tests;

public sealed class YamlLayoutTests
{
    [Fact]
    public void IndentlessOperandSequencesAndMultilineFlowsAreSupported()
    {
        var serializer = new YamlFormulaSerializer();
        const string indentless = "namespace: arithmetic\noperation: add\noperands:\n- type: int\n  value: 1\n- type: int\n  value: 2\nreturn_settings:\n  mode: fixed\n  type: double\n";
        Assert.Equal(3d, serializer.Deserialize(indentless).Compile().CreateContext().Evaluate().AsDouble());
        const string multiline = "namespace: arithmetic\noperation: add\noperands: [\n  {type: int, value: 1}, # comment\n  {type: int, value: 2}\n]\n";
        Assert.Equal(3L, serializer.Deserialize(multiline).Compile().CreateContext().Evaluate().AsInt64());
        var formula = new Formula(new OperationExpression("arithmetic", "add", EvaluationTests.Integer(1), EvaluationTests.Integer(2)));
        string json = new JsonFormulaSerializer().Serialize(formula);
        Assert.Equal(3L, serializer.Deserialize(json).Compile().CreateContext().Evaluate().AsInt64());
        const string nested = "namespace: arithmetic\noperation: add\noperands:\n- namespace: arithmetic\n  operation: add\n  operands:\n  - type: int\n    value: 1\n  - type: int\n    value: 2\n- type: int\n  value: 3\n";
        Assert.Equal(6L, serializer.Deserialize(nested).Compile().CreateContext().Evaluate().AsInt64());
    }
}
