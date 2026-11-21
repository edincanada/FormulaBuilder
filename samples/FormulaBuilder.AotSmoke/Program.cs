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
using FormulaBuilder;
using FormulaBuilder.Serialization;

var operations = OperationRegistry.CreateDefault();
operations.Register(new OperationDefinition("custom", "square", 1, 1,
    static args => FormulaValue.From(args[0].AsDouble() * args[0].AsDouble())));
var formula = new Formula(new OperationExpression("custom", "square",
    new OperationExpression("arithmetic", "add", ReturnSettings.HighestPrecisionOperand,
        new ParameterExpression("left_op", FormulaType.Single, true, true),
        new ParameterExpression("right_op", FormulaType.Single, true, true))));

IFormulaSerializer[] serializers = { new JsonFormulaSerializer(), new XmlFormulaSerializer(), new YamlFormulaSerializer() };
foreach (var serializer in serializers)
{
    string document = serializer.Serialize(formula);
    var loaded = serializer.Deserialize(document).Compile(operations);
    var context = loaded.CreateContext();
    context.SetParameter("left_op", FormulaValue.From(2));
    context.SetParameter("right_op", FormulaValue.From(3d));
    if (context.Evaluate().AsDouble() != 25) throw new Exception(serializer.Format + " round trip failed.");
    FormulaValue[] values = { FormulaValue.From(true), FormulaValue.From(int.MaxValue), FormulaValue.From(long.MaxValue),
        FormulaValue.From(float.Epsilon), FormulaValue.From(double.MaxValue), FormulaValue.From(decimal.MaxValue) };
    foreach (var value in values)
    {
        var scalar = new Formula(new ConstantExpression(value));
        var result = serializer.Deserialize(serializer.Serialize(scalar)).Compile().CreateContext().Evaluate();
        if (result != value) throw new Exception(serializer.Format + " scalar round trip failed.");
    }
    Console.WriteLine(serializer.Format + ": round trip + custom operation = 25");
}
var lazy = new Formula(new OperationExpression("logical", "if", new ConstantExpression(FormulaValue.From(true)),
    new ConstantExpression(FormulaValue.From(7)), new ParameterExpression("unused", FormulaType.Int32)));
if (lazy.Compile().CreateContext().Evaluate().AsInt64() != 7) throw new Exception("Lazy evaluation failed.");
var median = new Formula(new OperationExpression("statistical", "median", new ConstantExpression(FormulaValue.From(double.Epsilon))));
if (median.Compile().CreateContext().Evaluate().AsDouble() != double.Epsilon) throw new Exception("Median failed.");
Console.WriteLine("All smoke checks passed.");
