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
using System.Text;

namespace FormulaBuilder.Serialization;

/// <summary>Formula-oriented YAML: block/flow mappings and sequences, plain and quoted scalars.</summary>
/// <remarks>Tags, anchors, aliases, directives, multiple documents and multiline scalars are rejected.</remarks>
public sealed class YamlFormulaSerializer : IFormulaCollectionSerializer
{
    public string Format => "yaml";
    public string SerializeFormulas(IReadOnlyList<FormulaOperationDefinition> formulas, FormulaLimits? limits = null)
    {
        limits ??= FormulaLimits.Default;
        var text = new StringBuilder();
        Write(text, FormulaDocument.WriteFormulas(formulas, limits), 0);
        return FormulaDocument.CheckOutput(text.ToString(), limits);
    }
    public FormulaOperationDefinition[] DeserializeFormulas(string document, FormulaLimits? limits = null)
    {
        limits ??= FormulaLimits.Default;
        FormulaDocument.CheckInput(document, limits);
        return FormulaDocument.ReadFormulas(new YamlParser(document, limits).Read(), limits);
    }

    public string Serialize(Formula formula, FormulaLimits? limits = null)
    {
        limits ??= FormulaLimits.Default;
        var text = new StringBuilder();
        Write(text, FormulaDocument.Write(formula, limits), 0);
        return FormulaDocument.CheckOutput(text.ToString(), limits);
    }
    private static void Write(StringBuilder text, DocumentNode node, int indent)
    {
        if (node.Properties != null)
        {
            foreach (var pair in node.Properties)
            {
                text.Append(' ', indent).Append(pair.Key).Append(':');
                if (pair.Value.Scalar != null) text.Append(' ').Append(Scalar(pair.Value)).Append('\n');
                else if (pair.Value.Items is { Count: 0 }) text.Append(" []\n");
                else { text.Append('\n'); Write(text, pair.Value, indent + 2); }
            }
        }
        else if (node.Items != null)
        {
            if (node.Items.Count == 0) text.Append(' ', indent).Append("[]\n");
            for (int i = 0; i < node.Items.Count; i++)
            { text.Append(' ', indent).Append("-\n"); Write(text, node.Items[i], indent + 2); }
        }
    }
    private static string Scalar(DocumentNode node) => node.Raw ? node.Scalar! : JsonTokens.Write(node);
    public Formula Deserialize(string document, FormulaLimits? limits = null)
    {
        limits ??= FormulaLimits.Default;
        FormulaDocument.CheckInput(document, limits);
        return FormulaDocument.Read(new YamlParser(document, limits).Read(), limits);
    }
}

internal sealed class YamlParser
{
    private readonly struct Line
    {
        internal readonly int Indent;
        internal readonly string Text;
        internal Line(int indent, string text) { Indent = indent; Text = text; }
    }
    private readonly List<Line> _lines = new();
    private readonly FormulaLimits _limits;
    private int _index;
    private int _nodes;

    private struct LineReaderState
    {
        internal bool Started;
        internal bool Ended;
        internal StringBuilder? Flow;
        internal int FlowIndent;
        internal int Balance;
    }

    internal YamlParser(string document, FormulaLimits limits)
    {
        _limits = limits;
        ReadLines(document);
    }

    private void ReadLines(string document)
    {
        using var input = new System.IO.StringReader(document.TrimStart('\uFEFF'));
        var state = new LineReaderState();
        string? raw;
        while ((raw = input.ReadLine()) != null)
        {
            if (!TryReadLine(raw, ref state, out var line)) continue;
            _lines.Add(line);
            if (_lines.Count > _limits.MaxNodes * 16L + 32) throw Error("Document node limit exceeded.");
        }
        if (state.Flow != null) throw Error("Unterminated flow collection.");
    }

    private bool TryReadLine(string raw, ref LineReaderState state, out Line line)
    {
        line = default;
        int indent = 0;
        while (indent < raw.Length && raw[indent] == ' ') indent++;
        if (indent < raw.Length && raw[indent] == '\t') throw Error("Tabs cannot indent YAML.");
        string text = StripComment(raw.Substring(indent)).TrimEnd();
        if (text.Length == 0 || !CompleteFlowLine(ref text, ref indent, ref state)) return false;
        if (!AcceptDocumentLine(text, ref state)) return false;
        line = new Line(indent, text);
        return true;
    }

    private static bool CompleteFlowLine(ref string text, ref int indent, ref LineReaderState state)
    {
        if (state.Flow != null)
        {
            state.Flow.Append(' ').Append(text);
            state.Balance += FlowBalance(text);
            if (state.Balance > 0) return false;
            text = state.Flow.ToString();
            indent = state.FlowIndent;
            state.Flow = null;
        }
        else if (StartsFlow(text))
        {
            state.Balance = FlowBalance(text);
            if (state.Balance <= 0) return true;
            state.Flow = new StringBuilder(text);
            state.FlowIndent = indent;
            return false;
        }
        return true;
    }

