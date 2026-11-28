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
using System.IO.Compression;
using System.Net;
using System.Text;
using FormulaBuilder;
using FormulaBuilder.Serialization;

namespace FormulaBuilder.Documentation;

internal static class Program
{
    private static readonly string[] Languages = { "csharp", "json", "xml", "yaml" };
    private static readonly string[] Labels = { "C#", "JSON", "XML", "YAML" };
    private static readonly string[] Extensions = { "cs", "json", "xml", "yaml" };
    private static readonly string[] Categories = { "constant", "arithmetic", "logical", "comparison", "trigonometry", "statistical" };
    private static readonly UTF8Encoding Utf8 = new(false);

    private static int Main(string[] args)
    {
        try
        {
            string root = Directory.GetCurrentDirectory();
            bool check = ParseCheckOption(args);
            GenerateDocumentation(root, check);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
    }

    private static bool ParseCheckOption(string[] args)
    {
        bool check = args.Length == 1 && args[0] == "--check";
        if (args.Length > 1 || (args.Length == 1 && !check)) throw new ArgumentException("Use no arguments, or --check, from the repository root.");
        return check;
    }

    private static void GenerateDocumentation(string root, bool check)
    {
        string templatePath = Path.Combine(root, "tools/FormulaBuilder.Documentation/page.template.html");
        if (!File.Exists(templatePath)) throw new InvalidOperationException("Run this tool from the repository root.");
        var operations = Catalog.Operations();
        var recipes = Catalog.Recipes();
        var custom = Catalog.CustomOperation();
        var start = Catalog.GettingStarted();
        var all = new List<Example>(operations);
        all.AddRange(recipes); all.Add(custom); all.Add(start);
        var registry = OperationRegistry.CreateDefault();
        int operationCount = VerifyInventory(root, operations, registry);
        var archive = BuildExampleArchive(all);
        var snippets = ReadSnippets(root);
        AddGuideFiles(archive, snippets);
        foreach (string format in new[] { "json", "xml", "yaml" })
        {
            string document = File.ReadAllText(Path.Combine(root, "examples/quadratic-formulas." + format));
            var serializer = FormulaSerializerRegistry.CreateDefault().ResolveCollection(format);
            var loaded = serializer.DeserializeFormulas(document);
            string canonical = serializer.SerializeFormulas(loaded);
            if (canonical != serializer.SerializeFormulas(serializer.DeserializeFormulas(canonical)))
                throw new InvalidOperationException("Formula collection round trip failed: " + format);
            var operationsForDocument = OperationRegistry.CreateDefault();
            operationsForDocument.RegisterFormulas(loaded);
            var context = operationsForDocument.Compile("roots", "positive").CreateContext();
            context.SetParameter("a", FormulaValue.From(1d));
            context.SetParameter("b", FormulaValue.From(-3d));
            context.SetParameter("c", FormulaValue.From(2d));
            if (context.Evaluate().AsDouble() != 2d) throw new InvalidOperationException("Formula collection result failed: " + format);
            archive.Add("formula-collection/quadratic-formulas." + format, document);
        }
        string html = File.ReadAllText(templatePath)
            .Replace("@@OPERATION_COUNT@@", operationCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("@@EXAMPLE_COUNT@@", operations.Count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("@@RECIPE_COUNT@@", recipes.Count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("@@GETTING_STARTED@@", ExampleHtml(start, registry, false), StringComparison.Ordinal)
            .Replace("@@OPERATIONS@@", OperationsHtml(operations, registry), StringComparison.Ordinal)
            .Replace("@@RECIPES@@", RecipesHtml(recipes, registry), StringComparison.Ordinal)
            .Replace("@@CUSTOM_OPERATION@@", ExampleHtml(custom, registry, false), StringComparison.Ordinal);
        html = InsertSnippets(html, snippets);
        SaveOrCheckDocumentation(root, check, html, archive);
        WriteValidationProject(root, all, snippets);
        Console.WriteLine((check ? "Checked" : "Generated") + " docs/index.html and docs/examples.zip: " + operationCount + " operations, " + operations.Count + " operation examples, " + recipes.Count + " recipes.");
        Console.WriteLine("Validated " + all.Count + " formula examples and " + all.Count * 3 + " format round trips against expected results.");
    }

    private static Dictionary<string, string> BuildExampleArchive(List<Example> examples)
    {
        var serializers = new IFormulaSerializer[] { new JsonFormulaSerializer(), new XmlFormulaSerializer(), new YamlFormulaSerializer() };
        var archive = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var example in examples)
        {
            var registry = OperationRegistry.CreateDefault();
            example.ConfigureRegistry?.Invoke(registry);
            Example.AssertResult(Evaluate(example.Formula, example, registry), example.Expected, example.Id);
            example.Code = CodeExamples.Create(example);
            archive.Add(example.Id + "/Example.cs", example.Code);
            for (int i = 0; i < serializers.Length; i++)
            {
                string document = ValidateRoundTrip(example, serializers[i], registry);
                example.Documents[i] = document;
                archive.Add(example.Id + "/formula." + serializers[i].Format, document);
            }
        }
        return archive;
    }

    private static string ValidateRoundTrip(Example example, IFormulaSerializer serializer, OperationRegistry registry)
    {
        string document = CodeExamples.Normalize(serializer.Serialize(example.Formula));
        var loaded = serializer.Deserialize(document);
        Example.AssertResult(Evaluate(loaded, example, registry), example.Expected, example.Id + " / " + serializer.Format);
        if (CodeExamples.Normalize(serializer.Serialize(loaded)) != document) throw new InvalidOperationException(example.Id + ": unstable round trip.");
        return document;
    }

    private static void AddGuideFiles(Dictionary<string, string> archive, Dictionary<string, string> snippets)
    {
        foreach (var pair in snippets) archive.Add("guide/" + pair.Key + ".cs", pair.Value);
        archive.Add("README.txt", "FormulaBuilder documentation examples\n\nEach example folder contains a complete C# console program and equivalent JSON, XML, and YAML formulas.\nCreate a C# 10 console application with a project reference to src/FormulaBuilder/FormulaBuilder.csproj (or reference the local NuGet package) and replace Program.cs with the example's Example.cs.\nFor a deserialized formula, assign the parameters listed in the C# example before evaluating. Parameter values are not stored in the serialized formula.\nThe custom-square example needs its explicit operation registration when compiling.\nThe guide/format-usage.cs example also needs the class in guide/format-class.cs.\nThe guide/load.cs example runs from the repository root and reads examples/add.json.\nThe guide files are independent snippets, not files to compile all together.\n");
    }

    private static string InsertSnippets(string html, Dictionary<string, string> snippets)
    {
        foreach (var pair in snippets) html = html.Replace("@@SNIPPET_" + pair.Key.ToUpperInvariant() + "@@", CodeBlock(pair.Value, "csharp", pair.Key + ".cs"), StringComparison.Ordinal);
        html = CodeExamples.Normalize(html);
        if (html.Contains("@@", StringComparison.Ordinal)) throw new InvalidOperationException("Unresolved documentation template marker.");
        return html;
    }

    private static void SaveOrCheckDocumentation(string root, bool check, string html, Dictionary<string, string> archive)
    {
        string outputPath = Path.Combine(root, "docs/index.html");
        string zipPath = Path.Combine(root, "docs/examples.zip");
        if (check)
        {
            if (!File.Exists(outputPath) || CodeExamples.Normalize(File.ReadAllText(outputPath)) != html) throw new InvalidOperationException("HTML documentation is stale. Run scripts/Build-Documentation.ps1.");
            CheckArchive(zipPath, archive);
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            File.WriteAllText(outputPath, html, Utf8);
            WriteArchive(zipPath, archive);
        }
    }

    private static FormulaValue Evaluate(Formula formula, Example example, OperationRegistry registry)
    {
        var context = formula.Compile(registry).CreateContext();
        foreach (var parameter in example.Parameters) context.SetParameter(parameter.Name, parameter.Value);
        return context.Evaluate();
    }

    private static int VerifyInventory(string root, List<Example> examples, OperationRegistry registry)
    {
        var documented = new HashSet<string>(StringComparer.Ordinal);
        foreach (var example in examples)
        {
            var call = (OperationExpression)example.Formula.Root;
            registry.Resolve(call.Namespace, call.Operation);
            documented.Add(call.Namespace + "." + call.Operation);
        }
        var registered = new HashSet<string>(StringComparer.Ordinal);
        foreach (string sourceLine in File.ReadLines(Path.Combine(root, "src/FormulaBuilder/BuiltInOperations.cs")))
        {
            string line = sourceLine.TrimStart();
            const string prefix = "Add(registry, \"";
            if (!line.StartsWith(prefix, StringComparison.Ordinal)) continue;
            int namespaceEnd = line.IndexOf('"', prefix.Length);
            int nameStart = line.IndexOf('"', namespaceEnd + 1) + 1;
            int nameEnd = line.IndexOf('"', nameStart);
            registered.Add(line.Substring(prefix.Length, namespaceEnd - prefix.Length) + "." + line.Substring(nameStart, nameEnd - nameStart));
        }
        if (registered.Count == 0 || !registered.SetEquals(documented)) throw new InvalidOperationException("Operation documentation does not match BuiltInOperations registrations.");
        return registered.Count;
    }

    private static Dictionary<string, string> ReadSnippets(string root)
    {
        var snippets = new Dictionary<string, string>(StringComparer.Ordinal);
        string[] names = { "load", "reuse", "returns", "limits", "format-class", "format-usage", "formula-collection" };
        foreach (string name in names)
            snippets.Add(name, File.ReadAllText(Path.Combine(root, "tools/FormulaBuilder.Documentation/Snippets/" + name + ".cs.txt")).Replace("\r\n", "\n", StringComparison.Ordinal));
        return snippets;
    }

    private static string OperationsHtml(List<Example> examples, OperationRegistry registry)
    {
        var html = new StringBuilder();
        foreach (string category in Categories)
        {
            html.Append("<section class=\"operation-group\" data-operation-group id=\"namespace-").Append(category).AppendLine("\">");
            html.Append("<div class=\"category-heading\"><h3>").Append(category).Append("</h3><a href=\"#operations\">Back to filters ↑</a></div>");
            foreach (var example in examples)
                if (((OperationExpression)example.Formula.Root).Namespace == category) html.Append(ExampleHtml(example, registry, true));
            html.AppendLine("</section>");
        }
        return html.ToString();
    }

    private static string RecipesHtml(List<Example> examples, OperationRegistry registry)
    {
        var html = new StringBuilder();
        foreach (var example in examples) html.Append(ExampleHtml(example, registry, false));
        return html.ToString();
    }

    private static string ExampleHtml(Example example, OperationRegistry registry, bool operation)
    {
        var html = new StringBuilder();
        AppendExampleSummary(html, example, operation);
        AppendExampleMetadata(html, example, registry, operation);
        AppendRuntimeInputs(html, example);
        AppendExampleFormats(html, example);
        html.Append("</div><a class=\"permalink\" href=\"#").Append(example.Id).Append("\">Link to this example ↗</a></div></details>\n");
        return html.ToString();
    }

    private static void AppendExampleSummary(StringBuilder html, Example example, bool operation)
    {
        html.Append("<details class=\"example-card ").Append(operation ? "operation-card" : "recipe-card").Append("\" id=\"").Append(example.Id).Append('"');
        if (example.Id == "getting-started" || example.Id == "custom-square") html.Append(" open");
        if (operation)
        {
            var call = (OperationExpression)example.Formula.Root;
            html.Append(" data-operation=\"").Append(Escape(call.Namespace + "." + call.Operation)).Append("\" data-category=\"").Append(call.Namespace)
                .Append("\" data-search=\"").Append(Escape(example.Title + " " + example.Description + " " + example.Signature + " " + example.Returns + " " + example.Notes)).Append('"');
        }
        html.Append("><summary><span class=\"summary-main\"><span class=\"example-title\">").Append(Escape(example.Title))
            .Append("</span><span class=\"example-description\">").Append(Escape(example.Description)).Append("</span></span><span class=\"result-badge\" aria-label=\"Expected example result\">")
            .Append(Escape(example.Expected.ToString())).Append("<span>").Append(CodeExamples.TypeName(example.Expected.Type)).Append("</span></span></summary>");
    }

    private static void AppendExampleMetadata(StringBuilder html, Example example, OperationRegistry registry, bool operation)
    {
        html.Append("<div class=\"example-body\"><div class=\"example-meta\"><p><strong>Expression</strong><code>").Append(Escape(example.Signature)).Append("</code></p><p><strong>Returns</strong>")
            .Append(Escape(example.Returns)).Append("</p>");
        if (operation)
        {
            var call = (OperationExpression)example.Formula.Root;
            var definition = registry.Resolve(call.Namespace, call.Operation);
            string arity = definition.MinOperands == definition.MaxOperands ? definition.MinOperands.ToString(CultureInfo.InvariantCulture)
                : definition.MaxOperands == int.MaxValue ? definition.MinOperands + " or more" : definition.MinOperands + "–" + definition.MaxOperands;
            html.Append("<p><strong>Operands</strong>").Append(arity).Append("</p>");
        }
        html.Append("</div><p class=\"behavior-note\">").Append(Escape(example.Notes)).Append("</p>");
    }

    private static void AppendRuntimeInputs(StringBuilder html, Example example)
    {
        if (example.Parameters.Count == 0) return;
        html.Append("<p class=\"parameter-values\"><strong>Runtime inputs:</strong> ");
        for (int i = 0; i < example.Parameters.Count; i++)
        {
            if (i > 0) html.Append("; ");
            html.Append("<code>").Append(Escape(example.Parameters[i].Name)).Append(" = ").Append(Escape(CodeExamples.Literal(example.Parameters[i].Value))).Append("</code>");
        }
        html.Append(". Assign these separately when loading a serialized formula.</p>");
    }

    private static void AppendExampleFormats(StringBuilder html, Example example)
    {
        html.Append("<div class=\"example-tabs\" data-example-tabs><div class=\"format-tabs js-only\" aria-label=\"Example formats\">");
        for (int i = 0; i < Languages.Length; i++)
            html.Append("<button type=\"button\" data-tab=\"").Append(Languages[i]).Append("\" id=\"").Append(example.Id).Append("-tab-").Append(Languages[i]).Append("\">").Append(Labels[i]).Append("</button>");
        html.Append("</div>");
        for (int i = 0; i < Languages.Length; i++)
        {
            html.Append("<section class=\"code-panel\" data-panel=\"").Append(Languages[i]).Append("\" id=\"").Append(example.Id).Append("-panel-").Append(Languages[i])
                .Append("\" aria-label=\"").Append(Labels[i]).Append(" example\">");
            html.Append(CodeBlock(i == 0 ? example.Code : example.Documents[i - 1], Languages[i], example.Id + "." + Extensions[i]));
            html.Append("</section>");
        }
    }

    private static string CodeBlock(string code, string language, string filename) => "<div class=\"code-block\" data-filename=\"" + Escape(filename)
        + "\"><div class=\"code-toolbar\"><span>" + Escape(filename) + "</span><span class=\"code-actions js-only\"><button type=\"button\" data-copy>Copy</button><button type=\"button\" data-download>Download</button></span></div><pre tabindex=\"0\"><code class=\"language-"
        + language + "\">" + Escape(code.TrimEnd()) + "</code></pre></div>";
    private static string Escape(string value) => WebUtility.HtmlEncode(value);

    private static void WriteArchive(string path, Dictionary<string, string> files)
    {
        using var stream = File.Create(path);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var pair in files)
        {
            var entry = archive.CreateEntry(pair.Key, CompressionLevel.Optimal);
            entry.LastWriteTime = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
            using var writer = new StreamWriter(entry.Open(), Utf8);
            writer.Write(CodeExamples.Normalize(pair.Value));
        }
    }
    private static void CheckArchive(string path, Dictionary<string, string> files)
    {
        if (!File.Exists(path)) throw new InvalidOperationException("Documentation example archive is missing.");
        using var archive = ZipFile.OpenRead(path);
        if (archive.Entries.Count != files.Count) throw new InvalidOperationException("Documentation example archive is stale.");
        foreach (var pair in files)
        {
            var entry = archive.GetEntry(pair.Key) ?? throw new InvalidOperationException("Archive is missing " + pair.Key);
            using var reader = new StreamReader(entry.Open(), Utf8);
            if (CodeExamples.Normalize(reader.ReadToEnd()) != CodeExamples.Normalize(pair.Value))
                throw new InvalidOperationException("Archive example is stale: " + pair.Key);
        }
    }

    private static void WriteValidationProject(string root, List<Example> examples, Dictionary<string, string> snippets)
    {
        string folder = Path.Combine(root, "artifacts/documentation-validation");
        Directory.CreateDirectory(folder);
        var code = new StringBuilder();
        AppendValidationEntryPoint(code, examples, snippets);
        AppendValidationExamples(code, examples);
        AppendValidationGuides(code, snippets);
        AppendResultVerifier(code);
        File.WriteAllText(Path.Combine(folder, "Program.cs"), code.ToString(), Utf8);
        File.WriteAllText(Path.Combine(folder, "PrefixedJsonFormulaSerializer.cs"), snippets["format-class"], Utf8);
        File.WriteAllText(Path.Combine(folder, "DocumentationExamples.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework></PropertyGroup><ItemGroup><ProjectReference Include=\"../../src/FormulaBuilder/FormulaBuilder.csproj\" /></ItemGroup></Project>", Utf8);
    }

    private static void AppendValidationEntryPoint(StringBuilder code, List<Example> examples, Dictionary<string, string> snippets)
    {
        code.Append("using System;\nusing System.IO;\nusing FormulaBuilder;\nusing FormulaBuilder.Serialization;\ninternal static class DocumentationExamples\n{\n    private static void Main()\n    {\n        var output = Console.Out;\n        Console.SetOut(TextWriter.Null);\n        try\n        {\n");
        for (int i = 0; i < examples.Count; i++) code.Append("            Example").Append(i).AppendLine("();");
        int snippetIndex = 0;
        foreach (var pair in snippets)
        {
            if (pair.Key == "format-class") continue;
            code.Append("            Guide").Append(snippetIndex++).AppendLine("();");
        }
        code.Append("        }\n        finally { Console.SetOut(output); }\n        Console.WriteLine(\"Compiled and executed ").Append(examples.Count).Append(" C# formula examples and ").Append(snippetIndex).AppendLine(" guide snippets.\");\n    }");
    }

    private static void AppendValidationExamples(StringBuilder code, List<Example> examples)
    {
        for (int i = 0; i < examples.Count; i++)
        {
            code.Append("    private static void Example").Append(i).Append("()\n    {\n").Append(CodeExamples.Body(examples[i].Code));
            code.Append("Verify(result, FormulaValue.From(").Append(CodeExamples.Literal(examples[i].Expected)).Append("), ").Append(CodeExamples.Quote(examples[i].Id)).AppendLine(");\n    }");
        }
    }

    private static void AppendValidationGuides(StringBuilder code, Dictionary<string, string> snippets)
    {
        int snippetIndex = 0;
        foreach (var pair in snippets)
        {
            if (pair.Key == "format-class") continue;
            code.Append("    private static void Guide").Append(snippetIndex++).Append("()\n    {\n").Append(CodeExamples.Body(pair.Value)).AppendLine("    }");
        }
    }

    private static void AppendResultVerifier(StringBuilder code)
    {
        code.AppendLine(@"    private static void Verify(FormulaValue actual, FormulaValue expected, string name)
    {
        if (actual.Type != expected.Type) throw new Exception(name + "": wrong type."");
        if (actual.Type is FormulaType.Single or FormulaType.Double)
        {
            double tolerance = (actual.Type == FormulaType.Single ? 1e-6 : 1e-12) * Math.Max(1, Math.Abs(expected.AsDouble()));
            if (Math.Abs(actual.AsDouble() - expected.AsDouble()) > tolerance) throw new Exception(name + "": wrong value."");
        }
        else if (actual != expected) throw new Exception(name + "": wrong value."");
    }
}");
    }
}
