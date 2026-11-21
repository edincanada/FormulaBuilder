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
    [Parameter(Mandatory)][string]$CoveragePath,
    [Parameter(Mandatory)][string]$NativeResultsPath,
    [Parameter(Mandatory)][string]$ManagedResultsDirectory,
    [Parameter(Mandatory)][string]$SummaryPath,
    [string]$RuntimeIdentifier = 'native',
    [ValidateRange(0, 100)][double]$MinimumLineCoverage = 95,
    [ValidateRange(0, 100)][double]$MinimumBranchCoverage = 85
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Get-MethodCounts($Tests, [bool]$Managed) {
    $counts = @{}
    foreach ($test in $Tests) {
        $name = if ($Managed) { $test.TestMethod.className + '.' + $test.TestMethod.name }
            else { $test.GetAttribute('type') + '.' + $test.GetAttribute('method') }
        if (-not $counts.ContainsKey($name)) { $counts[$name] = 0 }
        $counts[$name]++
    }
    return $counts
}

function Assert-TestParity($NativeResults, [string]$ManagedDirectory) {
    $nativeTests = @($NativeResults.SelectNodes('/assemblies/assembly/collection/test'))
    $assemblies = @($NativeResults.SelectNodes('/assemblies/assembly'))
    if ($assemblies.Count -ne 1 -or $nativeTests.Count -eq 0) { throw 'Native test results are missing or empty.' }
    $assembly = $assemblies[0]
    if ([int]$assembly.GetAttribute('total') -ne $nativeTests.Count -or
        [int]$assembly.GetAttribute('passed') -ne $nativeTests.Count -or
        [int]$assembly.GetAttribute('errors') -ne 0 -or
        @($nativeTests | Where-Object { $_.GetAttribute('result') -ne 'Pass' }).Count -gt 0) {
        throw 'Every native test must run and pass, with no skipped tests or runner errors.'
    }
    $nativeCounts = Get-MethodCounts $nativeTests $false
    $reports = @(Get-ChildItem -LiteralPath $ManagedDirectory -Filter '*.trx' -File -Recurse)
    if ($reports.Count -ne 2) { throw 'Expected managed test results for both .NET 6 and .NET 8.' }
    foreach ($report in $reports) {
        [xml]$managed = Get-Content -LiteralPath $report.FullName -Raw
        $counters = $managed.TestRun.ResultSummary.Counters
        if ([int]$counters.total -ne $nativeTests.Count -or [int]$counters.passed -ne $nativeTests.Count) {
            throw "Managed/native test counts or pass counts differ: $($report.Name)"
        }
        $managedCounts = Get-MethodCounts @($managed.TestRun.TestDefinitions.UnitTest) $true
        if ($managedCounts.Count -ne $nativeCounts.Count) { throw 'Managed/native test methods differ.' }
        foreach ($name in $managedCounts.Keys) {
            if (-not $nativeCounts.ContainsKey($name) -or $nativeCounts[$name] -ne $managedCounts[$name]) {
                throw "Managed/native cases differ for $name"
            }
        }
    }
    return $nativeTests.Count
}

function Assert-LibraryScope($Coverage) {
    $packages = @($Coverage.SelectNodes('/coverage/packages/package'))
    if ($packages.Count -ne 1 -or $packages[0].GetAttribute('name') -ne 'FormulaBuilder') {
        throw 'Native coverage must contain exactly the FormulaBuilder library, excluding test code.'
    }
    $filenames = @($Coverage.SelectNodes('//class') | ForEach-Object { $_.GetAttribute('filename').Replace('\', '/') })
    $sourceRoot = Join-Path (Split-Path -Parent $PSScriptRoot) 'src/FormulaBuilder'
    foreach ($source in Get-ChildItem -LiteralPath $sourceRoot -Filter '*.cs' -File -Recurse) {
        if ($source.FullName -match '[\\/](obj|bin)[\\/]') { continue }
        $relative = 'src/FormulaBuilder/' + [IO.Path]::GetRelativePath($sourceRoot, $source.FullName).Replace('\', '/')
        if (@($filenames | Where-Object { $_ -eq $relative -or $_.EndsWith('/' + $relative, [StringComparison]::OrdinalIgnoreCase) }).Count -eq 0) {
            throw "Native coverage omits a library source file: $relative"
        }
    }
}

[xml]$coverage = Get-Content -LiteralPath $CoveragePath -Raw
[xml]$nativeResults = Get-Content -LiteralPath $NativeResultsPath -Raw
$testCount = Assert-TestParity $nativeResults $ManagedResultsDirectory
Assert-LibraryScope $coverage
$root = $coverage.DocumentElement
$linesValid = [long]$root.GetAttribute('lines-valid')
$linesCovered = [long]$root.GetAttribute('lines-covered')
if ($linesValid -le 0 -or $linesCovered -lt 0 -or $linesCovered -gt $linesValid) { throw 'Native line coverage is empty or invalid.' }
$lineCoverage = 100.0 * $linesCovered / $linesValid
$branchesValid = [long]$root.GetAttribute('branches-valid')
$branchesCovered = [long]$root.GetAttribute('branches-covered')
if ($branchesValid -lt 0 -or $branchesCovered -lt 0 -or $branchesCovered -gt $branchesValid) { throw 'Native branch coverage is invalid.' }
$branchCoverage = if ($branchesValid -gt 0) { 100.0 * $branchesCovered / $branchesValid } else { $null }
$branchText = if ($null -ne $branchCoverage) { '{0:F2}% ({1}/{2})' -f $branchCoverage, $branchesCovered, $branchesValid }
    else { 'Unavailable: collector emitted no branch data; managed branch coverage remains enforced.' }
$summary = @"
### Native AOT coverage ($RuntimeIdentifier)

| Check | Result |
| --- | --- |
| Native tests | $testCount passed; case counts per method match both managed targets |
| Library lines | $('{0:F2}%' -f $lineCoverage) ($linesCovered/$linesValid); minimum $MinimumLineCoverage% |
| Native branches | $branchText |

Native and managed coverage use different collectors. Their coverable line totals can differ.
The HTML report and Cobertura XML are available in this job's coverage artifact.
"@
[IO.File]::WriteAllText([IO.Path]::GetFullPath($SummaryPath), $summary + "`n")
Write-Host $summary
if ($lineCoverage -lt $MinimumLineCoverage) { throw 'Native line coverage threshold not met.' }
if ($null -ne $branchCoverage -and $branchCoverage -lt $MinimumBranchCoverage) { throw 'Native branch coverage threshold not met.' }