    private bool AcceptDocumentLine(string text, ref LineReaderState state)
    {
        if (text == "---")
        {
            if (state.Started || state.Ended || _lines.Count != 0) throw Error("Only one YAML document is supported.");
            state.Started = true;
            return false;
        }
        if (text == "...")
        {
            if (state.Ended) throw Error("Duplicate document end.");
            state.Ended = true;
            return false;
        }
        if (state.Ended) throw Error("Content after YAML document end.");
        return true;
    }

    internal DocumentNode Read()
    {
        if (_lines.Count == 0) throw Error("Empty YAML document.");
        var root = Block(_lines[0].Indent, 0);
        if (_index != _lines.Count) throw Error("Unexpected indentation or trailing YAML content.");
        return root;
    }
    private void Limit(int depth)
    {
        if (depth > _limits.MaxDepth * 3 + 4 || ++_nodes > _limits.MaxNodes * 16L + 32) throw Error("Document depth or node limit exceeded.");
    }
    private DocumentNode Block(int indent, int depth)
    {
        Limit(depth);
        if (_lines[_index].Text[0] is '{' or '[')
        {
            string text = _lines[_index++].Text;
            return Inline(text, depth + 1);
        }
        return IsItem(_lines[_index].Text) ? BlockSequence(indent, depth) : BlockMapping(indent, depth);
    }

    private DocumentNode BlockSequence(int indent, int depth)
    {
        var list = DocumentNode.Sequence();
        while (_index < _lines.Count && _lines[_index].Indent == indent && IsItem(_lines[_index].Text))
        {
            string item = _lines[_index].Text.Length == 1 ? "" : _lines[_index].Text.Substring(2).Trim();
            _index++;
            list.Items!.Add(SequenceItem(item, indent, depth));
        }
        return list;
    }

    private DocumentNode SequenceItem(string item, int indent, int depth)
    {
        if (item.Length == 0) return Child(indent, depth + 1);
        if (FindColon(item) >= 0 && item[0] != '{' && item[0] != '[')
            return SequenceMapping(item, indent, depth);
        return Inline(item, depth + 1);
    }

    private DocumentNode SequenceMapping(string item, int indent, int depth)
    {
        var map = DocumentNode.Map();
        Entry(map, item, indent + 2, depth + 1);
        while (_index < _lines.Count && _lines[_index].Indent > indent)
        {
            if (_lines[_index].Indent != indent + 2) throw Error("Invalid sequence mapping indentation.");
            string entry = _lines[_index++].Text;
            Entry(map, entry, indent + 2, depth + 1);
        }
        return map;
    }

    private DocumentNode BlockMapping(int indent, int depth)
    {
        var result = DocumentNode.Map();
        while (_index < _lines.Count && _lines[_index].Indent == indent && !IsItem(_lines[_index].Text))
        {
            string entry = _lines[_index++].Text;
            Entry(result, entry, indent, depth + 1);
        }
        return result;
    }
    private void Entry(DocumentNode map, string text, int indent, int depth)
    {
        Limit(depth);
        int colon = FindColon(text);
        if (colon < 0) throw Error("Expected a YAML key: value entry.");
        string key = Scalar(text.Substring(0, colon).Trim()).TextValue();
        string value = text.Substring(colon + 1).Trim();
        map.Add(key, value.Length == 0 ? Child(indent, depth + 1, true) : Inline(value, depth + 1));
    }
    private DocumentNode Child(int indent, int depth, bool allowIndentlessSequence = false)
    {
        if (_index >= _lines.Count || _lines[_index].Indent < indent ||
            (_lines[_index].Indent == indent && (!allowIndentlessSequence || !IsItem(_lines[_index].Text))))
            throw Error("Missing indented YAML value.");
        return Block(_lines[_index].Indent, depth);
    }
    private DocumentNode Inline(string text, int depth)
    {
        Limit(depth);
        if (text.Length > 0 && text[0] is '{' or '[')
        {
            int position = 0;
            var node = Flow(text, ref position, depth + 1);
            SkipSpaces(text, ref position);
            if (position != text.Length) throw Error("Trailing flow content.");
            return node;
        }
        return Scalar(text);
    }
    private DocumentNode Flow(string text, ref int position, int depth)
    {
        Limit(depth);
        SkipSpaces(text, ref position);
        if (position == text.Length) throw Error("Unterminated flow value.");
        char first = text[position];
        if (first is '{' or '[') return FlowCollection(text, ref position, depth);
        return Scalar(FlowScalar(text, ref position, false));
    }

