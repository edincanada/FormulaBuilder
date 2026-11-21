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

param([switch]$Check)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $projectRoot
try {
    $generatorArguments = @('run', '--project', 'tools/FormulaBuilder.Documentation', '-c', 'Release')
    if ($Check) { $generatorArguments += @('--', '--check') }
    & dotnet @generatorArguments
    if ($LASTEXITCODE -ne 0) { throw 'Documentation generation or validation failed.' }
    & dotnet run --project artifacts/documentation-validation/DocumentationExamples.csproj -c Release
    if ($LASTEXITCODE -ne 0) { throw 'A documented C# example failed to compile or execute.' }
}
finally { Pop-Location }
