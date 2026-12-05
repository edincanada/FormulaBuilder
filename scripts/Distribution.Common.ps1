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
function Invoke-Tool {
    param([string]$Command, [Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments)
    & $Command @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Command failed with exit code $LASTEXITCODE" }
}
function Assert-DistributionVersion([string]$Version) {
    if ($Version -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-[0-9A-Za-z]+([.-][0-9A-Za-z]+)*)?$') { throw "Invalid release version: $Version" }
}
function Get-DistributionRid {
    $platform = if ($IsWindows) { 'win' } elseif ($IsMacOS) { 'osx' } else { 'linux' }
    return "$platform-$([Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant())"
}
function Get-NativeExtension {
    if ($IsWindows) { return '.dll' }; if ($IsMacOS) { return '.dylib' }; return '.so'
}
function Copy-DistributionSources([string]$Repository, [string]$Destination) {
    # Enumerate source through Git so ignored bin/obj/target outputs never enter an SDK archive.
    $files = & git -C $Repository ls-files --cached --others --exclude-standard bindings tests/distribution
    if ($LASTEXITCODE -ne 0) { throw 'Could not enumerate binding sources.' }
    foreach ($relative in ($files | Sort-Object -Unique)) {
        $source = Join-Path $Repository $relative
        if (!(Test-Path -LiteralPath $source -PathType Leaf)) { continue }
        $target = Join-Path $Destination $relative
        New-Item -ItemType Directory -Force (Split-Path -Parent $target) | Out-Null
        Copy-Item -LiteralPath $source -Destination $target
    }
    Copy-Item -LiteralPath "$Repository/LICENSE", "$Repository/DISTRIBUTION.md", "$Repository/Directory.Build.props" -Destination $Destination
    Copy-Item -LiteralPath "$Repository/LICENSE" -Destination "$Destination/bindings/rust/LICENSE"
    Copy-Item -LiteralPath "$Repository/examples" -Destination $Destination -Recurse -Force
}
function New-DistributionArchive([string]$Stage, [string]$Destination) {
    if ($Destination.EndsWith('.zip')) {
        Compress-Archive -Path "$Stage/*" -DestinationPath $Destination -Force
    } else { Invoke-Tool tar '-czf' $Destination '-C' $Stage '.' }
}
function Expand-DistributionArchive([string]$Archive, [string]$Destination) {
    New-Item -ItemType Directory -Force $Destination | Out-Null
    if ($Archive.EndsWith('.zip')) { Expand-Archive -LiteralPath $Archive -DestinationPath $Destination -Force }
    else { Invoke-Tool tar '-xzf' $Archive '-C' $Destination }
}

function New-DistributionNuGetConfig([string]$Path, [string]$Feed) {
    $escaped = [Security.SecurityElement]::Escape($Feed)
    [IO.File]::WriteAllText($Path, "<configuration><packageSources><clear/><add key=`"release`" value=`"$escaped`"/><add key=`"nuget.org`" value=`"https://api.nuget.org/v3/index.json`"/></packageSources></configuration>")
}
