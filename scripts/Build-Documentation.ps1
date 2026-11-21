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
