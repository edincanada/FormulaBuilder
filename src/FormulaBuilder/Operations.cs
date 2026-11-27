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

/// <summary>Explicit registration with optional synchronization. Compiled formulas retain resolved definitions.</summary>
public sealed class OperationRegistry
{
    internal object? SyncRoot { get; }
    private readonly Dictionary<(string, string), OperationDefinition> _operations = new();
    private readonly Dictionary<(string, string), FormulaOperationDefinition> _formulas = new();
    public OperationRegistry() : this(false) { }
    /// <summary>When enabled, synchronizes registration, resolution, and complete compilations.</summary>
    public OperationRegistry(bool threadSafe) { SyncRoot = threadSafe ? new object() : null; }
    public void Register(OperationDefinition operation)
    {
        if (SyncRoot == null) { RegisterCore(operation); return; }
        lock (SyncRoot) RegisterCore(operation);
    }
    private void RegisterCore(OperationDefinition operation)
    {
        if (operation == null) throw new ArgumentNullException(nameof(operation));
        if (_formulas.ContainsKey((operation.Namespace, operation.Name)) || !_operations.TryAdd((operation.Namespace, operation.Name), operation))
            throw new ArgumentException($"Operation '{operation.Namespace}.{operation.Name}' is already registered.");
    }
    public void RegisterFormula(FormulaOperationDefinition formula)
    {
        if (SyncRoot == null) { RegisterFormulaCore(formula); return; }
        lock (SyncRoot) RegisterFormulaCore(formula);
    }
    private void RegisterFormulaCore(FormulaOperationDefinition formula)
    {
        if (formula == null) throw new ArgumentNullException(nameof(formula));
        EnsureAvailable(formula.Namespace, formula.Name);
        _formulas.Add((formula.Namespace, formula.Name), formula);
    }
    /// <summary>Registers a collection atomically. Dependencies are resolved when compiling.</summary>
    public void RegisterFormulas(IReadOnlyList<FormulaOperationDefinition> formulas)
    {
        if (SyncRoot == null) { RegisterFormulasCore(formulas); return; }
        lock (SyncRoot) RegisterFormulasCore(formulas);
    }
    private void RegisterFormulasCore(IReadOnlyList<FormulaOperationDefinition> formulas)
    {
        if (formulas == null) throw new ArgumentNullException(nameof(formulas));
        var pending = new Dictionary<(string, string), FormulaOperationDefinition>();
        foreach (var formula in formulas)
        {
            if (formula == null) throw new ArgumentException("Null formula.", nameof(formulas));
            EnsureAvailable(formula.Namespace, formula.Name);
            if (!pending.TryAdd((formula.Namespace, formula.Name), formula))
                throw new ArgumentException($"Duplicate operation '{formula.Namespace}.{formula.Name}'.");
        }
        foreach (var entry in pending) _formulas.Add(entry.Key, entry.Value);
    }
    private void EnsureAvailable(string ns, string name)
    {
        if (_operations.ContainsKey((ns, name)) || _formulas.ContainsKey((ns, name)))
            throw new ArgumentException($"Operation '{ns}.{name}' is already registered.");
    }
    public FormulaOperationDefinition ResolveFormula(string @namespace, string name)
    {
        if (SyncRoot == null) return ResolveFormulaCore(@namespace, name);
        lock (SyncRoot) return ResolveFormulaCore(@namespace, name);
    }
    private FormulaOperationDefinition ResolveFormulaCore(string @namespace, string name)
        => _formulas.TryGetValue((@namespace, name), out var formula) ? formula
            : throw new FormulaException($"Unknown formula operation '{@namespace}.{name}'.");
    internal bool TryResolveFormula(string ns, string name, out FormulaOperationDefinition formula)
    {
        if (SyncRoot == null) return _formulas.TryGetValue((ns, name), out formula!);
        lock (SyncRoot) return _formulas.TryGetValue((ns, name), out formula!);
    }
    public CompiledFormula Compile(string @namespace, string name, FormulaLimits? limits = null)
    {
        if (SyncRoot == null) return CompileCore(@namespace, name, limits);
        lock (SyncRoot) return CompileCore(@namespace, name, limits);
    }
    private CompiledFormula CompileCore(string @namespace, string name, FormulaLimits? limits)
    {
        var definition = ResolveFormula(@namespace, name);
        var operands = new Expression[definition.Parameters.Count];
        for (int i = 0; i < operands.Length; i++) operands[i] = definition.Parameters[i];
        return new Formula(new OperationExpression(@namespace, name, operands)).Compile(this, limits);
    }
    public OperationDefinition Resolve(string @namespace, string name)
    {
        if (SyncRoot == null) return ResolveCore(@namespace, name);
        lock (SyncRoot) return ResolveCore(@namespace, name);
    }
    private OperationDefinition ResolveCore(string @namespace, string name) => _operations.TryGetValue((@namespace, name), out var operation)
        ? operation : throw new FormulaException($"Unknown operation '{@namespace}.{name}'.");
    public static OperationRegistry CreateDefault() => CreateDefault(false);
    public static OperationRegistry CreateDefault(bool threadSafe)
    {
        var registry = new OperationRegistry(threadSafe);
        BuiltInOperations.Register(registry);
        return registry;
    }
}
