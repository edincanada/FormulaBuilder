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
    [switch]$Check,
    [string]$RootPath = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Get-CommentStyle([string]$Path) {
    if ($Path.EndsWith('.cs.txt', [StringComparison]::OrdinalIgnoreCase)) { return 'CStyle' }
    if ([IO.Path]::GetFileName($Path) -in '.gitignore', 'CMakeLists.txt') { return 'Hash' }
    switch ([IO.Path]::GetExtension($Path).ToLowerInvariant()) {
        { $_ -in '.cs', '.java', '.h', '.hpp', '.cpp', '.mm', '.rs', '.js', '.css' } { return 'CStyle' }
        { $_ -in '.ps1', '.psm1', '.psd1' } { return 'PowerShell' }
        { $_ -in '.xml', '.html', '.csproj', '.props', '.targets', '.runsettings', '.md' } { return 'Markup' }
        { $_ -in '.yaml', '.yml', '.py', '.toml', '.cmake' } { return 'Hash' }
        default { return $null } # JSON has no comments; archives and solution metadata are not source.
    }
}

function Get-LicenseHeader([int]$Year, [string]$Style, [string]$NewLine) {
    $notice = @"
Copyright $Year Ed Arvelaez

Licensed under the Apache License, Version 2.0 (the "License");
you may not use this file except in compliance with the License.
You may obtain a copy of the License at

    http://www.apache.org/licenses/LICENSE-2.0

Unless required by applicable law or agreed to in writing, software
distributed under the License is distributed on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
See the License for the specific language governing permissions and
limitations under the License.
"@ -split '\r\n|\n|\r'
    switch ($Style) {
        'CStyle' { $lines = @('/*') + @($notice | ForEach-Object { if ($_ -eq '') { ' *' } else { ' * ' + $_ } }) + @(' */') }
        'PowerShell' { $lines = @('<#') + $notice + @('#>') }
        'Markup' { $lines = @('<!--') + $notice + @('-->') }
        'Hash' { $lines = @($notice | ForEach-Object { if ($_ -eq '') { '#' } else { '# ' + $_ } }) }
    }
    return $lines -join $NewLine
}

function Read-SourceFile([string]$Path) {
    $bytes = [IO.File]::ReadAllBytes($Path)
    # Check UTF-32 before UTF-16 because their little-endian BOMs overlap.
    $encodings = @(
        [Text.UTF32Encoding]::new($false, $true, $true),
        [Text.UTF32Encoding]::new($true, $true, $true),
        [Text.UnicodeEncoding]::new($false, $true, $true),
        [Text.UnicodeEncoding]::new($true, $true, $true),
        [Text.UTF8Encoding]::new($true, $true)
    )
    $encoding = [Text.UTF8Encoding]::new($false, $true)
    $bomLength = 0
    foreach ($candidate in $encodings) {
        $preamble = $candidate.GetPreamble()
        if ($bytes.Length -lt $preamble.Length) { continue }
        $matches = $true
        for ($index = 0; $index -lt $preamble.Length; $index++) {
            if ($bytes[$index] -ne $preamble[$index]) { $matches = $false; break }
        }
        if ($matches) { $encoding = $candidate; $bomLength = $preamble.Length; break }
    }
    $content = $encoding.GetString($bytes, $bomLength, $bytes.Length - $bomLength)
    if ($content.Contains([char]0)) { throw "Unexpected binary content in source file: $Path" }
    return @{ Content = $content; Encoding = $encoding }
}

function Get-HeaderOffset([string]$Content, [string]$Style) {
    # A Unix shebang and an XML declaration must remain first in their files.
    $pattern = switch ($Style) {
        'PowerShell' { '\A\#![^\r\n]*(?:\r\n|\n|\r|\z)' }
        'Markup' { '\A<\?xml\s[^?]*\?>(?:\r\n|\n|\r)?' }
        default { return 0 }
    }
    return [regex]::Match($Content, $pattern).Length
}

