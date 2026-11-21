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
