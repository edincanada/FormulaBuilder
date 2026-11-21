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

namespace FormulaBuilder;

/// <summary>An immutable, reusable evaluation plan. Each concurrent caller needs its own context.</summary>
public sealed class CompiledFormula
{
    private sealed class Node
    {
        internal Expression Expression = null!;
        internal OperationDefinition? Operation;
        internal int[] Children = Array.Empty<int>();
        internal int ParameterIndex;
        internal int ScratchOffset;
    }
    private readonly Node[] _nodes;
    private readonly ParameterExpression[] _parameters;
    private readonly Dictionary<string, int> _parameterIndexes;
    private readonly int _scratchLength;
    public int ParameterCount => _parameters.Length;

    private CompiledFormula(Node[] nodes, ParameterExpression[] parameters, Dictionary<string, int> indexes, int scratchLength)
    { _nodes = nodes; _parameters = parameters; _parameterIndexes = indexes; _scratchLength = scratchLength; }

    internal static CompiledFormula Create(Formula formula, OperationRegistry operations, FormulaLimits limits)
        => new Compilation(operations, limits).Compile(formula);

    private sealed class Compilation
    {
        private readonly OperationRegistry _operations;
        private readonly FormulaLimits _limits;
        private readonly List<Node> _nodes = new();
        private readonly List<ParameterExpression> _parameters = new();
        private readonly Dictionary<string, int> _indexes = new(StringComparer.Ordinal);
        private int _scratchLength;

        internal Compilation(OperationRegistry operations, FormulaLimits limits)
        { _operations = operations; _limits = limits; }

        internal CompiledFormula Compile(Formula formula)
        {
            Visit(formula.Root, 1);
            return new CompiledFormula(_nodes.ToArray(), _parameters.ToArray(), _indexes, _scratchLength);
        }

        private int Visit(Expression expression, int depth)
        {
            if (depth > _limits.MaxDepth || _nodes.Count >= _limits.MaxNodes)
                throw new FormulaException("Formula depth or node limit exceeded.");
            int index = _nodes.Count;
            var node = new Node { Expression = expression };
            _nodes.Add(node);
            if (expression is ParameterExpression parameter)
                node.ParameterIndex = RegisterParameter(parameter);
            else if (expression is OperationExpression call)
                CompileOperation(node, call, depth);
            return index;
        }

        private int RegisterParameter(ParameterExpression parameter)
        {
            if (!_indexes.TryGetValue(parameter.Name, out int slot))
            {
                slot = _parameters.Count;
                _indexes.Add(parameter.Name, slot);
                _parameters.Add(parameter);
            }
            else
            {
                var previous = _parameters[slot];
                if (previous.Type != parameter.Type || previous.AcceptsUpcasting != parameter.AcceptsUpcasting || previous.AcceptsDowncasting != parameter.AcceptsDowncasting)
                    throw new FormulaException($"Parameter '{parameter.Name}' has conflicting declarations.");
            }
            return slot;
        }

        private void CompileOperation(Node node, OperationExpression call, int depth)
        {
            var operation = _operations.Resolve(call.Namespace, call.Operation);
            if (call.Operands.Count < operation.MinOperands || call.Operands.Count > operation.MaxOperands || call.Operands.Count > _limits.MaxOperands)
                throw new FormulaException($"Invalid operand count for '{call.Namespace}.{call.Operation}'.");
            node.Operation = operation;
            node.ScratchOffset = _scratchLength;
            _scratchLength = checked(_scratchLength + call.Operands.Count);
            node.Children = new int[call.Operands.Count];
            for (int i = 0; i < node.Children.Length; i++)
                node.Children[i] = Visit(call.Operands[i], depth + 1);
        }
    }

    public EvaluationContext CreateContext() => new(this, _parameters.Length, _scratchLength);
    public ParameterExpression GetParameter(int index) => _parameters[index];
    public int GetParameterIndex(string name) => _parameterIndexes.TryGetValue(name, out int index)
        ? index : throw new ArgumentException($"Unknown parameter '{name}'.", nameof(name));
    internal FormulaValue ConvertParameter(int index, FormulaValue value)
    {
        if ((uint)index >= (uint)_parameters.Length) throw new ArgumentOutOfRangeException(nameof(index));
        var parameter = _parameters[index];
        return value.ConvertTo(parameter.Type, parameter.AcceptsUpcasting, parameter.AcceptsDowncasting);
    }

