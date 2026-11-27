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

/// <summary>A named, fixed-arity operation implemented by an expression body.</summary>
public sealed class FormulaOperationDefinition
{
    public string Namespace { get; }
    public string Name { get; }
    public IReadOnlyList<ParameterExpression> Parameters { get; }
    public Formula Body { get; }
    public ReturnSettings? DefaultReturnSettings { get; }

    public FormulaOperationDefinition(string @namespace, string name, Formula body,
        ParameterExpression[] parameters, ReturnSettings? defaultReturnSettings = null)
    {
        if (string.IsNullOrWhiteSpace(@namespace) || string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Namespace and operation name are required.");
        Body = body ?? throw new ArgumentNullException(nameof(body));
        if (parameters == null) throw new ArgumentNullException(nameof(parameters));
        var copy = new ParameterExpression[parameters.Length];
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < copy.Length; i++)
        {
            var parameter = parameters[i] ?? throw new ArgumentException("Null parameter.", nameof(parameters));
            if (!names.Add(parameter.Name)) throw new ArgumentException($"Duplicate parameter '{parameter.Name}'.");
            copy[i] = parameter;
        }
        Namespace = @namespace;
        Name = name;
        Parameters = Array.AsReadOnly(copy);
        DefaultReturnSettings = defaultReturnSettings;
    }
}
