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
    [string]$InputDirectory = 'artifacts/distribution',
    [string]$OutputDirectory = 'artifacts/release',
    [string[]]$RuntimeIdentifiers = @('win-x64','win-arm64','linux-x64','linux-arm64','osx-x64','osx-arm64','ios','android-arm64','android-x64'),
    [string]$JavaHome = $env:JAVA_HOME
)
. "$PSScriptRoot/Distribution.Common.ps1"
Assert-DistributionVersion $Version
$root = Split-Path -Parent $PSScriptRoot
$inputPath = [IO.Path]::GetFullPath($InputDirectory, $root)
$output = [IO.Path]::GetFullPath($OutputDirectory, $root)
if (Test-Path $output) { if (@(Get-ChildItem -LiteralPath $output -Force).Count) { throw 'Use an empty output directory to avoid publishing stale assets.' } }
New-Item -ItemType Directory -Force $output | Out-Null
$work = Join-Path $root "artifacts/release-work/$([Guid]::NewGuid().ToString('N'))"
$firstSdk = $null
$commit = & git -C $root rev-parse HEAD
if ($LASTEXITCODE -ne 0) { throw 'Cannot determine release commit.' }
foreach ($rid in $RuntimeIdentifiers | Where-Object { $_ -ne 'ios' -and !$_.StartsWith('android-') }) {
    if ($rid -notin 'win-x64','win-arm64','linux-x64','linux-arm64','osx-x64','osx-arm64') { throw "Unsupported RID: $rid" }
    $extension = if ($rid.StartsWith('win-')) { 'zip' } else { 'tar.gz' }
    $name = "FormulaBuilder-$Version-$rid.$extension"
    $archive = Join-Path $inputPath $name
    if (!(Test-Path -LiteralPath $archive)) { throw "Missing platform package: $name" }
    $sdk = Join-Path $work $rid
    Expand-DistributionArchive $archive $sdk
    $manifest = Get-Content "$sdk/manifest.json" -Raw | ConvertFrom-Json
    if ($manifest.version -ne $Version -or $manifest.rid -ne $rid -or $manifest.abiVersion -ne 1 -or $manifest.commit -ne $commit) { throw "Manifest mismatch: $name" }
    $library = Join-Path $sdk $manifest.library
    if ((Get-FileHash $library -Algorithm SHA256).Hash.ToLowerInvariant() -ne $manifest.sha256) { throw "Binary hash mismatch: $name" }
    $native = "$work/assets/$rid/native"
    New-Item -ItemType Directory -Force $native | Out-Null
    Copy-Item -LiteralPath $library -Destination $native
    Copy-Item -LiteralPath $archive -Destination $output
    if (!$firstSdk) { $firstSdk = $sdk }
}
if ('ios' -in $RuntimeIdentifiers) {
    $name = "FormulaBuilder-$Version-ios.tar.gz"
    $archive = Join-Path $inputPath $name
    if (!(Test-Path -LiteralPath $archive)) { throw "Missing iOS package: $name" }
    $sdk = Join-Path $work 'ios'
    Expand-DistributionArchive $archive $sdk
    $manifest = Get-Content "$sdk/manifest.json" -Raw | ConvertFrom-Json
    if ($manifest.version -ne $Version -or $manifest.rid -ne 'ios' -or $manifest.abiVersion -ne 1 -or $manifest.commit -ne $commit) { throw 'iOS manifest mismatch.' }
    $rids = @()
    foreach ($slice in $manifest.slices) {
        $rids += $slice.rids
        $library = Join-Path $sdk $slice.library
        if ((Get-FileHash $library -Algorithm SHA256).Hash.ToLowerInvariant() -ne $slice.sha256) { throw 'iOS binary hash mismatch.' }
    }
    if (($rids | Sort-Object) -join ',' -ne 'ios-arm64,iossimulator-arm64,iossimulator-x64') { throw 'Incomplete iOS framework slices.' }
    Copy-Item -LiteralPath $archive -Destination $output
}
foreach ($rid in $RuntimeIdentifiers | Where-Object { $_.StartsWith('android-') }) {
    if ($rid -notin 'android-arm64','android-x64') { throw "Unsupported Android RID: $rid" }
    $name = "FormulaBuilder-$Version-$rid.tar.gz"
    $archive = Join-Path $inputPath $name
    if (!(Test-Path -LiteralPath $archive)) { throw "Missing Android package: $name" }
    $sdk = Join-Path $work $rid
    Expand-DistributionArchive $archive $sdk
    Invoke-Tool python "$PSScriptRoot/validate_android_sdk.py" $sdk '--version' $Version '--rid' $rid '--commit' $commit
    Copy-Item -LiteralPath $archive -Destination $output
}
if (!$firstSdk) { throw 'At least one desktop package is required to assemble the managed and cross-platform release assets.' }
Invoke-Tool dotnet 'pack' "$root/src/FormulaBuilder/FormulaBuilder.csproj" '-c' 'Release' "-p:Version=$Version" '-o' $output
Invoke-Tool dotnet 'pack' "$firstSdk/bindings/csharp/FormulaBuilder.NativeInterop.csproj" '-c' 'Release' "-p:Version=$Version" "-p:NativeAssetsDirectory=$work/assets" '-o' $output
$managed = "$work/managed"
New-Item -ItemType Directory -Force $managed | Out-Null
# Copy managed DLLs from the actual NuGet package, preserving target-framework directories.
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory("$output/FormulaBuilder.$Version.nupkg", "$work/managed-package")
Copy-Item -LiteralPath "$work/managed-package/lib" -Destination $managed -Recurse
Copy-Item -LiteralPath "$root/LICENSE", "$root/README.md", "$root/DISTRIBUTION.md" -Destination $managed
New-DistributionArchive $managed "$output/FormulaBuilder-$Version-managed.zip"
$bindings = "$work/bindings-bundle"
New-Item -ItemType Directory -Force $bindings | Out-Null
Copy-DistributionSources $root $bindings
# Use the versioned Rust manifest from the native SDK.
Copy-Item -LiteralPath "$firstSdk/bindings/rust/Cargo.toml" -Destination "$bindings/bindings/rust/Cargo.toml"
New-DistributionArchive $bindings "$output/FormulaBuilder-$Version-bindings.zip"
Copy-Item -LiteralPath "$firstSdk/lib/formulabuilder-$Version.jar" -Destination $output
$jar = if ($JavaHome) { Join-Path $JavaHome 'bin/jar' } else { 'jar' }
Invoke-Tool $jar '--create' '--file' "$output/formulabuilder-$Version-sources.jar" '-C' "$firstSdk/bindings/java/src" '.'
Invoke-Tool cargo 'package' '--manifest-path' "$firstSdk/bindings/rust/Cargo.toml" '--allow-dirty' '--no-verify' '--target-dir' "$work/rust"
Copy-Item -LiteralPath "$work/rust/package/formulabuilder-$Version.crate" -Destination $output
# Verify that ordinary .NET clients consume the released managed package on both supported TFMs.
New-DistributionNuGetConfig "$work/NuGet.Config" $output
Invoke-Tool dotnet 'restore' "$firstSdk/tests/distribution/managed/Consumer.csproj" "-p:BindingPackageVersion=$Version" '--packages' "$work/nuget" '--configfile' "$work/NuGet.Config"
foreach ($framework in 'net6.0','net8.0') {
    Invoke-Tool dotnet 'run' '--project' "$firstSdk/tests/distribution/managed/Consumer.csproj" '-c' 'Release' '-f' $framework "-p:BindingPackageVersion=$Version" '--no-restore' "-p:RestorePackagesPath=$work/nuget"
}
# Re-test native selection from the final multi-RID NuGet package on this host.
$hostRid = Get-DistributionRid
if ($hostRid -in $RuntimeIdentifiers) {
    Invoke-Tool dotnet 'restore' "$firstSdk/tests/distribution/csharp/Consumer.csproj" '-r' $hostRid "-p:BindingPackageVersion=$Version" '--packages' "$work/native-nuget" '--configfile' "$work/NuGet.Config"
    Invoke-Tool dotnet 'publish' "$firstSdk/tests/distribution/csharp/Consumer.csproj" '-c' 'Release' '-r' $hostRid '--self-contained' 'false' "-p:BindingPackageVersion=$Version" '--no-restore' "-p:RestorePackagesPath=$work/native-nuget" '-o' "$work/native-consumer"
    Invoke-Tool dotnet "$work/native-consumer/Consumer.dll" "$firstSdk/tests/distribution/identity.json"
}
$lines = @(Get-ChildItem -LiteralPath $output -File | Sort-Object Name | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)" })
[IO.File]::WriteAllLines("$output/SHA256SUMS", $lines, [Text.UTF8Encoding]::new($false))
Write-Host "Release assembled and checked: $output"
