# SPDX-FileCopyrightText: 2026 Jori Huisman
# SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

<#
.SYNOPSIS
Writes the text of a version's release page from its section of CHANGELOG.md.

.DESCRIPTION
The page opens with the section's paragraphs. Each entry becomes one line: its icon, its
bold headline and a link to its lines in the changelog of the version's tag. The page
closes with the icon legend and a link to the section. The lines are counted in the file
on disk, so run it on the commit of the tag.

ChangelogTests holds the changelog to the shape this script reads.

.PARAMETER Version
The version, without the v: 1.0.0.

.PARAMETER Destination
The file to write.

.PARAMETER Changelog
The changelog. A test gives its own.
#>
#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [string] $Destination,
    [string] $Changelog = (Join-Path $PSScriptRoot '..\CHANGELOG.md')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$source = "https://github.com/SixFive7/RegisterAI/blob/v$Version/CHANGELOG.md"
$lines = [string[]] (Get-Content -LiteralPath $Changelog)
$heading = $lines | Where-Object { $_.StartsWith("## [$Version] ") } | Select-Object -First 1

if (-not $heading) {
    throw "The changelog has no '## [$Version]' section."
}

$first = $lines.IndexOf($heading) + 1
$end = $first

while ($end -lt $lines.Count -and $lines[$end] -notlike '## *') {
    $end++
}

$page = [System.Collections.Generic.List[string]]::new()

for ($at = $first; $at -lt $end; $at++) {
    $line = $lines[$at]

    if ($line -match '^- \S+ \*\*.+?\*\*') {
        # What is below an entry and indented is its own, with the blank lines between.
        $entry = $Matches[0]
        $last = $next = $at

        while (++$next -lt $end -and $lines[$next] -match '^(\s|$)') {
            if ($lines[$next]) { $last = $next }
        }

        $page.Add("$entry [read more](${source}?plain=1#L$($at + 1)-L$($last + 1))")
    }
    elseif ($line -match '^- ') {
        throw "This entry does not open with an icon and a bold headline: $line"
    }
    elseif ($line -like '### *') {
        $page.AddRange([string[]] ('', $line, ''))
    }
    elseif ($line -match '^\S') {
        # GitHub breaks a line of a release page where the text does, so a paragraph becomes one line.
        if ($lines[$at - 1]) { $page[-1] += " $line" } else { $page.AddRange([string[]] ('', $line)) }
    }
}

$legend = $lines[0..$first] -like '|*' -join "`n"
$anchor = $heading -replace '^## ' -replace '[^\w -]' -replace ' ', '-'
$text = ($page -join "`n").Trim()

[System.IO.File]::WriteAllText(
    [System.IO.Path]::GetFullPath($Destination, $PWD.Path),
    "$text`n`n---`n`n$legend`n`nThe full changelog for this release: [CHANGELOG.md]($source#$anchor)`n")
