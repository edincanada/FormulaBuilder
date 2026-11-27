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

/// <summary>Implement directly to add formats without reflection or changes to the evaluator.</summary>
public interface IFormulaSerializer
{
    string Format { get; }
    string Serialize(Formula formula, FormulaLimits? limits = null);
    Formula Deserialize(string document, FormulaLimits? limits = null);
}

/// <summary>Optional collection support, preserving existing custom single-formula serializers.</summary>
public interface IFormulaCollectionSerializer : IFormulaSerializer
{
    string SerializeFormulas(IReadOnlyList<FormulaOperationDefinition> formulas, FormulaLimits? limits = null);
    FormulaOperationDefinition[] DeserializeFormulas(string document, FormulaLimits? limits = null);
}

public sealed class FormulaSerializerRegistry
{
    private readonly object? _syncRoot;
    private readonly Dictionary<string, IFormulaSerializer> _formats = new(StringComparer.OrdinalIgnoreCase);
    public FormulaSerializerRegistry() : this(false) { }
    /// <summary>Synchronizes registration and resolution, but not calls to the serializers themselves.</summary>
    public FormulaSerializerRegistry(bool threadSafe) { _syncRoot = threadSafe ? new object() : null; }
    public void Register(IFormulaSerializer serializer)
    {
        if (_syncRoot == null) { RegisterCore(serializer); return; }
        lock (_syncRoot) RegisterCore(serializer);
    }
    private void RegisterCore(IFormulaSerializer serializer)
    {
        if (serializer == null) throw new ArgumentNullException(nameof(serializer));
        if (string.IsNullOrWhiteSpace(serializer.Format)) throw new ArgumentException("A format name is required.");
        if (!_formats.TryAdd(serializer.Format, serializer)) throw new ArgumentException($"Format '{serializer.Format}' is already registered.");
    }
    public IFormulaSerializer Resolve(string format)
    {
        if (_syncRoot == null) return ResolveCore(format);
        lock (_syncRoot) return ResolveCore(format);
    }
    private IFormulaSerializer ResolveCore(string format) => _formats.TryGetValue(format, out var serializer)
        ? serializer : throw new FormulaException($"Unknown serialization format '{format}'.");
    public IFormulaCollectionSerializer ResolveCollection(string format) => Resolve(format) as IFormulaCollectionSerializer
        ?? throw new FormulaException($"Format '{format}' does not support multiple formulas.");
    public static FormulaSerializerRegistry CreateDefault() => CreateDefault(false);
    public static FormulaSerializerRegistry CreateDefault(bool threadSafe)
    {
        var registry = new FormulaSerializerRegistry(threadSafe);
        registry.Register(new JsonFormulaSerializer());
        registry.Register(new XmlFormulaSerializer());
        registry.Register(new YamlFormulaSerializer());
        return registry;
    }
}