    /// <summary>Allocates no managed memory for successful built-in evaluation after context creation.</summary>
    public FormulaValue Evaluate(EvaluationContext context)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));
        if (!ReferenceEquals(context.Owner, this)) throw new ArgumentException("The context belongs to another compiled formula.", nameof(context));
        try { return EvaluateNode(0, context); }
        catch (FormulaException) { throw; }
        catch (Exception ex) when (ex is ArithmeticException or InvalidOperationException or ArgumentException)
        { throw new FormulaException("Formula evaluation failed: " + ex.Message, ex); }
    }

    private FormulaValue EvaluateNode(int index, EvaluationContext context)
    {
        var node = _nodes[index];
        if (node.Expression is ConstantExpression constant) return constant.Value;
        if (node.Expression is ParameterExpression parameter)
            return EvaluateParameter(node, parameter, context);

        var call = (OperationExpression)node.Expression;
        var operation = node.Operation!;
        var settings = call.ReturnSettings ?? operation.DefaultReturnSettings;
        if (operation.Strategy == EvaluationStrategy.Conditional)
            return EvaluateConditional(node, context, settings);
        if (operation.Strategy is EvaluationStrategy.And or EvaluationStrategy.Or)
            return EvaluateLogical(node, context, settings);
        return EvaluateEager(node, context, settings);
    }

    private static FormulaValue EvaluateParameter(Node node, ParameterExpression parameter, EvaluationContext context)
    {
        if (!context.Assigned[node.ParameterIndex]) throw new FormulaException($"Parameter '{parameter.Name}' is missing.");
        return context.Values[node.ParameterIndex];
    }

    private FormulaValue EvaluateConditional(Node node, EvaluationContext context, ReturnSettings? settings)
    {
        bool condition = EvaluateNode(node.Children[0], context).AsBoolean();
        var result = EvaluateNode(node.Children[condition ? 1 : 2], context);
        // Unselected branches are deliberately neither evaluated nor used for promotion.
        return ApplyReturn(result, settings, result.Type);
    }

    private FormulaValue EvaluateLogical(Node node, EvaluationContext context, ReturnSettings? settings)
    {
        bool isAnd = node.Operation!.Strategy == EvaluationStrategy.And;
        for (int i = 0; i < node.Children.Length; i++)
        {
            bool value = EvaluateNode(node.Children[i], context).AsBoolean();
            if (value != isAnd) return ApplyReturn(FormulaValue.From(value), settings, FormulaType.Boolean);
        }
        return ApplyReturn(FormulaValue.From(isAnd), settings, FormulaType.Boolean);
    }

    private FormulaValue EvaluateEager(Node node, EvaluationContext context, ReturnSettings? settings)
    {
        Span<FormulaValue> args = context.Scratch.AsSpan(node.ScratchOffset, node.Children.Length);
        FormulaType highest = FormulaType.Boolean;
        for (int i = 0; i < args.Length; i++)
        {
            args[i] = EvaluateNode(node.Children[i], context);
            if (args[i].Type > highest) highest = args[i].Type;
        }
        var result = node.Operation!.Evaluator(args);
        if (args.Length == 0) highest = result.Type;
        return ApplyReturn(result, settings, highest);
    }

    private static FormulaValue ApplyReturn(FormulaValue value, ReturnSettings? settings, FormulaType highest)
    {
        if (!settings.HasValue) return value;
        return value.ConvertTo(settings.Value.Mode == ReturnMode.Fixed ? settings.Value.Type : highest, true, true);
    }
}

/// <summary>Reusable parameter and scratch storage. A context must not be used concurrently.</summary>
public sealed class EvaluationContext
{
    internal CompiledFormula Owner { get; }
    internal FormulaValue[] Values { get; }
    internal bool[] Assigned { get; }
    internal FormulaValue[] Scratch { get; }
    internal EvaluationContext(CompiledFormula owner, int parameters, int scratch)
    { Owner = owner; Values = new FormulaValue[parameters]; Assigned = new bool[parameters]; Scratch = new FormulaValue[scratch]; }
    public void SetParameter(string name, FormulaValue value) => SetParameter(Owner.GetParameterIndex(name), value);
    public void SetParameter(int index, FormulaValue value)
    { var converted = Owner.ConvertParameter(index, value); Values[index] = converted; Assigned[index] = true; }
    public void ClearParameters() => Array.Clear(Assigned, 0, Assigned.Length);
    public FormulaValue Evaluate() => Owner.Evaluate(this);
}
