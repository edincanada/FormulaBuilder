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
Set-StrictMode -Version Latest
$projectRoot = Split-Path -Parent $PSScriptRoot
$fixture = Join-Path $projectRoot ('artifacts/aot-report-checks/' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($fixture)
$coveragePath = Join-Path $fixture 'coverage.xml'
$resultsPath = Join-Path $fixture 'tests.xml'
$summaryPath = Join-Path $fixture 'summary.md'
$gate = Join-Path $PSScriptRoot 'Assert-AotResults.ps1'

function Invoke-Gate {
    & $gate -CoveragePath $coveragePath -NativeResultsPath $resultsPath -ManagedResultsDirectory $fixture -SummaryPath $summaryPath 6>$null
}

function Assert-Fails([string]$ExpectedMessage) {
    try { Invoke-Gate }
    catch {
        if ($_.Exception.Message -like $ExpectedMessage) { return }
        throw
    }
    throw "Expected coverage gate to reject: $ExpectedMessage"
}

[xml]$coverage = '<coverage lines-valid="100" lines-covered="96" branches-valid="0" branches-covered="0" branch-rate="1"><packages><package name="FormulaBuilder"><classes /></package></packages></coverage>'
$classes = $coverage.SelectSingleNode('//classes')
foreach ($source in Get-ChildItem (Join-Path $projectRoot 'src/FormulaBuilder') -Filter '*.cs' -File -Recurse) {
    if ($source.FullName -match '[\\/](obj|bin)[\\/]') { continue }
    $class = $coverage.CreateElement('class')
    $class.SetAttribute('filename', $source.FullName)
    [void]$classes.AppendChild($class)
}
$coverage.Save($coveragePath)
$nativeXml = '<assemblies><assembly total="1" passed="1" errors="0"><collection><test type="Example" method="Check" result="Pass" /></collection></assembly></assemblies>'
[IO.File]::WriteAllText($resultsPath, $nativeXml)
$managedXml = '<TestRun><ResultSummary><Counters total="1" passed="1" /></ResultSummary><TestDefinitions><UnitTest><TestMethod className="Example" name="Check" /></UnitTest></TestDefinitions></TestRun>'
foreach ($target in 'net6', 'net8') { [IO.File]::WriteAllText((Join-Path $fixture "$target.trx"), $managedXml) }

# Never report a collector's 0/0 branch placeholder as measured 100% coverage.
Invoke-Gate
if (-not ([IO.File]::ReadAllText($summaryPath).Contains('Unavailable: collector emitted no branch data'))) {
    throw 'Missing branch data must be reported as unavailable.'
}
$coverage.coverage.SetAttribute('lines-covered', '94')
$coverage.Save($coveragePath)
Assert-Fails '*Native line coverage threshold not met*'
$coverage.coverage.SetAttribute('lines-covered', '96')
$coverage.coverage.SetAttribute('branches-valid', '10')
$coverage.coverage.SetAttribute('branches-covered', '8')
$coverage.Save($coveragePath)
Assert-Fails '*Native branch coverage threshold not met*'
$coverage.coverage.SetAttribute('branches-covered', '9')
$coverage.Save($coveragePath)
Invoke-Gate
$coverage.coverage.SetAttribute('lines-valid', '0')
$coverage.Save($coveragePath)
Assert-Fails '*Native line coverage is empty or invalid*'
$coverage.coverage.SetAttribute('lines-valid', '100')
$firstClass = $classes.FirstChild
[void]$classes.RemoveChild($firstClass)
$coverage.Save($coveragePath)
Assert-Fails '*Native coverage omits a library source file*'
[void]$classes.AppendChild($firstClass)
$coverage.SelectSingleNode('//package').SetAttribute('name', 'FormulaBuilder.AotTests')
$coverage.Save($coveragePath)
Assert-Fails '*exactly the FormulaBuilder library*'
$coverage.SelectSingleNode('//package').SetAttribute('name', 'FormulaBuilder')
$coverage.Save($coveragePath)
[IO.File]::WriteAllText($resultsPath, $nativeXml.Replace('result="Pass"', 'result="Skip"'))
Assert-Fails '*Every native test must run and pass*'
[IO.File]::WriteAllText($resultsPath, $nativeXml)
[IO.File]::WriteAllText((Join-Path $fixture 'net8.trx'), $managedXml.Replace('name="Check"', 'name="Different"'))
Assert-Fails '*Managed/native cases differ*'
Write-Host 'Native coverage report regression checks passed.'
