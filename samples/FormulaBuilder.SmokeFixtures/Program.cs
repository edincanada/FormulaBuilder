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
using System.IO;
using FormulaBuilder;
using FormulaBuilder.Serialization;

// Use the real library writers, so fixtures exercise the supported collection schema.
internal static class Program
{
    private static ParameterExpression P(string name) => new(name, FormulaType.Double);
    private static ConstantExpression C(double value) => new(FormulaValue.From(value));
    private static OperationExpression A(string name, params Expression[] args) => new("arithmetic", name, args);
    private static OperationExpression Call(string ns, string name, params Expression[] args) => new(ns, name, args);
    private static FormulaOperationDefinition Define(string ns, string name, Expression body, params string[] names)
    {
        var parameters = new ParameterExpression[names.Length];
        for (int i = 0; i < names.Length; i++) parameters[i] = P(names[i]);
        return new(ns, name, new Formula(body), parameters);
    }

    private static FormulaOperationDefinition Determinant(int size)
    {
        var names = new string[size * size];
        for (int row = 1; row <= size; row++)
            for (int col = 1; col <= size; col++) names[(row - 1) * size + col - 1] = $"m{row}{col}";
        Expression? sum = null;
        for (int col = 1; col <= size; col++)
        {
            Expression minor;
            if (size == 2) minor = P($"m2{3 - col}");
            else
            {
                var args = new Expression[(size - 1) * (size - 1)];
                int index = 0;
                for (int row = 2; row <= size; row++)
                    for (int other = 1; other <= size; other++)
                        if (other != col) args[index++] = P($"m{row}{other}");
                minor = Call("linear", $"det{size - 1}", args);
            }
            var term = A("multiply", P($"m1{col}"), minor);
            sum = sum == null ? term : A(col % 2 == 0 ? "subtract" : "add", sum, term);
        }
        return Define("linear", $"det{size}", sum!, names);
    }

    private static Dictionary<string, FormulaOperationDefinition[]> CreateGroups()
    {
        var x = P("x");
        var a = P("a");
        var b = P("b");
        var c = P("c");
        var discriminant = A("subtract", A("multiply", b, b), A("multiply", C(4), a, c));
        Expression Root(string sign) => A("divide", A(sign, A("negate", b),
            A("sqrt", Call("algebra", "discriminant", a, b, c))), A("multiply", C(2), a));
        var z = A("divide", A("subtract", x, P("mu")), P("sigma"));
        return new()
        {
            ["algebra"] = new[]
            {
                Define("algebra", "quadratic", A("add", A("multiply", a, x, x), A("multiply", b, x), c), "a", "b", "c", "x"),
                Define("algebra", "discriminant", discriminant, "a", "b", "c")
            },
            // Dependencies deliberately live in other files; registration order must not matter.
            ["roots"] = new[]
            {
                Define("roots", "positive", Root("add"), "a", "b", "c"),
                Define("roots", "negative", Root("subtract"), "a", "b", "c")
            },
            ["minors"] = new[] { Determinant(2), Determinant(3) },
            ["matrix"] = new[] { Determinant(4) },
            ["approximation"] = new[]
            {
                Define("approximation", "newton_sqrt", A("multiply", C(0.5), A("add", x, A("divide", P("s"), x))), "s", "x"),
                Define("approximation", "sin_taylor", A("add", A("subtract", x,
                    A("divide", A("power", x, C(3)), C(6))), A("subtract",
                    A("divide", A("power", x, C(5)), C(120)), A("divide", A("power", x, C(7)), C(5040)))), "x")
            },
            ["statistics"] = new[]
            {
                Define("statistics", "gaussian", A("divide", A("exp", A("multiply", C(-0.5), z, z)),
                    A("multiply", P("sigma"), A("sqrt", A("multiply", C(2), Call("constant", "pi"))))), "x", "mu", "sigma")
            },
            ["applications"] = new[]
            {
                Define("finance", "compound", A("multiply", P("principal"), A("power", A("add", C(1),
                    A("divide", P("rate"), P("n"))), A("multiply", P("n"), P("years")))), "principal", "rate", "n", "years"),
                Define("geometry", "cosine_side", A("sqrt", A("subtract", A("add", A("multiply", a, a), A("multiply", b, b)),
                    A("multiply", C(2), a, b, Call("trigonometry", "cos", P("theta"))))), "a", "b", "theta")
            }
        };
    }

    private static int Main(string[] args)
    {
        if (args.Length is < 1 or > 2 || (args.Length == 2 && args[1] != "--check"))
            throw new ArgumentException("Usage: <fixture directory> [--check]");
        bool check = args.Length == 2;
        var groups = CreateGroups();
        foreach (string format in new[] { "json", "xml", "yaml" })
        {
            var serializer = FormulaSerializerRegistry.CreateDefault().ResolveCollection(format);
            string directory = Path.Combine(args[0], format);
            if (!check) Directory.CreateDirectory(directory);
            if (check && Directory.GetFiles(directory, "*." + format).Length != groups.Count)
                throw new InvalidOperationException("Unexpected smoke fixture inventory: " + directory);
            foreach (var group in groups)
            {
                string path = Path.Combine(directory, group.Key + "." + format);
                string document = serializer.SerializeFormulas(group.Value).Replace("\r\n", "\n").TrimEnd('\n') + "\n";
                // Check canonical serialized content, ignoring only license comments and line endings.
                if (check)
                {
                    string actual = File.ReadAllText(path).Replace("\r\n", "\n");
                    if (format == "xml" && actual.StartsWith("<!--", StringComparison.Ordinal))
                        actual = actual.Substring(actual.IndexOf("-->", StringComparison.Ordinal) + 3).TrimStart();
                    if (format == "yaml")
                    {
                        int start = 0;
                        while (start < actual.Length && actual[start] == '#')
                        {
                            int end = actual.IndexOf('\n', start);
                            start = end < 0 ? actual.Length : end + 1;
                        }
                        actual = actual.Substring(start).TrimStart();
                    }
                    if (actual != document) throw new InvalidOperationException("Stale smoke fixture: " + path);
                }
                else File.WriteAllText(path, document);
            }
        }
        Console.WriteLine($"{(check ? "Checked" : "Serialized")} {groups.Count * 3} smoke collection documents.");
        return 0;
    }
}
