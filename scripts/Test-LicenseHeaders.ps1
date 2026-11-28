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
$updater = Join-Path $PSScriptRoot 'Update-LicenseHeaders.ps1'
$fixture = Join-Path ([IO.Path]::GetTempPath()) ('FormulaBuilder-LicenseHeaders-' + [guid]::NewGuid().ToString('N'))
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$modified = [datetime]::new(2021, 7, 12, 10, 30, 0, [DateTimeKind]::Local)

function Assert-True([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}

function Write-Fixture([string]$Name, [string]$Content, [Text.Encoding]$Encoding = $utf8) {
    $path = Join-Path $fixture $Name
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
    [IO.File]::WriteAllText($path, $Content, $Encoding)
    [IO.File]::SetLastWriteTime($path, $modified)
}

function Get-Snapshot {
    $snapshot = @{}
    foreach ($file in Get-ChildItem -LiteralPath $fixture -File -Recurse -Force) {
        if ($file.FullName.Contains([IO.Path]::DirectorySeparatorChar + '.git' + [IO.Path]::DirectorySeparatorChar)) { continue }
        $snapshot[$file.FullName] = @{
            Hash = (Get-FileHash -LiteralPath $file.FullName).Hash
            Modified = $file.LastWriteTimeUtc
        }
    }
    return $snapshot
}

function Assert-Snapshot([hashtable]$Expected) {
    $actual = Get-Snapshot
    Assert-True ($actual.Count -eq $Expected.Count) 'File count changed unexpectedly.'
    foreach ($path in $Expected.Keys) {
        Assert-True ($actual[$path].Hash -eq $Expected[$path].Hash) "Content changed unexpectedly: $path"
        Assert-True ($actual[$path].Modified -eq $Expected[$path].Modified) "Timestamp changed unexpectedly: $path"
    }
}

function Assert-CheckFails {
    $failed = $false
    try { & $updater -RootPath $fixture -Check 6>$null }
    catch { $failed = $true }
    Assert-True $failed 'Check mode should fail for missing or stale headers.'
}

try {
    [void][IO.Directory]::CreateDirectory($fixture)
    & git -C $fixture init --quiet
    if ($LASTEXITCODE -ne 0) { throw 'Could not initialize fixture repository.' }
    $bodies = @{
        'tracked.cs' = "// Keep this explanation.`r`nclass Example { }`r`n"
        'space and ünicode.java' = "class Example { }`n"
        'runner.py' = "print('héllo')`n"
        'native.h' = "#pragma once`n"
        'site.js' = "'use strict';`n"
        'site.css' = "body { color: red; }`r`n"
        'snippet.cs.txt' = "Console.WriteLine(1);`n"
        'script.ps1' = "#!/usr/bin/env pwsh`n#requires -Version 7.0`nWrite-Output 'héllo'`n"
        'module.psm1' = "function Example { }`n"
        'module.psd1' = "@{ ModuleVersion = '1.0' }`n"
        'page.html' = "<!doctype html>`n<html></html>`n"
        'formula.xml' = '<?xml version="1.0" encoding="utf-8"?><formula />'
        'build.csproj' = "<Project />`n"
        'build.props' = "<Project />`n"
        'build.targets' = "<Project />`n"
        'coverage.runsettings' = "<RunSettings />`n"
        'readme.md' = "# Example`n"
        'formula.yaml' = "# Keep this explanation.`nvalue: 1`n"
        '.github/workflows/check.yml' = "name: Example`n"
        '.gitignore' = "ignored/`n"
        'empty.cs' = ''
        'no-newline.cs' = 'class NoNewline { }'
        'utf8-bom.cs' = "// café`r`nclass Bom { }`r`n"
        'utf16.cs' = "// café`r`nclass Utf16 { }`r`n"
        'utf16be.cs' = "class Utf16BE { }`n"
        'utf32.cs' = "class Utf32 { }`n"
        'utf32be.cs' = "class Utf32BE { }`n"
    }
    foreach ($name in $bodies.Keys) { Write-Fixture $name $bodies[$name] }
    Write-Fixture 'utf8-bom.cs' $bodies['utf8-bom.cs'] ([Text.UTF8Encoding]::new($true))
    Write-Fixture 'utf16.cs' $bodies['utf16.cs'] ([Text.UnicodeEncoding]::new($false, $true))
    Write-Fixture 'utf16be.cs' $bodies['utf16be.cs'] ([Text.UnicodeEncoding]::new($true, $true))
    Write-Fixture 'utf32.cs' $bodies['utf32.cs'] ([Text.UTF32Encoding]::new($false, $true))
    Write-Fixture 'utf32be.cs' $bodies['utf32be.cs'] ([Text.UTF32Encoding]::new($true, $true))
    Write-Fixture 'data.json' '{"value":1}'
    Write-Fixture 'examples.zip' 'binary placeholder'
    Write-Fixture 'Example.sln' 'solution metadata'
    Write-Fixture 'ignored/generated.cs' 'class Ignored { }'
    & git -C $fixture add -- tracked.cs
    if ($LASTEXITCODE -ne 0) { throw 'Could not track fixture source.' }
    $before = Get-Snapshot
    Assert-CheckFails
    Assert-Snapshot $before

    & $updater -RootPath $fixture 6>$null
    foreach ($name in $bodies.Keys) {
        $path = Join-Path $fixture $name
        $text = [IO.File]::ReadAllText($path)
        Assert-True ($text.Contains('Copyright 2021 Ed Arvelaez')) "Wrong last-modified year in $name"
        Assert-True ($text.Contains('http://www.apache.org/licenses/LICENSE-2.0')) "Missing license URL in $name"
        Assert-True ((Get-Item -LiteralPath $path -Force).LastWriteTimeUtc -eq $before[$path].Modified) "Timestamp changed: $name"
        if ($name -eq 'script.ps1') {
            Assert-True ($text.StartsWith("#!/usr/bin/env pwsh`n<#`n")) 'Shebang must remain first.'
            $tokens = $null
            $errors = $null
            [void][Management.Automation.Language.Parser]::ParseFile($path, [ref]$tokens, [ref]$errors)
            Assert-True ($errors.Count -eq 0) 'Updated PowerShell must parse.'
        }
        elseif ($name -eq 'formula.xml') {
            Assert-True ($text.StartsWith('<?xml version="1.0" encoding="utf-8"?>' + "`n<!--`n")) 'XML declaration must remain first.'
            Assert-True (([xml]$text).DocumentElement.Name -eq 'formula') 'Updated XML must parse.'
        }
        else { Assert-True ($text.EndsWith($bodies[$name], [StringComparison]::Ordinal)) "Source body changed: $name" }
        if ($bodies[$name].Contains("`r`n")) { Assert-True ($text -notmatch '(?<!\r)\n') "CRLF changed: $name" }
        if ($name -match '^(utf8-bom|utf16|utf32)') {
            $originalEncoding = switch ($name) {
                'utf8-bom.cs' { [Text.UTF8Encoding]::new($true) }
                'utf16.cs' { [Text.UnicodeEncoding]::new($false, $true) }
                'utf16be.cs' { [Text.UnicodeEncoding]::new($true, $true) }
                'utf32.cs' { [Text.UTF32Encoding]::new($false, $true) }
                'utf32be.cs' { [Text.UTF32Encoding]::new($true, $true) }
            }
            $actualBytes = [IO.File]::ReadAllBytes($path)
            $preamble = $originalEncoding.GetPreamble()
            Assert-True ([Convert]::ToHexString($actualBytes[0..($preamble.Length - 1)]) -eq [Convert]::ToHexString($preamble)) "BOM changed: $name"
        }
    }
    foreach ($name in 'data.json', 'examples.zip', 'Example.sln', 'ignored/generated.cs') {
        $path = Join-Path $fixture $name
        Assert-True ((Get-FileHash -LiteralPath $path).Hash -eq $before[$path].Hash) "Excluded file changed: $name"
    }
    $after = Get-Snapshot
    & $updater -RootPath $fixture -Check 6>$null
    & $updater -RootPath $fixture 6>$null
    Assert-Snapshot $after

    # A real content edit in a later year must update the existing notice, not duplicate it.
    foreach ($name in 'tracked.cs', 'script.ps1', 'page.html', 'formula.yaml') {
        $path = Join-Path $fixture $name
        [IO.File]::SetLastWriteTime($path, [datetime]::new(2024, 5, 1, 12, 0, 0))
    }
    $beforeYearChange = Get-Snapshot
    Assert-CheckFails
    Assert-Snapshot $beforeYearChange
    & $updater -RootPath $fixture 6>$null
    foreach ($name in 'tracked.cs', 'script.ps1', 'page.html', 'formula.yaml') {
        $text = [IO.File]::ReadAllText((Join-Path $fixture $name))
        Assert-True ($text.Contains('Copyright 2024 Ed Arvelaez')) "Year was not updated: $name"
        Assert-True (([regex]::Matches($text, 'Copyright')).Count -eq 1) "Duplicate header: $name"
        Assert-True ($text.Contains($bodies[$name].Substring($bodies[$name].IndexOf("`n") + 1))) "Source was removed: $name"
    }
    $yamlPath = Join-Path $fixture 'formula.yaml'
    $yaml = [IO.File]::ReadAllText($yamlPath).Replace('Copyright 2024', 'Copyright 2019-2020').Replace('# limitations under the License.', "# limitations under the License.`n# Keep this adjacent comment.")
    [IO.File]::WriteAllText($yamlPath, $yaml, $utf8)
    [IO.File]::SetLastWriteTime($yamlPath, $modified)
    & $updater -RootPath $fixture 6>$null
    $yaml = [IO.File]::ReadAllText($yamlPath)
    Assert-True ($yaml.Contains('Copyright 2021 Ed Arvelaez')) 'Existing year range was not repaired.'
    Assert-True ($yaml.Contains('# Keep this adjacent comment.')) 'Adjacent comment was removed.'
    & $updater -RootPath $fixture -Check 6>$null
    Write-Host 'License header regression checks passed.'
}
finally {
    # Delete only the randomly named fixture created in the system temp directory.
    $resolvedFixture = [IO.Path]::GetFullPath($fixture)
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar)
    if ([IO.Path]::GetDirectoryName($resolvedFixture) -ne $tempRoot -or [IO.Path]::GetFileName($resolvedFixture) -notmatch '^FormulaBuilder-LicenseHeaders-[0-9a-f]{32}$') {
        throw 'Refusing to delete a fixture outside the temporary directory.'
    }
    if (Test-Path -LiteralPath $resolvedFixture) { Remove-Item -LiteralPath $resolvedFixture -Recurse -Force }
}
