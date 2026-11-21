<#
Copyright 2026 Ed Arvelaez

Licensed under the Apache License, Version 2.0 (the "License");
you may not use this file except in compliance with the License.
You may obtain a copy of the License at

    http://www.apache.org/licenses/LICENSE-2.0

Unless required by applicable law or agreed to in writing, software
distributed under the License is distributed on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
See the License for the specific language governing permissions and
limitations under the License.
#>

$ErrorActionPreference = 'Stop'
$sourceRoot = Join-Path (Split-Path -Parent $PSScriptRoot) 'src/FormulaBuilder'
$forbidden = '\bSystem\.Linq\b|System\.Reflection|\btypeof\s*\(|\bGetType\s*\(|\bActivator\s*\.|\bdynamic\b|\bJsonSerializer\s*\.|\bXmlSerializer\b|\bExpression\s*\.\s*Compile\b'
$files = @(Get-ChildItem -LiteralPath $sourceRoot -Filter '*.cs' -Recurse | Where-Object { $_.FullName -notmatch '[\\/](obj|bin)[\\/]' })
foreach ($file in $files) {
    # Ignore whole-line documentation/comments. This is a regression tripwire, not a semantic analyzer.
    $lines = Get-Content -LiteralPath $file.FullName
    for ($i = 0; $i -lt $lines.Length; $i++) {
        if ($lines[$i].TrimStart().StartsWith('//')) { continue }
        if ($lines[$i] -match $forbidden) { throw ('Forbidden runtime API in {0}:{1}' -f $file.FullName, ($i + 1)) }
    }
}
Write-Host 'Runtime source check passed (no LINQ or reflective/dynamic APIs).'
