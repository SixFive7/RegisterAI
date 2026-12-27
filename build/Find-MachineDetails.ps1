# SPDX-FileCopyrightText: 2026 Jori Huisman
# SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

<#
.SYNOPSIS
Finds what names this machine or the account that uses it.

.DESCRIPTION
The repository is public. No file, commit or released program may hold the user name,
machine name, profile path or account SID of whoever built it, an e-mail address outside
the domains for examples, or a path outside the folders for examples.

Without a switch it reads what a commit would hold now, as build/hooks/pre-commit does.

Exit code 0: nothing found. 1: a line "where: rule: text" for each finding. 2: it could
not read everything.

.PARAMETER WorkingTree
Read the files on disk instead, and those git does not know yet and does not ignore.

.PARAMETER History
Read every commit of every branch and tag: its message, who made it, and each line of its change.

.PARAMETER Path
Read these files as bytes, for text in ASCII and in UTF-16.

.PARAMETER Repository
The repository. A test gives its own.
#>
#Requires -Version 7.2
[CmdletBinding(DefaultParameterSetName = 'Index')]
param(
    [Parameter(ParameterSetName = 'WorkingTree', Mandatory)] [switch] $WorkingTree,
    [Parameter(ParameterSetName = 'History', Mandatory)] [switch] $History,
    [Parameter(ParameterSetName = 'Path', Mandatory)] [string[]] $Path,
    [string] $Repository = (Split-Path $PSScriptRoot)
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)

$user = [regex]::Escape([Environment]::UserName)
$machine = [regex]::Escape([Environment]::MachineName)
$drive, $folders = [Environment]::GetFolderPath('UserProfile').Split('\')
$slash = '(?:\\{1,2}|/)'

# A path can be written with either slash, as JSON escapes it, or as Git Bash prints it.
$nothing = '(?!)'
$rules = @(
    @{ Name = 'profile-path'; Allowed = $nothing; Wrong = "(?:$drive|/$($drive[0]))$slash$(($folders | ForEach-Object { [regex]::Escape($_) }) -join $slash)(?![\w.-])" }
    # Only as a folder: as a word it is in the copyright line.
    @{ Name = 'user-name'; Allowed = $nothing; Wrong = "$slash$user(?![\w.-])" }
    @{ Name = 'machine-name'; Allowed = $nothing; Wrong = "(?<![\w-])$machine(?![\w-])" }
    @{ Name = 'account-sid'; Allowed = $nothing; Wrong = 'S-1-5-21(?:-\d+){3}' }
    # The end is in letters of one case, which tells an address from a dotted name in a program.
    @{ Name = 'mail-address'; Allowed = '@example\.(?:com|org|net)$'; Wrong = '[\w.%+-]+@[\w-]+(?:\.[\w-]+)*\.(?-i:[a-z]{2,24}|[A-Z]{2,24})(?![\w-]|\.\w)' }
    # A drive with one character or no letter behind it names nothing: in a program such bytes stand together by chance.
    @{ Name = 'drive-path'; Allowed = "^(?:c:$slash(?:Apps|Tools|src|Users$slash<you>)$slash|d:${slash}Other$slash|x:$slash|..$slash(?:.?|[^a-z]*)$)"; Wrong = "(?<!\w)[a-z]:$slash[^\s`"'``|*?,;)\]]*" }
)

# Every rule needs one of these in the line, and most lines have none.
$hint = [regex]::new("[a-z]:[\\/]|@|s-1-5-21|$user|$machine", 'IgnoreCase')
$found = 0

function Find-In([string] $Where, [string] $Text) {
    foreach ($rule in $rules) {
        foreach ($match in [regex]::Matches($Text, $rule.Wrong, 'IgnoreCase') | Where-Object Value -notmatch $rule.Allowed) {
            "${Where}: $($rule.Name): $match"
            $script:found++
        }
    }
}

function Invoke-Git {
    git -C $Repository @args

    # git grep ends with 1 when no line has what it looks for.
    if ($LASTEXITCODE -gt 1) {
        throw "git $($args[0]) ended with exit code $LASTEXITCODE."
    }
}

try {
    if ($Path) {
        foreach ($file in $Path) {
            $text = [System.Text.Encoding]::Latin1.GetString([System.IO.File]::ReadAllBytes($file))

            # Looked for apart, because the first letter in UTF-16 can stand right behind text in ASCII.
            foreach ($run in '[\x20-\x7E]{4,}', '(?:[\x20-\x7E]\x00){4,}' | ForEach-Object { [regex]::Matches($text, $_) }) {
                $line = $run.Value.Replace("`0", '')
                if ($hint.IsMatch($line)) { Find-In "$file@$($run.Index)" $line }
            }
        }
    }
    elseif ($History) {
        foreach ($line in Invoke-Git log --all -m -p -U0 --no-renames --no-color --dst-prefix=b/ --format='commit %H%n%an%n%cn%n%x01%ae%n%x01%ce%n%B') {
            if ($line -match '^commit [0-9a-f]{40}$') { $commit = $where = $line }
            if ($line -like '+++ b/*') { $where = "$commit $($line.Substring(6))" }
            # Behind the second @@ git repeats a line, cut off.
            # A committer's address may be there, but not what the rules look for in its two halves.
            if ($hint.IsMatch($line) -and $line -notlike '@@ *') { Find-In $where ($line -replace '^\x01(.*)@', '$1 ' -replace '^[+-]') }
        }
    }
    else {
        $which = $WorkingTree ? '--untracked' : '--cached'
        $listed = $WorkingTree ? @('--cached', '--others', '--exclude-standard') : '--cached'

        Invoke-Git grep $which -I -n -i -E -e $hint | ForEach-Object {
            $file, $number, $text = $_ -split ':', 3
            Find-In "${file}:$number" $text
        }
        Invoke-Git -c core.quotePath=false ls-files $listed | ForEach-Object { Find-In 'file name' $_ }
    }
}
catch {
    [Console]::Error.WriteLine("Not everything could be read: $_")
    exit 2
}

exit [Math]::Min($found, 1)
