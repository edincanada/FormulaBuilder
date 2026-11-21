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

public delegate FormulaValue OperationEvaluator(ReadOnlySpan<FormulaValue> operands);
public enum EvaluationStrategy { Eager, And, Or, Conditional }

public sealed class OperationDefinition
{
    public string Namespace { get; }
    public string Name { get; }
    public int MinOperands { get; }
    public int MaxOperands { get; }
    public OperationEvaluator Evaluator { get; }
    public EvaluationStrategy Strategy { get; }
    public ReturnSettings? DefaultReturnSettings { get; }
    public OperationDefinition(string @namespace, string name, int minOperands, int maxOperands,
        OperationEvaluator evaluator, ReturnSettings? defaultReturnSettings = null, EvaluationStrategy strategy = EvaluationStrategy.Eager)
    {
        if (string.IsNullOrWhiteSpace(@namespace) || string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Namespace and operation name are required.");
        if (minOperands < 0 || maxOperands < minOperands) throw new ArgumentOutOfRangeException(nameof(minOperands));
        if ((uint)strategy > (uint)EvaluationStrategy.Conditional) throw new ArgumentOutOfRangeException(nameof(strategy));
        if (strategy == EvaluationStrategy.Conditional && (minOperands != 3 || maxOperands != 3)) throw new ArgumentException("Conditional operations require three operands.");
        if (strategy is EvaluationStrategy.And or EvaluationStrategy.Or && minOperands < 1) throw new ArgumentException("Logical operations require an operand.");
        Namespace = @namespace; Name = name; MinOperands = minOperands; MaxOperands = maxOperands;
        Evaluator = evaluator ?? throw new ArgumentNullException(nameof(evaluator)); Strategy = strategy; DefaultReturnSettings = defaultReturnSettings;
    }
}

/// <summary>Explicit registration only. Configure before compiling; compiled formulas retain resolved definitions.</summary>
public sealed class OperationRegistry
{
    private readonly Dictionary<(string, string), OperationDefinition> _operations = new();
    public void Register(OperationDefinition operation)
    {
        if (operation == null) throw new ArgumentNullException(nameof(operation));
        if (!_operations.TryAdd((operation.Namespace, operation.Name), operation))
            throw new ArgumentException($"Operation '{operation.Namespace}.{operation.Name}' is already registered.");
    }
    public OperationDefinition Resolve(string @namespace, string name) => _operations.TryGetValue((@namespace, name), out var operation)
        ? operation : throw new FormulaException($"Unknown operation '{@namespace}.{name}'.");
    public static OperationRegistry CreateDefault()
    {
        var registry = new OperationRegistry();
        BuiltInOperations.Register(registry);
        return registry;
    }
}
