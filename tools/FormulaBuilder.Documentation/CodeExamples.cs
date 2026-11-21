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
using System.Text;
using FormulaBuilder;

namespace FormulaBuilder.Documentation;

internal static class CodeExamples
{
    internal const string Usings = "using System;\nusing FormulaBuilder;\nusing FormulaBuilder.Serialization;\n\n";

    internal static string Create(Example example)
    {
        var text = new StringBuilder(Usings);
        text.Append(example.RegistrySetup);
        text.AppendLine("var formula = new Formula(");
        Expression(text, example.Formula.Root, 4);
        text.AppendLine(");");
        text.Append("var compiled = formula.Compile(").Append(example.ConfigureRegistry == null ? "" : "operations").AppendLine(");");
        text.AppendLine("var context = compiled.CreateContext();");
        foreach (var parameter in example.Parameters)
            text.Append("context.SetParameter(").Append(Quote(parameter.Name)).Append(", FormulaValue.From(").Append(Literal(parameter.Value)).AppendLine("));");
        text.AppendLine("FormulaValue result = context.Evaluate();");
        text.Append("Console.WriteLine(result.ToString()); // ");
        if (example.Expected.Type is FormulaType.Single or FormulaType.Double) text.Append("approximately ");
        text.Append(example.Expected).Append(" (").Append(TypeName(example.Expected.Type)).AppendLine(")");
        text.AppendLine();
        text.AppendLine("// Save the same object with any built-in serializer.");
        text.AppendLine("string json = new JsonFormulaSerializer().Serialize(formula);");
        text.AppendLine("string xml = new XmlFormulaSerializer().Serialize(formula);");
        text.AppendLine("string yaml = new YamlFormulaSerializer().Serialize(formula);");
        return Normalize(text.ToString());
    }

    private static void Expression(StringBuilder text, Expression expression, int indent)
    {
        text.Append(' ', indent);
        if (expression is ConstantExpression constant)
            text.Append("new ConstantExpression(FormulaValue.From(").Append(Literal(constant.Value)).Append("))");
        else if (expression is ParameterExpression parameter)
            text.Append("new ParameterExpression(").Append(Quote(parameter.Name)).Append(", FormulaType.").Append(TypeName(parameter.Type))
                .Append(", acceptsUpcasting: ").Append(parameter.AcceptsUpcasting ? "true" : "false")
                .Append(", acceptsDowncasting: ").Append(parameter.AcceptsDowncasting ? "true" : "false").Append(')');
        else
        {
            var call = (OperationExpression)expression;
            text.Append("new OperationExpression(").Append(Quote(call.Namespace)).Append(", ").Append(Quote(call.Operation));
            if (call.ReturnSettings.HasValue)
            {
                var settings = call.ReturnSettings.Value;
                text.Append(", ").Append(settings.Mode == ReturnMode.HighestPrecisionOperand ? "ReturnSettings.HighestPrecisionOperand"
                    : "ReturnSettings.Fixed(FormulaType." + TypeName(settings.Type) + ")");
            }
            for (int i = 0; i < call.Operands.Count; i++)
            {
                text.AppendLine(",");
                Expression(text, call.Operands[i], indent + 4);
            }
            text.Append(')');
        }
    }

    internal static string Literal(FormulaValue value) => value.ToString() + (value.Type switch
    {
        FormulaType.Int64 => "L", FormulaType.Single => "f", FormulaType.Double => "d", FormulaType.Decimal => "m", _ => ""
    });
    internal static string TypeName(FormulaType type) => type switch
    {
        FormulaType.Boolean => "Boolean", FormulaType.Int32 => "Int32", FormulaType.Int64 => "Int64",
        FormulaType.Single => "Single", FormulaType.Double => "Double", FormulaType.Decimal => "Decimal",
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };
    internal static string Quote(string value)
    {
        var text = new StringBuilder("\"");
        foreach (char c in value)
        {
            switch (c)
            {
                case '"': text.Append("\\\""); break;
                case '\\': text.Append("\\\\"); break;
                case '\n': text.Append("\\n"); break;
                case '\r': text.Append("\\r"); break;
                case '\t': text.Append("\\t"); break;
                default:
                    if (char.IsControl(c)) text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else text.Append(c);
                    break;
            }
        }
        return text.Append('"').ToString();
    }

    internal static string Body(string code)
    {
        var text = new StringBuilder();
        foreach (string line in code.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (line.StartsWith("using ", StringComparison.Ordinal)) continue;
            text.AppendLine(line);
        }
        return text.ToString();
    }

    internal static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal);
}
