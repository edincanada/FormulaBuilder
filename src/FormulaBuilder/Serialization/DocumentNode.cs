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

namespace FormulaBuilder.Serialization;

// Small format-neutral syntax tree. Allocated only when reading/writing a document.
internal sealed class DocumentNode
{
    internal Dictionary<string, DocumentNode>? Properties;
    internal List<DocumentNode>? Items;
    internal string? Scalar;
    internal bool Raw;
    internal static DocumentNode Map() => new() { Properties = new(StringComparer.Ordinal) };
    internal static DocumentNode Sequence() => new() { Items = new() };
    internal static DocumentNode Text(string value, bool raw = false) => new() { Scalar = value, Raw = raw };
    internal void Add(string key, DocumentNode value)
    {
        if (!Properties!.TryAdd(key, value)) throw new FormulaException($"Duplicate field '{key}'.");
    }
    internal DocumentNode Required(string key) => Properties != null && Properties.TryGetValue(key, out var value)
        ? value : throw new FormulaException($"Missing field '{key}'.");
    internal string TextValue() => Scalar ?? throw new FormulaException("Expected a scalar field.");
}

internal static class FormulaDocument
{
    internal static DocumentNode WriteFormulas(IReadOnlyList<FormulaOperationDefinition> formulas, FormulaLimits limits)
    {
        if (formulas == null) throw new ArgumentNullException(nameof(formulas));
        var root = DocumentNode.Sequence();
        int count = 0;
        foreach (var definition in formulas)
        {
            if (definition == null) throw new ArgumentException("Null formula.", nameof(formulas));
            CountDefinition(definition.Parameters.Count, limits, ref count);
            var node = DocumentNode.Map();
            node.Add("namespace", DocumentNode.Text(definition.Namespace));
            node.Add("name", DocumentNode.Text(definition.Name));
            var parameters = DocumentNode.Sequence();
            foreach (var parameter in definition.Parameters) parameters.Items!.Add(WriteParameter(parameter));
            node.Add("parameters", parameters);
            node.Add("body", WriteExpression(definition.Body.Root, 1, limits, ref count));
            if (definition.DefaultReturnSettings.HasValue)
                node.Add("return_settings", WriteReturnSettings(definition.DefaultReturnSettings.Value));
            root.Items!.Add(node);
        }
        return root;
    }

    internal static FormulaOperationDefinition[] ReadFormulas(DocumentNode root, FormulaLimits limits)
    {
        try
        {
            var items = root.Items ?? throw new FormulaException("Formulas must be a sequence/array.");
            var definitions = new FormulaOperationDefinition[items.Count];
            int count = 0;
            for (int i = 0; i < definitions.Length; i++)
            {
                var node = items[i];
                Fields(node, "namespace", "name", "parameters", "body", "return_settings");
                var declarations = node.Required("parameters").Items ?? throw new FormulaException("Parameters must be a sequence/array.");
                CountDefinition(declarations.Count, limits, ref count);
                var parameters = new ParameterExpression[declarations.Count];
                for (int p = 0; p < parameters.Length; p++) parameters[p] = ReadParameter(declarations[p]);
                ReturnSettings? settings = node.Properties!.TryGetValue("return_settings", out var returns) ? ReadReturnSettings(returns) : null;
                definitions[i] = new FormulaOperationDefinition(node.Required("namespace").TextValue(), node.Required("name").TextValue(),
                    new Formula(ReadExpression(node.Required("body"), 1, limits, ref count)), parameters, settings);
            }
            return definitions;
        }
        catch (FormulaException) { throw; }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
        { throw new FormulaException("Invalid formula collection: " + ex.Message, ex); }
    }

    private static void CountDefinition(int parameters, FormulaLimits limits, ref int count)
    {
        if (parameters > limits.MaxOperands || (long)count + parameters + 1 > limits.MaxNodes)
            throw new FormulaException("Formula collection node or parameter limit exceeded.");
        count += parameters + 1;
    }

    internal static void CheckInput(string document, FormulaLimits limits)
    {
        if (document == null) throw new ArgumentNullException(nameof(document));
        if (document.Length > limits.MaxDocumentCharacters) throw new FormulaException("Document character limit exceeded.");
    }
    internal static string CheckOutput(string document, FormulaLimits limits)
    { CheckInput(document, limits); return document; }

    internal static DocumentNode Write(Formula formula, FormulaLimits limits)
    {
        if (formula == null) throw new ArgumentNullException(nameof(formula));
        int count = 0;
        return WriteExpression(formula.Root, 1, limits, ref count);
    }

    private static DocumentNode WriteExpression(Expression expression, int depth, FormulaLimits limits, ref int count)
    {
        if (depth > limits.MaxDepth || ++count > limits.MaxNodes) throw new FormulaException("Formula depth or node limit exceeded.");
        return expression switch
        {
            ConstantExpression constant => WriteConstant(constant),
            ParameterExpression parameter => WriteParameter(parameter),
            _ => WriteOperation((OperationExpression)expression, depth, limits, ref count)
        };
    }

    private static DocumentNode WriteConstant(ConstantExpression constant)
    {
        var map = DocumentNode.Map();
        map.Add("type", DocumentNode.Text(TypeName(constant.Value.Type)));
        map.Add("value", DocumentNode.Text(constant.Value.ToString(), true));
        return map;
    }

    private static DocumentNode WriteParameter(ParameterExpression parameter)
    {
        var map = DocumentNode.Map();
        map.Add("name", DocumentNode.Text(parameter.Name));
        map.Add("type", DocumentNode.Text(TypeName(parameter.Type)));
        map.Add("accepts_upcasting", DocumentNode.Text(parameter.AcceptsUpcasting ? "true" : "false", true));
        map.Add("accepts_downcasting", DocumentNode.Text(parameter.AcceptsDowncasting ? "true" : "false", true));
        return map;
    }

