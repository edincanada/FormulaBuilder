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
using System.Buffers;
using System.Text;
using System.Text.Json;

namespace FormulaBuilder.Serialization;

/// <summary>Uses token APIs only: never JsonSerializer, reflection or runtime code generation.</summary>
public sealed class JsonFormulaSerializer : IFormulaCollectionSerializer
{
    public string Format => "json";
    public string SerializeFormulas(IReadOnlyList<FormulaOperationDefinition> formulas, FormulaLimits? limits = null)
    {
        limits ??= FormulaLimits.Default;
        return FormulaDocument.CheckOutput(JsonTokens.Write(FormulaDocument.WriteFormulas(formulas, limits)), limits);
    }
    public FormulaOperationDefinition[] DeserializeFormulas(string document, FormulaLimits? limits = null)
    {
        limits ??= FormulaLimits.Default;
        FormulaDocument.CheckInput(document, limits);
        return FormulaDocument.ReadFormulas(JsonTokens.Read(document, limits), limits);
    }

    public string Serialize(Formula formula, FormulaLimits? limits = null)
    {
        limits ??= FormulaLimits.Default;
        return FormulaDocument.CheckOutput(JsonTokens.Write(FormulaDocument.Write(formula, limits)), limits);
    }
    public Formula Deserialize(string document, FormulaLimits? limits = null)
    {
        limits ??= FormulaLimits.Default;
        FormulaDocument.CheckInput(document, limits);
        return FormulaDocument.Read(JsonTokens.Read(document, limits), limits);
    }
}

internal static class JsonTokens
{
    internal static DocumentNode Read(string document, FormulaLimits limits)
    {
        try
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(document), new JsonReaderOptions { MaxDepth = limits.MaxDepth * 3 + 4 });
            int tokens = 0;
            if (!reader.Read()) throw new FormulaException("Empty JSON document.");
            var root = ReadNode(ref reader, ref tokens, limits.MaxNodes * 16L + 32);
            if (reader.Read()) throw new FormulaException("Trailing JSON content.");
            return root;
        }
        catch (JsonException ex) { throw new FormulaException("Invalid JSON: " + ex.Message, ex); }
    }
    private static DocumentNode ReadNode(ref Utf8JsonReader reader, ref int tokens, long limit)
    {
        if (++tokens > limit) throw new FormulaException("Document node limit exceeded.");
        return reader.TokenType switch
        {
            JsonTokenType.StartObject => ReadObject(ref reader, ref tokens, limit),
            JsonTokenType.StartArray => ReadArray(ref reader, ref tokens, limit),
            JsonTokenType.String => DocumentNode.Text(reader.GetString()!),
            JsonTokenType.Number => DocumentNode.Text(Encoding.UTF8.GetString(reader.ValueSpan), true),
            JsonTokenType.True => DocumentNode.Text("true", true),
            JsonTokenType.False => DocumentNode.Text("false", true),
            _ => throw new FormulaException("Null and unsupported JSON tokens are not formula values.")
        };
    }

    private static DocumentNode ReadObject(ref Utf8JsonReader reader, ref int tokens, long limit)
    {
        var map = DocumentNode.Map();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName) throw new FormulaException("Expected a property name.");
            string name = reader.GetString()!;
            if (!reader.Read()) throw new FormulaException("Missing property value.");
            map.Add(name, ReadNode(ref reader, ref tokens, limit));
        }
        if (reader.TokenType != JsonTokenType.EndObject) throw new FormulaException("Unterminated object.");
        return map;
    }

    private static DocumentNode ReadArray(ref Utf8JsonReader reader, ref int tokens, long limit)
    {
        var sequence = DocumentNode.Sequence();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            sequence.Items!.Add(ReadNode(ref reader, ref tokens, limit));
        if (reader.TokenType != JsonTokenType.EndArray) throw new FormulaException("Unterminated array.");
        return sequence;
    }

    internal static string Write(DocumentNode node)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true })) WriteNode(writer, node);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
    private static void WriteNode(Utf8JsonWriter writer, DocumentNode node)
    {
        if (node.Properties != null)
        {
            writer.WriteStartObject();
            foreach (var pair in node.Properties) { writer.WritePropertyName(pair.Key); WriteNode(writer, pair.Value); }
            writer.WriteEndObject();
        }
        else if (node.Items != null)
        {
            writer.WriteStartArray();
            for (int i = 0; i < node.Items.Count; i++) WriteNode(writer, node.Items[i]);
            writer.WriteEndArray();
        }
        else if (node.Raw) writer.WriteRawValue(node.Scalar!, false);
        else writer.WriteStringValue(node.Scalar);
    }
}
