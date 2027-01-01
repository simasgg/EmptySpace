<#
.SYNOPSIS
    Tries installer\EmptySpace.iss: the real setup script around stand-ins for the plugins, for
    Microsoft's installers and for EmptySpace 1.1, in temporary folders, without elevation and without
    a build, in under a minute.

.DESCRIPTION
    Formats:    a computer without EmptySpace gets the VST3; a newer setup renews what is there, without a
                file that no version has now; uninstalling leaves nothing.
    Ticks:      a format that is not ticked is removed; nothing ticked changes nothing.
    First:      over EmptySpace 1.1 both formats are installed, what the user put into its folder stays,
                and a 1.1 in another folder is removed by its own uninstaller.
    Runtimes:   what setup does when Microsoft's installers answer that all went well, that Windows has to
                restart, that something else is being installed, or that they failed.
    OpenVst3,
    OpenVst2:   while a host has the plugin open, setup and uninstaller change nothing at all.
    NoVst2:     an installer built with -NoVst2 leaves an installed VST2 alone.

    The parts run at the same time. Exit code 1 when something did not do what it should.

.PARAMETER Iscc
    Inno Setup's compiler, if it is not where it is usually installed.
#>
[CmdletBinding()]
param([string]$Iscc, [string]$Part)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
. (Join-Path $PSScriptRoot 'Release.ps1')
. (Join-Path $PSScriptRoot 'Checks.ps1')
if (-not $Iscc)
{
    $Iscc = Find-Iscc
}
if (-not $Iscc)
{
    throw 'Inno Setup 6 not found.'
}

$built = Join-Path $work 'built'
$redist = Join-Path $work 'redist'
$box = Join-Path $work 'box'
$started = Join-Path $work 'started.txt'
$uninstaller = Join-Path $box 'Program Files\EmptySpace\unins000.exe'
$folders = [ordered]@{
    VST3 = Join-Path $box 'Common Files\VST3\EmptySpace.vst3'
    VST2 = Join-Path $box 'Common Files\VST2\EmptySpace'
}
$files = @{
    VST3 = 'Contents\x86_64-win\EmptySpace.vst3', 'Contents\x86_64-win\EmptySpace.dll', 'Contents\x86_64-win\NPlug.dll'
    VST2 = 'EmptySpace.Plugin.dll', 'EmptySpace.Plugin.net.vst2', 'Ijwhost.dll', 'Jacobi.Vst.Core.dll', 'Microsoft.Extensions.Options.dll'
}

function Write-File([string]$path, [string]$text)
{
    [void][IO.Directory]::CreateDirectory((Split-Path $path))
    [IO.File]::WriteAllText($path, $text)
}

# A small program without a console: for one that has none to write to, Windows may open a terminal, which
# stays there after an exit code other than 0. Setup compares the version with the installed runtime's.
function New-Program([string]$path, [string]$body)
{
    [void][IO.Directory]::CreateDirectory((Split-Path $path))
    $source = "using System; using System.IO; [assembly: System.Reflection.AssemblyVersion(`"14.99.1.0`")] static class P { static int Main() { $body } }"
    Add-Type -TypeDefinition $source -OutputAssembly $path -OutputType WindowsApplication
}

# The setup of this part: it installs into $box. Microsoft's installers are left out, or stand-ins with /DForcePrerequisites.
function New-Setup([string[]]$defines)
{
    foreach ($format in $folders.Keys)
    {
        foreach ($file in $files[$format])
        {
            Write-File (Join-Path $built "$format\$file") "$format $file"
        }
    }
    foreach ($name in 'VC_redist.x64', 'windowsdesktop-runtime-win-x64')
    {
        New-Program (Join-Path $redist "$name.exe") "File.AppendAllText(@`"$started`", `" $name`"); return int.Parse(Environment.GetEnvironmentVariable(`"$name`"));"
    }
    & $Iscc '/Q' @defines "/DSandbox=$box" "/DVst3Bundle=$built\VST3" "/DVst2Dir=$built\VST2" "/DRedistDir=$redist" "/DOutputDir=$work" '/Fsetup' (Join-Path $root 'installer\EmptySpace.iss')
    if ($LASTEXITCODE -ne 0)
    {
        throw "The setup script did not compile (exit code $LASTEXITCODE)."
    }
}

function Invoke-Program([string]$path, [string[]]$more = @())
{
    $process = Start-Process $path -ArgumentList (@('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART') + $more) -PassThru
    $null = $process.Handle    # or the exit code is lost
    if (-not $process.WaitForExit(60000))
    {
        $process.Kill()
        return 'no answer'
    }
    return "exit $($process.ExitCode)"
}

# Setup as somebody runs it who only clicks Next, or with these formats ticked. 77 stands for "restart Windows".
function Install([string[]]$formats)
{
    $more = @('/RESTARTEXITCODE=77', "/LOG=`"$work\setup.log`"") + $(if ($null -ne $formats) { "/COMPONENTS=$($formats -join ',')" })
    return "$(Invoke-Program (Join-Path $work 'setup.exe') $more), $(Get-State)"
}

