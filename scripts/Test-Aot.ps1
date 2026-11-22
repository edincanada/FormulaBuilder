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
    [ValidateSet('win-x64', 'linux-x64')][string]$RuntimeIdentifier = $(if ($IsWindows) { 'win-x64' } else { 'linux-x64' }),
    [string]$ManagedResultsDirectory = '',
    [ValidateRange(0, 100)][double]$MinimumLineCoverage = 95,
    [ValidateRange(0, 100)][double]$MinimumBranchCoverage = 85
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$projectRoot = Split-Path -Parent $PSScriptRoot
$runDirectory = Join-Path $projectRoot ('artifacts/coverage/native-' + $RuntimeIdentifier + '/' + [Guid]::NewGuid().ToString('N'))
$binaryDirectory = Join-Path $runDirectory 'bin'
$reportDirectory = Join-Path $runDirectory 'report'
$rawCoveragePath = Join-Path $runDirectory 'raw.cobertura.xml'
$nativeResultsPath = Join-Path $runDirectory 'tests.xml'

function Invoke-Dotnet([string[]]$Arguments) {
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($Arguments[0]) failed (exit $LASTEXITCODE)." }
}

Push-Location -LiteralPath $projectRoot
try {
    if (($IsWindows -and $RuntimeIdentifier -ne 'win-x64') -or ($IsLinux -and $RuntimeIdentifier -ne 'linux-x64') -or (-not $IsWindows -and -not $IsLinux)) {
        throw 'Run Windows Native AOT tests on Windows and Linux Native AOT tests on Linux.'
    }
    if (-not $ManagedResultsDirectory) {
        $ManagedResultsDirectory = Join-Path $runDirectory 'managed'
        & (Join-Path $PSScriptRoot 'Test.ps1') -ResultsDirectory $ManagedResultsDirectory -MinimumLineCoverage $MinimumLineCoverage -MinimumBranchCoverage $MinimumBranchCoverage
    }
    $ManagedResultsDirectory = [IO.Path]::GetFullPath($ManagedResultsDirectory, $projectRoot)
    Invoke-Dotnet @('tool', 'restore')
    Invoke-Dotnet @('publish', 'tests/FormulaBuilder.AotTests/FormulaBuilder.AotTests.csproj', '-c', 'Release', '-r', $RuntimeIdentifier,
        '-p:AotMsCodeCoverageInstrumentation=true', '-o', $binaryDirectory, '--nologo')
    $executable = Join-Path $binaryDirectory $(if ($IsWindows) { 'FormulaBuilder.AotTests.exe' } else { 'FormulaBuilder.AotTests' })
    # Pass paths as arguments, and stop collector option parsing before the xUnit switches.
    $coverageArguments = @('collect', '--output', $rawCoveragePath, '--output-format', 'cobertura', '--',
        $executable, '-result-xml', $nativeResultsPath, '-failSkips')
    & dotnet tool run dotnet-coverage -- @coverageArguments
    $testExitCode = $LASTEXITCODE
    if (-not (Test-Path -LiteralPath $rawCoveragePath -PathType Leaf)) {
        throw "Native tests or coverage collection failed (exit $testExitCode); coverage report was not created: $rawCoveragePath"
    }
    # Produce reports before enforcing test/coverage gates so failed runs remain reviewable.
    Invoke-Dotnet @('tool', 'run', 'reportgenerator', '--', "-reports:$rawCoveragePath", "-targetdir:$reportDirectory",
        '-assemblyfilters:+FormulaBuilder', '-reporttypes:Html;Cobertura;MarkdownSummaryGithub;TextSummary')
    if ($testExitCode -ne 0) { throw "Native tests or coverage collection failed (exit $testExitCode)." }
    $summaryPath = Join-Path $runDirectory 'Summary.md'
    try {
        & (Join-Path $PSScriptRoot 'Assert-AotResults.ps1') -CoveragePath (Join-Path $reportDirectory 'Cobertura.xml') `
            -NativeResultsPath $nativeResultsPath -ManagedResultsDirectory $ManagedResultsDirectory `
            -SummaryPath $summaryPath -RuntimeIdentifier $RuntimeIdentifier `
            -MinimumLineCoverage $MinimumLineCoverage -MinimumBranchCoverage $MinimumBranchCoverage
    }
    finally {
        if ($env:GITHUB_STEP_SUMMARY -and (Test-Path -LiteralPath $summaryPath)) {
            Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Value ([IO.File]::ReadAllText($summaryPath))
        }
    }
}
finally { Pop-Location }
