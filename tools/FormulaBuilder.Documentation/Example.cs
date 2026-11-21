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
using FormulaBuilder;

namespace FormulaBuilder.Documentation;

internal sealed class Example
{
    internal string Id { get; }
    internal string Title { get; }
    internal string Description { get; }
    internal string Signature { get; }
    internal string Returns { get; }
    internal string Notes { get; }
    internal Formula Formula { get; }
    internal FormulaValue Expected { get; }
    internal List<(string Name, FormulaValue Value)> Parameters { get; } = new();
    internal string RegistrySetup { get; set; } = "";
    internal Action<OperationRegistry>? ConfigureRegistry { get; set; }
    internal string Code { get; set; } = "";
    internal string[] Documents { get; } = new string[3];

    internal Example(string id, string title, string description, string signature, string returns, string notes, Expression expression, FormulaValue expected)
    {
        Id = id; Title = title; Description = description; Signature = signature; Returns = returns;
        Notes = notes; Formula = new Formula(expression); Expected = expected;
    }

    internal Example Bind(string name, FormulaValue value) { Parameters.Add((name, value)); return this; }

    internal static void AssertResult(FormulaValue actual, FormulaValue expected, string label)
    {
        if (actual.Type != expected.Type) throw new InvalidOperationException(label + ": wrong result type.");
        if (actual.Type is FormulaType.Single or FormulaType.Double)
        {
            double tolerance = (actual.Type == FormulaType.Single ? 1e-6 : 1e-12) * Math.Max(1, Math.Abs(expected.AsDouble()));
            if (Math.Abs(actual.AsDouble() - expected.AsDouble()) > tolerance)
                throw new InvalidOperationException(label + ": unexpected result " + actual + "; expected " + expected);
        }
        else if (actual != expected) throw new InvalidOperationException(label + ": unexpected result " + actual + "; expected " + expected);
    }
}