function Set-LeadingHeader([string]$Body, [string]$Style, [string]$Header, [string]$NewLine) {
    $commentPattern = switch ($Style) {
        'CStyle' { '/\*[\s\S]*?\*/|(?://[^\r\n]*(?:\r\n|\n|\r|\z))+' }
        'PowerShell' { '<#[\s\S]*?#>|(?:\#[^\r\n]*(?:\r\n|\n|\r|\z))+' }
        'Markup' { '<!--[\s\S]*?-->' }
        'Hash' { '(?:\#[^\r\n]*(?:\r\n|\n|\r|\z))+' }
    }
    $match = [regex]::Match($Body, '\A[\t \r\n]*(?:' + $commentPattern + ')')
    if ($match.Success -and $match.Value -match 'Copyright\s+(?:\(c\)\s+)?\d{4}(?:\s*[-,]\s*\d{4})*\s+Ed Arvelaez\b') {
        $length = $match.Length
        # Do not consume unrelated line comments immediately following the notice.
        if ($match.Value.TrimStart().StartsWith('#') -or $match.Value.TrimStart().StartsWith('//')) {
            $lastLine = [regex]::Match($match.Value, '(?m)^[\t ]*(?:\#|//)[\t ]*limitations under the License\.[\t ]*(?:\r\n|\n|\r|\z)')
            if ($lastLine.Success) { $length = $lastLine.Index + $lastLine.Length }
        }
        # Line-comment matches include their last newline. Keep that separator when replacing.
        $suffix = if ($Body.Substring(0, $length) -match '(\r\n|\n|\r)\z') { $Matches[1] } else { '' }
        return $Header + $suffix + $Body.Substring($length)
    }
    return $Header + $NewLine + $NewLine + $Body
}

$root = (Resolve-Path -LiteralPath $RootPath).Path
$repositoryRoot = & git -C $root rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0) { throw 'RootPath must be a Git repository root.' }
if ([IO.Path]::GetFullPath($repositoryRoot) -ne [IO.Path]::GetFullPath($root)) {
    throw 'RootPath must be the repository root, not a subdirectory.'
}
# Include new files, but leave ignored build outputs and Git internals alone.
$listing = & git -C $root -c core.quotepath=false ls-files --cached --others --exclude-standard -z
if ($LASTEXITCODE -ne 0) { throw 'Could not enumerate repository files.' }
$paths = @((($listing -join "`n") -split "`0") | Where-Object { $_ -ne '' } | Sort-Object -Unique)
$changed = 0
$checked = 0
foreach ($path in $paths) {
    $style = Get-CommentStyle $path
    if ($null -eq $style) { continue }
    $fullPath = Join-Path $root $path
    if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) { continue } # Deleted tracked files.
    $file = Get-Item -LiteralPath $fullPath -Force
    if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Source symlinks are not supported: $path" }
    $modified = $file.LastWriteTimeUtc
    $year = $file.LastWriteTime.Year
    $source = Read-SourceFile $fullPath
    $content = $source.Content
    $newLineMatch = [regex]::Match($content, '\r\n|\n|\r')
    $newLine = if ($newLineMatch.Success) { $newLineMatch.Value } else { "`n" }
    $offset = Get-HeaderOffset $content $style
    $prefix = $content.Substring(0, $offset)
    if ($prefix.Length -gt 0 -and $prefix -notmatch '(\r\n|\n|\r)\z') { $prefix += $newLine }
    $header = Get-LicenseHeader $year $style $newLine
    $updated = $prefix + (Set-LeadingHeader $content.Substring($offset) $style $header $newLine)
    $checked++
    if ($updated -ceq $content) { continue }
    $changed++
    if ($Check) { Write-Host "Missing or stale license header: $path (expected $year)"; continue }
    try { [IO.File]::WriteAllText($fullPath, $updated, $source.Encoding) }
    finally { [IO.File]::SetLastWriteTimeUtc($fullPath, $modified) }
    Write-Host "Updated: $path ($year)"
}
if ($Check -and $changed -gt 0) {
    throw "$changed of $checked files need license headers. Run scripts/Update-LicenseHeaders.ps1."
}
Write-Host "License headers: $checked files checked, $changed updated."
