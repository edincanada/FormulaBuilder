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

param(
    [double]$MinimumLineCoverage = 95,
    [double]$MinimumBranchCoverage = 85,
    [string]$ResultsDirectory = ''
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$runDirectory = if ($ResultsDirectory) { [IO.Path]::GetFullPath($ResultsDirectory, $projectRoot) }
    else { Join-Path $projectRoot ('artifacts/coverage/' + [Guid]::NewGuid().ToString('N')) }
Push-Location -LiteralPath $projectRoot
try {
    & dotnet test tests/FormulaBuilder.Tests/FormulaBuilder.Tests.csproj -c Release --collect 'XPlat Code Coverage' --settings coverage.runsettings --logger trx --results-directory $runDirectory --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Unit tests failed.' }
    # TRX logging also copies attachments into deeper In/ folders; use the original collector reports.
    $reports = @(Get-ChildItem -LiteralPath $runDirectory -Directory | ForEach-Object {
        Get-ChildItem -LiteralPath $_.FullName -Filter coverage.cobertura.xml -File
    })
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
