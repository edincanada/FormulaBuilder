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

public abstract class Expression
{
    // New operations use OperationExpression rather than introducing unknown node kinds.
    private protected Expression() { }
}

public sealed class ConstantExpression : Expression
{
    public FormulaValue Value { get; }
    public ConstantExpression(FormulaValue value) => Value = value;
}

public sealed class ParameterExpression : Expression
{
    public string Name { get; }
    public FormulaType Type { get; }
    public bool AcceptsUpcasting { get; }
    public bool AcceptsDowncasting { get; }
    public ParameterExpression(string name, FormulaType type, bool acceptsUpcasting = true, bool acceptsDowncasting = false)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A parameter needs a name.", nameof(name));
        if ((uint)type > (uint)FormulaType.Decimal) throw new ArgumentOutOfRangeException(nameof(type));
        Name = name; Type = type; AcceptsUpcasting = acceptsUpcasting; AcceptsDowncasting = acceptsDowncasting;
    }
}

public enum ReturnMode { HighestPrecisionOperand, Fixed }

public readonly struct ReturnSettings
{
    public ReturnMode Mode { get; }
    public FormulaType Type { get; }
    private ReturnSettings(ReturnMode mode, FormulaType type) { Mode = mode; Type = type; }
    public static ReturnSettings HighestPrecisionOperand => default;
    public static ReturnSettings Fixed(FormulaType type)
    {
        if ((uint)type > (uint)FormulaType.Decimal) throw new ArgumentOutOfRangeException(nameof(type));
        return new(ReturnMode.Fixed, type);
    }
}

public sealed class OperationExpression : Expression
{
    public string Namespace { get; }
    public string Operation { get; }
    public IReadOnlyList<Expression> Operands { get; }
    /// <summary>Null uses the operation's default return policy.</summary>
    public ReturnSettings? ReturnSettings { get; }
    public OperationExpression(string @namespace, string operation, params Expression[] operands)
        : this(@namespace, operation, null, operands) { }
    public OperationExpression(string @namespace, string operation, ReturnSettings? returnSettings, params Expression[] operands)
    {
        if (string.IsNullOrWhiteSpace(@namespace)) throw new ArgumentException("An operation needs a namespace.", nameof(@namespace));
        if (string.IsNullOrWhiteSpace(operation)) throw new ArgumentException("An operation needs a name.", nameof(operation));
        if (operands == null) throw new ArgumentNullException(nameof(operands));
        var copy = new Expression[operands.Length];
        for (int i = 0; i < copy.Length; i++) copy[i] = operands[i] ?? throw new ArgumentException("Null operand.", nameof(operands));
        Namespace = @namespace; Operation = operation; ReturnSettings = returnSettings;
        Operands = Array.AsReadOnly(copy);
    }
}

public sealed class Formula
{
    public Expression Root { get; }
    public Formula(Expression root) => Root = root ?? throw new ArgumentNullException(nameof(root));
    public CompiledFormula Compile(OperationRegistry? operations = null, FormulaLimits? limits = null)
        => CompiledFormula.Create(this, operations ?? OperationRegistry.CreateDefault(), limits ?? FormulaLimits.Default);
}

/// <summary>Limits apply to authored and deserialized formulas. Depth counts expression nodes.</summary>
public sealed class FormulaLimits
{
    public static FormulaLimits Default { get; } = new();
    public int MaxDepth { get; }
    public int MaxNodes { get; }
    public int MaxOperands { get; }
    public int MaxDocumentCharacters { get; }
    public FormulaLimits(int maxDepth = 64, int maxNodes = 10000, int maxOperands = 1024, int maxDocumentCharacters = 1048576)
    {
        if (maxDepth < 1 || maxDepth > 256 || maxNodes < 1 || maxOperands < 1 || maxDocumentCharacters < 1)
            throw new ArgumentOutOfRangeException(nameof(maxDepth), "Limits must be positive; depth cannot exceed 256.");
        MaxDepth = maxDepth; MaxNodes = maxNodes; MaxOperands = maxOperands; MaxDocumentCharacters = maxDocumentCharacters;
    }
}

public sealed class FormulaException : Exception
{
    public FormulaException(string message) : base(message) { }
    public FormulaException(string message, Exception inner) : base(message, inner) { }
}
