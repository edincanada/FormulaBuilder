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

[CmdletBinding()]
param(
    [string]$RuntimeIdentifier,
    [string]$JavaHome = $env:JAVA_HOME,
    [string]$Python = 'python',
    [ValidateRange(1, 1000)][int]$Repetitions = 8,
    [string]$ResultsDirectory = 'artifacts/native-interop',
    [string]$LibraryPath = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$platform = if ($IsWindows) { 'win' } elseif ($IsMacOS) { 'osx' } else { 'linux' }
$architecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant()
$hostRid = "$platform-$architecture"
if (!$RuntimeIdentifier) { $RuntimeIdentifier = $hostRid }
if ($RuntimeIdentifier -notin 'win-x64', 'win-arm64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64') {
    throw "Unsupported native interop RID: $RuntimeIdentifier"
}
if ($RuntimeIdentifier -ne $hostRid) { throw "Run $RuntimeIdentifier on its matching OS/architecture (current host: $hostRid)." }
$extension = if ($IsWindows) { '.dll' } elseif ($IsMacOS) { '.dylib' } else { '.so' }
$java = if ($JavaHome) { Join-Path $JavaHome 'bin/java' } else { 'java' }
$javac = if ($JavaHome) { Join-Path $JavaHome 'bin/javac' } else { 'javac' }
if (![IO.Path]::IsPathRooted($ResultsDirectory)) { $ResultsDirectory = Join-Path $root $ResultsDirectory }
$ResultsDirectory = [IO.Path]::GetFullPath($ResultsDirectory)
$nativeDirectory = Join-Path $ResultsDirectory $RuntimeIdentifier
$classes = Join-Path $nativeDirectory 'java'
$library = if ($LibraryPath) { [IO.Path]::GetFullPath($LibraryPath, $root) } else { Join-Path $nativeDirectory "FormulaBuilder.Native$extension" }
$smoke = Join-Path $root 'samples/smoke'
New-Item -ItemType Directory -Force -Path $classes | Out-Null

Push-Location $root
try {
    & dotnet run --project samples/FormulaBuilder.SmokeFixtures -c Release -- (Join-Path $smoke 'fixtures') --check
    if ($LASTEXITCODE -ne 0) { throw 'Smoke fixtures are stale.' }
    if (!$LibraryPath) {
        & dotnet publish src/FormulaBuilder.Native -c Release -r $RuntimeIdentifier -p:PublishAot=true -o $nativeDirectory
        if ($LASTEXITCODE -ne 0) { throw 'Native library publication failed.' }
    }
    & $Python -B scripts/test_native_smoke.py --library $library
    if ($LASTEXITCODE -ne 0) { throw 'Native ABI or output validator regression checks failed.' }
    & $javac --release 22 -d $classes samples/java/FormulaExample.java samples/java/FormulaSmoke.java
    if ($LASTEXITCODE -ne 0) { throw 'Java compilation failed.' }
    & $java --enable-native-access=ALL-UNNAMED -cp $classes FormulaExample $library
    if ($LASTEXITCODE -ne 0) { throw 'Java lifetime/error example failed.' }
    $javaOutput = Join-Path $nativeDirectory 'java-results.jsonl'
    & $java --enable-native-access=ALL-UNNAMED -cp $classes FormulaSmoke $library $smoke $Repetitions > $javaOutput
    if ($LASTEXITCODE -ne 0) { throw 'Parallel Java smoke runner failed.' }
    & $Python -B scripts/validate_native_smoke.py $javaOutput --language java --smoke-directory $smoke --repetitions $Repetitions
    if ($LASTEXITCODE -ne 0) { throw 'Java stdout validation failed.' }
    $pythonOutput = Join-Path $nativeDirectory 'python-results.jsonl'
    & $Python -B samples/python/formula_smoke.py $library $smoke $Repetitions > $pythonOutput
    if ($LASTEXITCODE -ne 0) { throw 'Parallel Python smoke runner failed.' }
    & $Python -B scripts/validate_native_smoke.py $pythonOutput --language python --smoke-directory $smoke --repetitions $Repetitions
    if ($LASTEXITCODE -ne 0) { throw 'Python stdout validation failed.' }
    Write-Host "Native interop smoke tests passed for $RuntimeIdentifier. Stdout saved in $nativeDirectory."
}
finally { Pop-Location }
