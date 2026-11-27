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
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;

namespace FormulaBuilder.Serialization;

/// <summary>Schema-driven XML using XmlReader/XmlWriter; DTDs and external entities are disabled.</summary>
public sealed class XmlFormulaSerializer : IFormulaCollectionSerializer
{
    public string Format => "xml";
    public string SerializeFormulas(IReadOnlyList<FormulaOperationDefinition> formulas, FormulaLimits? limits = null)
    {
        limits ??= FormulaLimits.Default;
        return WriteDocument("formulas", FormulaDocument.WriteFormulas(formulas, limits), limits);
    }
    public FormulaOperationDefinition[] DeserializeFormulas(string document, FormulaLimits? limits = null)
    {
        limits ??= FormulaLimits.Default;
        return FormulaDocument.ReadFormulas(ReadDocument(document, "formulas", limits), limits);
    }

    public string Serialize(Formula formula, FormulaLimits? limits = null)
    {
        limits ??= FormulaLimits.Default;
        return WriteDocument("formula", FormulaDocument.Write(formula, limits), limits);
    }
    private static string WriteDocument(string root, DocumentNode node, FormulaLimits limits)
    {
        var text = new StringBuilder();
        using (var output = new StringWriter(text, CultureInfo.InvariantCulture))
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings { OmitXmlDeclaration = true, Indent = true }))
            Write(writer, root, node);
        return FormulaDocument.CheckOutput(text.ToString(), limits);
    }
    private static void Write(XmlWriter writer, string name, DocumentNode node)
    {
        writer.WriteStartElement(name);
        if (node.Properties != null) foreach (var pair in node.Properties) Write(writer, pair.Key, pair.Value);
        else if (node.Items != null) for (int i = 0; i < node.Items.Count; i++) Write(writer, name == "formulas" ? "formula" : name == "parameters" ? "parameter" : "operand", node.Items[i]);
        else writer.WriteString(node.Scalar!);
        writer.WriteEndElement();
    }
    public Formula Deserialize(string document, FormulaLimits? limits = null)
    {
        limits ??= FormulaLimits.Default;
        return FormulaDocument.Read(ReadDocument(document, "formula", limits), limits);
    }
    private static DocumentNode ReadDocument(string document, string root, FormulaLimits limits)
    {
        FormulaDocument.CheckInput(document, limits);
        try
        {
            using var input = new StringReader(document);
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true,
                IgnoreWhitespace = true, MaxCharactersInDocument = limits.MaxDocumentCharacters
            });
            reader.MoveToContent();
            if (reader.Name != root) throw new FormulaException($"XML root must be <{root}>.");
            int count = 0;
            var node = Read(reader, limits, ref count);
            if (reader.MoveToContent() != XmlNodeType.None) throw new FormulaException("Trailing XML content.");
            return node;
        }
        catch (XmlException ex) { throw new FormulaException("Invalid XML: " + ex.Message, ex); }
    }
    private static DocumentNode Read(XmlReader reader, FormulaLimits limits, ref int count)
    {
        if (reader.Depth > limits.MaxDepth * 3 + 4 || ++count > limits.MaxNodes * 16L + 32) throw new FormulaException("Document depth or node limit exceeded.");
        if (reader.HasAttributes || reader.NamespaceURI.Length != 0) throw new FormulaException("Formula XML does not use attributes or XML namespaces.");
        string name = reader.Name;
        bool sequence = name is "operands" or "formulas" or "parameters";
        bool mapping = name is "formula" or "operand" or "return_settings" or "parameter" or "body";
        if (!sequence && !mapping) return DocumentNode.Text(reader.ReadElementContentAsString());
        var node = sequence ? DocumentNode.Sequence() : DocumentNode.Map();
        bool empty = reader.IsEmptyElement;
        reader.ReadStartElement();
        if (empty) return node;
        while (reader.MoveToContent() == XmlNodeType.Element)
        {
            string child = reader.Name;
            string item = name == "formulas" ? "formula" : name == "parameters" ? "parameter" : "operand";
            if (sequence && child != item) throw new FormulaException($"{name} must contain <{item}> elements.");
            var value = Read(reader, limits, ref count);
            if (sequence) node.Items!.Add(value); else node.Add(child, value);
        }
        reader.ReadEndElement();
        return node;
    }
}
