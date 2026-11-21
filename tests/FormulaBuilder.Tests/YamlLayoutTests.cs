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