function Uninstall
{
    $answer = Invoke-Program $uninstaller
    # It goes on from a copy of itself, which deletes the uninstaller last.
    $deadline = (Get-Date).AddSeconds(15)
    while ($answer -eq 'exit 0' -and (Test-Path -LiteralPath (Split-Path $uninstaller)) -and (Get-Date) -lt $deadline)
    {
        Start-Sleep -Milliseconds 50
    }
    return "$answer, $(Get-State)"
}

# Every file under a folder with its text, or the hash of a longer one.
function Read-Folder([string]$folder)
{
    if (Test-Path -LiteralPath $folder)
    {
        Get-ChildItem -LiteralPath $folder -Recurse -File | ForEach-Object {
            $content = if ($_.Length -lt 100) { [IO.File]::ReadAllText($_.FullName) } else { (Get-FileHash -LiteralPath $_.FullName).Hash }
            "$($_.FullName.Substring($folder.Length + 1)) = $content"
        }
    }
}

# As files can be that came out of a zip.
function Set-ReadOnly
{
    Get-ChildItem -LiteralPath $folders.VST3, $folders.VST2 -Recurse -File | ForEach-Object { $_.IsReadOnly = $true }
}

# Which plugins are installed: whole, none, or what is wrong with them.
function Get-State
{
    $states = foreach ($format in $folders.Keys)
    {
        $wanted = @(Read-Folder (Join-Path $built $format))
        $found = @(Read-Folder $folders[$format])
        $missing = @($wanted | Where-Object { $_ -notin $found })
        $more = @($found | Where-Object { $_ -notin $wanted })
        $state = if (-not $missing) { 'whole' } elseif ($missing.Count -eq $wanted.Count) { 'none' } else { "without $($missing -join ', ')" }
        "$format $state$(if ($more) { " + $($more -join ', ')" })"
    }
    return $states -join ', '
}

function Test-Formats
{
    New-Setup '/DIncludeVst2'
    Assert-Equal 'a computer without EmptySpace gets the VST3' 'exit 0, VST3 whole, VST2 none' (Install)
    Assert-Equal 'and both when both are ticked' 'exit 0, VST3 whole, VST2 whole' (Install 'vst3', 'vst2')
    foreach ($file in "$($folders.VST3)\Contents\x86_64-win\Dropped.dll", "$($folders.VST3)\Contents\Resources\Licenses\NPlug.txt", "$($folders.VST2)\Microsoft.Extensions.Dropped.dll", "$($folders.VST2)\Licenses\NPlug.txt")
    {
        Write-File $file 'from an older version or a portable copy'
    }
    Set-ReadOnly
    Assert-Equal 'the next setup renews both, without the files no version has now' 'exit 0, VST3 whole, VST2 whole' (Install)
    Write-File "$($folders.VST3)\Contents\Resources\Licenses\NPlug.txt" 'from a portable copy'
    Write-File "$($folders.VST2)\Licenses\NPlug.txt" 'from a portable copy'
    Set-ReadOnly
    Assert-Equal 'uninstalling takes everything' 'exit 0, VST3 none, VST2 none' (Uninstall)
    Assert-Equal 'folders, too' '' ((Get-ChildItem -LiteralPath $box -Recurse -Force -ErrorAction SilentlyContinue).Name -join ', ')
}

function Test-Ticks
{
    New-Setup '/DIncludeVst2'
    [void](Install 'vst3', 'vst2')
    Assert-Equal 'a VST3 that is not ticked goes' 'exit 0, VST3 none, VST2 whole' (Install 'vst2')
    Assert-Equal 'so does a VST2' 'exit 0, VST3 whole, VST2 none' (Install 'vst3')
    Assert-Equal 'its folder, too' $false (Test-Path -LiteralPath $folders.VST2)
    Assert-Equal 'nothing ticked changes nothing' 'exit 1, VST3 whole, VST2 none' (Install @())
}

function Test-First
{
    New-Setup '/DIncludeVst2'
    foreach ($file in 'EmptySpace.Plugin.dll', 'Microsoft.Extensions.Dropped.dll', 'unins000.exe', 'unins000.dat', 'mine.txt')
    {
        Write-File (Join-Path $folders.VST2 $file) 'old'
    }
    Assert-Equal 'over EmptySpace 1.1 both are installed, and what the user put there stays' 'exit 0, VST3 whole, VST2 whole + mine.txt = old' (Install)
    Assert-Equal 'also when EmptySpace is uninstalled' 'exit 0, VST3 none, VST2 none + mine.txt = old' (Uninstall)

    $elsewhere = Join-Path $box 'EmptySpace 1.1'
    Write-File (Join-Path $elsewhere 'EmptySpace.Plugin.dll') 'old'
    Write-File (Join-Path $elsewhere 'Another.dll') 'somebody else''s'
    New-Program (Join-Path $elsewhere 'unins000.exe') 'File.Delete(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "EmptySpace.Plugin.dll")); return 0;'
    Assert-Equal 'a 1.1 in another folder means both, too' 'exit 0, VST3 whole, VST2 whole + mine.txt = old' (Install)
    Assert-Equal 'and is removed by its own uninstaller' 'Another.dll, unins000.exe' ((Get-ChildItem -LiteralPath $elsewhere).Name -join ', ')
}

