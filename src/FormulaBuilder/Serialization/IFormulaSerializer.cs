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

public sealed class FormulaSerializerRegistry
{
    private readonly Dictionary<string, IFormulaSerializer> _formats = new(StringComparer.OrdinalIgnoreCase);
    public void Register(IFormulaSerializer serializer)
    {
        if (serializer == null) throw new ArgumentNullException(nameof(serializer));
        if (string.IsNullOrWhiteSpace(serializer.Format)) throw new ArgumentException("A format name is required.");
        if (!_formats.TryAdd(serializer.Format, serializer)) throw new ArgumentException($"Format '{serializer.Format}' is already registered.");
    }
    public IFormulaSerializer Resolve(string format) => _formats.TryGetValue(format, out var serializer)
        ? serializer : throw new FormulaException($"Unknown serialization format '{format}'.");
    public static FormulaSerializerRegistry CreateDefault()
    {
        var registry = new FormulaSerializerRegistry();
        registry.Register(new JsonFormulaSerializer());
        registry.Register(new XmlFormulaSerializer());
        registry.Register(new YamlFormulaSerializer());
        return registry;
    }
}
