param(
    [double]$MinimumLineCoverage = 95,
    [double]$MinimumBranchCoverage = 85
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$runDirectory = Join-Path $projectRoot ('artifacts/coverage/' + [Guid]::NewGuid().ToString('N'))
Push-Location -LiteralPath $projectRoot
try {
    & dotnet test tests/FormulaBuilder.Tests/FormulaBuilder.Tests.csproj -c Release --collect 'XPlat Code Coverage' --settings coverage.runsettings --results-directory $runDirectory --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Unit tests failed.' }
    $reports = @(Get-ChildItem -LiteralPath $runDirectory -Filter coverage.cobertura.xml -Recurse)
    if ($reports.Count -ne 2) { throw 'Expected a coverage report for each target (.NET 6 and .NET 8).' }
    foreach ($report in $reports) {
        [xml]$coverageDocument = Get-Content -LiteralPath $report.FullName -Raw
        $lineCoverage = [double]::Parse($coverageDocument.coverage.'line-rate', [Globalization.CultureInfo]::InvariantCulture) * 100
        $branchCoverage = [double]::Parse($coverageDocument.coverage.'branch-rate', [Globalization.CultureInfo]::InvariantCulture) * 100
        Write-Host ('Coverage: {0:F2}% lines, {1:F2}% branches ({2})' -f $lineCoverage, $branchCoverage, $report.FullName)
        if ($lineCoverage -lt $MinimumLineCoverage -or $branchCoverage -lt $MinimumBranchCoverage) { throw 'Coverage threshold not met.' }
    }
}
finally { Pop-Location }