function Test-Runtimes
{
    New-Setup '/DIncludeVst2', '/DForcePrerequisites'
    $vc, $net = ' VC_redist.x64', ' windowsdesktop-runtime-win-x64'
    foreach ($case in @(
        @{ What = 'both runtimes are installed'; Wanted = "exit 0, VST3 whole, VST2 whole;$vc$net" }
        @{ What = 'a restart that the Visual C++ runtime wants is passed on'; Vc = 3010; Wanted = "exit 77, VST3 whole, VST2 whole;$vc$net" }
        @{ What = 'and one that .NET wants'; Net = 3010; Wanted = "exit 77, VST3 whole, VST2 whole;$vc$net" }
        @{ What = 'a newer Visual C++ runtime is good, too'; Vc = 1638; Wanted = "exit 0, VST3 whole, VST2 whole;$vc$net" }
        @{ What = 'one that fails stops setup before it changes anything'; Vc = 1603; Wanted = "exit 7, VST3 none, VST2 none;$vc" }
        @{ What = 'so does .NET'; Net = 1603; Wanted = "exit 7, VST3 none, VST2 none;$vc$net" }
        @{ What = 'and another installation that is running'; Vc = 1618; Wanted = "exit 7, VST3 none, VST2 none;$vc" }
        @{ What = 'the VST3 alone does not need the Visual C++ runtime'; Vc = 1603; Formats = 'vst3'; Wanted = "exit 0, VST3 whole, VST2 none;$net" }
    ))
    {
        [IO.File]::WriteAllText($started, '')
        [Environment]::SetEnvironmentVariable('VC_redist.x64', [int]$case.Vc)
        [Environment]::SetEnvironmentVariable('windowsdesktop-runtime-win-x64', [int]$case.Net)
        Assert-Equal $case.What $case.Wanted "$(Install $(if ($case.Formats) { $case.Formats } else { 'vst3', 'vst2' }));$([IO.File]::ReadAllText($started))"
        if (Test-Path -LiteralPath $uninstaller)
        {
            [void](Uninstall)
        }
    }
}

function Test-Open([string]$format, [string]$file)
{
    New-Setup '/DIncludeVst2'
    [void](Install 'vst3', 'vst2')
    foreach ($installed in (Get-ChildItem -LiteralPath $folders.VST3, $folders.VST2 -Recurse -File))
    {
        [IO.File]::WriteAllText($installed.FullName, 'as it was')
    }
    $before = "$(Read-Folder $box)"
    $wanted = "with the $format open"
    $open = [IO.File]::Open((Join-Path $folders[$format] $file), 'Open', 'Read', 'Read')    # as Windows holds a loaded DLL
    try
    {
        Assert-Equal "$wanted setup gives up" 'exit 7' ((Install 'vst3', 'vst2') -replace ',.*')
        Assert-Equal 'and changes nothing' $before "$(Read-Folder $box)"
        Assert-Equal 'nor does it remove a format' 'exit 7' ((Install $(if ($format -eq 'VST3') { 'vst2' } else { 'vst3' })) -replace ',.*')
        Assert-Equal 'which it leaves whole' $before "$(Read-Folder $box)"
        Assert-Equal 'the uninstaller gives up, too' 'exit 1' ((Uninstall) -replace ',.*')
        Assert-Equal 'and changes nothing, either' $before "$(Read-Folder $box)"
    }
    finally
    {
        $open.Dispose()
    }
    Assert-Equal "with the $format closed setup goes on" 'exit 0, VST3 whole, VST2 whole' (Install)
    Assert-Equal 'and so does the uninstaller' 'exit 0, VST3 none, VST2 none' (Uninstall)
}

function Test-OpenVst3
{
    Test-Open 'VST3' 'Contents\x86_64-win\EmptySpace.vst3'
}

function Test-OpenVst2
{
    # Not the file a host loads first: .NET stays in the host with the others when that one is let go.
    Test-Open 'VST2' 'EmptySpace.Plugin.net.vst2'
}

function Test-NoVst2
{
    New-Setup
    foreach ($file in $files.VST2)
    {
        Write-File (Join-Path $folders.VST2 $file) "VST2 $file"
    }
    Assert-Equal 'an installer without the VST2 leaves an installed one alone' 'exit 0, VST3 whole, VST2 whole' (Install)
    Assert-Equal 'its uninstaller, too' 'exit 0, VST3 none, VST2 whole' (Uninstall)
    Assert-Equal 'and it says what it is' 'EmptySpace reverb - VST3 plugin installer' (Get-Item (Join-Path $work 'setup.exe')).VersionInfo.FileDescription.Trim()
}

exit (Invoke-Parts $PSCommandPath ('Formats', 'Ticks', 'First', 'Runtimes', 'OpenVst3', 'OpenVst2', 'NoVst2') $Part ('-Iscc', $Iscc))
