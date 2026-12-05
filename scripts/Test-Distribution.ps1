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
param([Parameter(Mandatory)][string]$PackagePath, [string]$JavaHome = $env:JAVA_HOME)
. "$PSScriptRoot/Distribution.Common.ps1"
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root "artifacts/distribution-tests/$([Guid]::NewGuid().ToString('N'))"
$sdk = Join-Path $work 'sdk'
Expand-DistributionArchive ([IO.Path]::GetFullPath($PackagePath)) $sdk
$manifest = Get-Content "$sdk/manifest.json" -Raw | ConvertFrom-Json
if ($manifest.rid -ne (Get-DistributionRid) -or $manifest.abiVersion -ne 1) { throw 'SDK platform/ABI mismatch.' }
$library = Join-Path $sdk $manifest.library
if ((Get-FileHash $library -Algorithm SHA256).Hash.ToLowerInvariant() -ne $manifest.sha256) { throw 'Native binary hash mismatch.' }
$fixture = "$sdk/tests/distribution/identity.json"
$cmakeArgs = @()
if ($IsWindows) { $cmakeArgs = @('-A', $(if ((Get-DistributionRid) -eq 'win-arm64') { 'ARM64' } else { 'x64' })) }
Invoke-Tool cmake @cmakeArgs '-S' "$sdk/tests/distribution/cpp" '-B' "$work/cpp"
Invoke-Tool cmake '--build' "$work/cpp" '--config' 'Release'
$cpp = if ($IsWindows) { "$work/cpp/Release/consumer.exe" } else { "$work/cpp/consumer" }
Invoke-Tool $cpp $library $fixture
$embeddedCpp = if ($IsWindows) { "$work/cpp/Release/embedded_consumer.exe" } else { "$work/cpp/embedded_consumer" }
Invoke-Tool $embeddedCpp $library $fixture
# Cargo package validates the binding as a distributable crate, not only as loose source.
Invoke-Tool cargo 'package' '--manifest-path' "$sdk/bindings/rust/Cargo.toml" '--allow-dirty' '--no-verify' '--target-dir' "$work/crate"
$crateSource = "$work/crate-source"
New-Item -ItemType Directory -Force $crateSource | Out-Null
Invoke-Tool tar '-xzf' "$work/crate/package/formulabuilder-$($manifest.version).crate" '-C' $crateSource
$consumerManifest = "$sdk/tests/distribution/rust/Cargo.toml"
$cratePath = "$crateSource/formulabuilder-$($manifest.version)".Replace('\', '/')
(Get-Content -LiteralPath $consumerManifest -Raw).Replace('../../../bindings/rust', $cratePath) | Set-Content -LiteralPath $consumerManifest -NoNewline
Invoke-Tool cargo 'run' '--manifest-path' "$sdk/tests/distribution/rust/Cargo.toml" '--release' '--target-dir' "$work/rust" '--' $library $fixture
$javac = if ($JavaHome) { Join-Path $JavaHome 'bin/javac' } else { 'javac' }
$java = if ($JavaHome) { Join-Path $JavaHome 'bin/java' } else { 'java' }
$jar = "$sdk/lib/formulabuilder-$($manifest.version).jar"
Invoke-Tool $javac '--release' '22' '-cp' $jar '-d' "$work/java" "$sdk/tests/distribution/java/Consumer.java"
$separator = [IO.Path]::PathSeparator
Invoke-Tool $java '--enable-native-access=ALL-UNNAMED' '-cp' "$jar$separator$work/java" 'Consumer' $library $fixture
# Pack and restore through NuGet, then publish for this RID to verify native asset selection.
$assets = "$work/assets/$($manifest.rid)/native"
New-Item -ItemType Directory -Force $assets | Out-Null
Copy-Item -LiteralPath $library -Destination $assets
$feed = "$work/feed"
Invoke-Tool dotnet 'pack' "$sdk/bindings/csharp/FormulaBuilder.NativeInterop.csproj" '-c' 'Release' "-p:Version=$($manifest.version)" "-p:NativeAssetsDirectory=$work/assets" '-o' $feed
$project = "$sdk/tests/distribution/csharp/Consumer.csproj"
New-DistributionNuGetConfig "$work/NuGet.Config" $feed
Invoke-Tool dotnet 'restore' $project '-r' $manifest.rid "-p:BindingPackageVersion=$($manifest.version)" '--packages' "$work/packages" '--configfile' "$work/NuGet.Config"
Invoke-Tool dotnet 'publish' $project '-c' 'Release' '-r' $manifest.rid '--self-contained' 'false' "-p:BindingPackageVersion=$($manifest.version)" "-p:RestorePackagesPath=$work/packages" '--no-restore' '-o' "$work/csharp"
Invoke-Tool dotnet "$work/csharp/Consumer.dll" $fixture
Write-Host "All packaged language consumers passed: $($manifest.rid)"