    private static DocumentNode WriteOperation(OperationExpression call, int depth, FormulaLimits limits, ref int count)
    {
        var map = DocumentNode.Map();
        if (call.Operands.Count > limits.MaxOperands) throw new FormulaException("Operand limit exceeded.");
        map.Add("namespace", DocumentNode.Text(call.Namespace));
        map.Add("operation", DocumentNode.Text(call.Operation));
        var operands = DocumentNode.Sequence();
        for (int i = 0; i < call.Operands.Count; i++)
            operands.Items!.Add(WriteExpression(call.Operands[i], depth + 1, limits, ref count));
        map.Add("operands", operands);
        if (call.ReturnSettings.HasValue) map.Add("return_settings", WriteReturnSettings(call.ReturnSettings.Value));
        return map;
    }

    private static DocumentNode WriteReturnSettings(ReturnSettings settings)
    {
        var returns = DocumentNode.Map();
        returns.Add("mode", DocumentNode.Text(settings.Mode == ReturnMode.Fixed ? "fixed" : "highest_precision_operand"));
        if (settings.Mode == ReturnMode.Fixed) returns.Add("type", DocumentNode.Text(TypeName(settings.Type)));
        return returns;
    }

    internal static Formula Read(DocumentNode root, FormulaLimits limits)
    {
        int count = 0;
        try { return new Formula(ReadExpression(root, 1, limits, ref count)); }
        catch (FormulaException) { throw; }
        catch (Exception ex) when (ex is FormatException or ArgumentException or OverflowException or ArithmeticException)
        { throw new FormulaException("Invalid formula document: " + ex.Message, ex); }
    }

    private static Expression ReadExpression(DocumentNode node, int depth, FormulaLimits limits, ref int count)
    {
        if (depth > limits.MaxDepth || ++count > limits.MaxNodes) throw new FormulaException("Formula depth or node limit exceeded.");
        if (node.Properties == null) throw new FormulaException("An expression must be a mapping/object.");
        if (node.Properties.ContainsKey("namespace")) return ReadOperation(node, depth, limits, ref count);
        if (node.Properties.ContainsKey("name")) return ReadParameter(node);
        Fields(node, "type", "value");
        return new ConstantExpression(FormulaValue.Parse(ParseType(node.Required("type").TextValue()), node.Required("value").TextValue()));
    }

    private static OperationExpression ReadOperation(DocumentNode node, int depth, FormulaLimits limits, ref int count)
    {
        Fields(node, "namespace", "operation", "operands", "return_settings");
        var list = node.Required("operands").Items ?? throw new FormulaException("Operands must be a sequence/array.");
        if (list.Count > limits.MaxOperands) throw new FormulaException("Operand limit exceeded.");
        var operands = new Expression[list.Count];
        for (int i = 0; i < operands.Length; i++) operands[i] = ReadExpression(list[i], depth + 1, limits, ref count);
        ReturnSettings? settings = node.Properties!.TryGetValue("return_settings", out var returns) ? ReadReturnSettings(returns) : null;
        return new OperationExpression(node.Required("namespace").TextValue(), node.Required("operation").TextValue(), settings, operands);
    }

    private static ReturnSettings ReadReturnSettings(DocumentNode returns)
    {
        Fields(returns, "mode", "type");
        string mode = returns.Required("mode").TextValue();
        if (mode == "fixed") return ReturnSettings.Fixed(ParseType(returns.Required("type").TextValue()));
        if (mode != "highest_precision_operand") throw new FormulaException($"Unknown return mode '{mode}'.");
        if (returns.Properties!.ContainsKey("type")) throw new FormulaException("Highest precision mode does not accept a fixed type.");
        return ReturnSettings.HighestPrecisionOperand;
    }

    private static ParameterExpression ReadParameter(DocumentNode node)
    {
        Fields(node, "name", "type", "accepts_upcasting", "accepts_downcasting");
        return new ParameterExpression(node.Required("name").TextValue(), ParseType(node.Required("type").TextValue()),
            Boolean(node, "accepts_upcasting", true), Boolean(node, "accepts_downcasting", false));
    }

    private static bool Boolean(DocumentNode node, string name, bool fallback)
    {
        if (!node.Properties!.TryGetValue(name, out var value)) return fallback;
        return value.TextValue() switch { "true" => true, "false" => false, _ => throw new FormulaException($"Invalid Boolean field '{name}'.") };
    }
    private static void Fields(DocumentNode node, string a, string? b = null, string? c = null, string? d = null, string? e = null)
    {
        if (node.Properties == null) throw new FormulaException("Expected a mapping/object.");
        foreach (var pair in node.Properties)
            if (pair.Key != a && pair.Key != b && pair.Key != c && pair.Key != d && pair.Key != e) throw new FormulaException($"Unknown field '{pair.Key}'.");
    }
    internal static string TypeName(FormulaType type) => type switch
    {
        FormulaType.Boolean => "bool", FormulaType.Int32 => "int", FormulaType.Int64 => "long",
        FormulaType.Single => "float", FormulaType.Double => "double", FormulaType.Decimal => "decimal",
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };
    internal static FormulaType ParseType(string name) => name switch
    {
        "bool" or "boolean" => FormulaType.Boolean, "int" or "int32" => FormulaType.Int32,
        "long" or "int64" => FormulaType.Int64, "float" or "single" => FormulaType.Single,
        "double" => FormulaType.Double, "decimal" => FormulaType.Decimal,
        _ => throw new FormulaException($"Unknown scalar type '{name}'.")
    };
}
