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
    [Parameter(Mandatory)][string]$Version,
    [string]$RuntimeIdentifier,
    [string]$OutputDirectory = 'artifacts/distribution',
    [string]$JavaHome = $env:JAVA_HOME
)
. "$PSScriptRoot/Distribution.Common.ps1"
Assert-DistributionVersion $Version
$root = Split-Path -Parent $PSScriptRoot
if (!$RuntimeIdentifier) { $RuntimeIdentifier = Get-DistributionRid }
if ($RuntimeIdentifier -notin 'win-x64','win-arm64','linux-x64','linux-arm64','osx-x64','osx-arm64' -or $RuntimeIdentifier -ne (Get-DistributionRid)) { throw 'Build on a matching supported desktop OS/architecture.' }
$output = [IO.Path]::GetFullPath($OutputDirectory, $root)
$work = Join-Path $output "work/$RuntimeIdentifier-$([Guid]::NewGuid().ToString('N'))"
$stage = Join-Path $work 'sdk'
$native = Join-Path $work 'native'
New-Item -ItemType Directory -Force "$stage/lib" | Out-Null
Copy-DistributionSources $root $stage
# Stamp only the staged crate. Checked-in development metadata remains unchanged.
$toml = "$stage/bindings/rust/Cargo.toml"
(Get-Content -LiteralPath $toml -Raw).Replace('version = "0.1.0"', "version = `"$Version`"") | Set-Content -LiteralPath $toml -NoNewline
Invoke-Tool dotnet 'publish' "$root/src/FormulaBuilder.Native" '-c' 'Release' '-r' $RuntimeIdentifier '-p:PublishAot=true' "-p:Version=$Version" '-o' $native
$library = "FormulaBuilder.Native$(Get-NativeExtension)"
Copy-Item -LiteralPath "$native/$library" -Destination "$stage/lib"
# Exercise the exact binary being packaged, using the established ABI/Java/Python suite.
& "$PSScriptRoot/Test-NativeInterop.ps1" -RuntimeIdentifier $RuntimeIdentifier -JavaHome $JavaHome -LibraryPath "$native/$library" -ResultsDirectory "$work/interop"
$javac = if ($JavaHome) { Join-Path $JavaHome 'bin/javac' } else { 'javac' }
$jar = if ($JavaHome) { Join-Path $JavaHome 'bin/jar' } else { 'jar' }
Invoke-Tool $javac '--release' '22' '-d' "$work/classes" "$stage/bindings/java/src/io/formulabuilder/FormulaBuilder.java" "$stage/bindings/java/src/module-info.java"
Invoke-Tool $jar '--create' '--file' "$stage/lib/formulabuilder-$Version.jar" '--module-version' $Version '-C' "$work/classes" '.'
$commit = & git -C $root rev-parse HEAD
if ($LASTEXITCODE -ne 0) { throw 'Cannot determine source commit.' }
$requirements = if ($IsWindows) { 'Windows; matching architecture' } elseif ($IsMacOS) { 'macOS 15+; matching architecture' } else { $(if ($RuntimeIdentifier -eq 'linux-arm64') { 'glibc 2.39+; libstdc++; zlib; matching architecture (not Alpine/musl)' } else { 'glibc 2.35+; libstdc++; zlib; matching architecture (not Alpine/musl)' }) }
@{ version = $Version; commit = $commit; abiVersion = 1; rid = $RuntimeIdentifier; library = "lib/$library"; requirements = $requirements; sha256 = (Get-FileHash "$stage/lib/$library" -Algorithm SHA256).Hash.ToLowerInvariant() } | ConvertTo-Json | Set-Content "$stage/manifest.json"
$extension = if ($IsWindows) { 'zip' } else { 'tar.gz' }
$archive = Join-Path $output "FormulaBuilder-$Version-$RuntimeIdentifier.$extension"
New-DistributionArchive $stage $archive
& "$PSScriptRoot/Test-Distribution.ps1" -PackagePath $archive -JavaHome $JavaHome
Write-Host "Validated distribution: $archive"