    private DocumentNode FlowCollection(string text, ref int position, int depth)
    {
        bool map = text[position] == '{';
        char end = map ? '}' : ']';
        var result = map ? DocumentNode.Map() : DocumentNode.Sequence();
        position++;
        SkipSpaces(text, ref position);
        while (position < text.Length && text[position] != end)
        {
            if (map) FlowEntry(result, text, ref position, depth);
            else result.Items!.Add(Flow(text, ref position, depth + 1));
            SkipSpaces(text, ref position);
            if (position < text.Length && text[position] == end) break;
            if (position == text.Length || text[position++] != ',') throw Error("Missing flow separator.");
            SkipSpaces(text, ref position);
        }
        if (position == text.Length || text[position++] != end) throw Error("Unterminated flow collection.");
        return result;
    }

    private void FlowEntry(DocumentNode map, string text, ref int position, int depth)
    {
        string key = FlowScalar(text, ref position, true);
        SkipSpaces(text, ref position);
        if (position == text.Length || text[position++] != ':') throw Error("Missing flow mapping colon.");
        map.Add(Scalar(key).TextValue(), Flow(text, ref position, depth + 1));
    }
    private static string FlowScalar(string text, ref int position, bool key)
    {
        SkipSpaces(text, ref position);
        int start = position;
        if (position < text.Length && text[position] is '\'' or '"')
            SkipQuotedScalar(text, ref position);
        else while (position < text.Length && text[position] is not ',' and not ']' and not '}' && (!key || text[position] != ':')) position++;
        return text.Substring(start, position - start).Trim();
    }

    private static void SkipQuotedScalar(string text, ref int position)
    {
        char quote = text[position++];
        while (position < text.Length)
        {
            char c = text[position++];
            if (quote == '"' && c == '\\') { position++; continue; }
            if (c != quote) continue;
            if (quote == '\'' && position < text.Length && text[position] == '\'') { position++; continue; }
            return;
        }
        throw Error("Unterminated quoted scalar.");
    }
    private DocumentNode Scalar(string text)
    {
        if (text.Length == 0) throw Error("Empty YAML scalar.");
        if (text[0] == '"')
        {
            var node = JsonTokens.Read(text, _limits);
            if (node.Scalar == null) throw Error("Expected a quoted scalar.");
            return node;
        }
        if (text[0] == '\'') return SingleQuotedScalar(text);
        if (text[0] is '&' or '*' or '!' or '|' or '>' or '%' or '@' or '`' or '{' or '[' || text is "null" or "Null" or "NULL" or "~")
            throw Error("Unsupported YAML scalar, tag, anchor or alias.");
        return DocumentNode.Text(text);
    }

    private static DocumentNode SingleQuotedScalar(string text)
    {
        if (text.Length < 2 || text[^1] != '\'') throw Error("Unterminated single-quoted scalar.");
        var result = new StringBuilder();
        for (int i = 1; i < text.Length - 1; i++)
        {
            char c = text[i];
            if (c == '\'' && (i + 1 >= text.Length - 1 || text[++i] != '\'')) throw Error("Single quotes must be doubled.");
            result.Append(c);
        }
        return DocumentNode.Text(result.ToString());
    }
    private static bool IsItem(string text) => text == "-" || text.StartsWith("- ", StringComparison.Ordinal);
    private static bool StartsFlow(string text)
    {
        if (IsItem(text)) text = text.Substring(1).TrimStart();
        if (text.Length == 0) return false;
        if (text[0] is '[' or '{') return true;
        int colon = FindColon(text);
        if (colon < 0) return false;
        string value = text.Substring(colon + 1).TrimStart();
        return value.Length > 0 && value[0] is '[' or '{';
    }
    private static int FlowBalance(string text)
    {
        int balance = 0;
        char quote = '\0';
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (SkipQuotedCharacter(text, ref i, ref quote)) continue;
            if (c is '[' or '{') balance++;
            else if (c is ']' or '}') balance--;
        }
        return balance;
    }
    private static void SkipSpaces(string text, ref int position) { while (position < text.Length && char.IsWhiteSpace(text[position])) position++; }
    private static int FindColon(string text)
    {
        char quote = '\0';
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (SkipQuotedCharacter(text, ref i, ref quote)) continue;
            if (c == ':' && (i + 1 == text.Length || char.IsWhiteSpace(text[i + 1]))) return i;
        }
        return -1;
    }
    private static string StripComment(string text)
    {
        char quote = '\0';
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (SkipQuotedCharacter(text, ref i, ref quote)) continue;
            if (c == '#' && (i == 0 || char.IsWhiteSpace(text[i - 1]))) return text.Substring(0, i);
        }
        return text;
    }

    private static bool SkipQuotedCharacter(string text, ref int index, ref char quote)
    {
        char c = text[index];
        if (quote == '\0')
        {
            if (c is not '\'' and not '"') return false;
            quote = c;
        }
        else if (quote == '"' && c == '\\') index++;
        else if (c == quote)
        {
            if (quote == '\'' && index + 1 < text.Length && text[index + 1] == '\'') index++;
            else quote = '\0';
        }
        return true;
    }

    private static FormulaException Error(string message) => new("Invalid YAML: " + message);
}
