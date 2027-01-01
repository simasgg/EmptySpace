<#
.SYNOPSIS
    Builds the EmptySpace release artifacts: the end-user installer, the portable zips and the
    release notes.

.DESCRIPTION
    1. Looks at what would stop it later: the version, the .NET SDK, Inno Setup, the sign command and
       the CHANGELOG.md section of the version.
    2. Builds the solution for x64 Release, once and from nothing - the build lays out the VST2 deploy
       folder and the VST3 bundle, and compiles their managed files ahead of time (ReadyToRun.targets).
       A warning stops the release, and so does a file that was left out of that, one that names a
       folder of this computer, or two builds of the audio core.
    3. Tests that build: the test suites (Steinberg's VST3 validator included), the panel alone
       (EmptySpace.EditorPreview --smoke), both plugins natively with tools\Test-PluginLoad.ps1, each on
       its own and both in one process, this script's own checks with what they are there for
       (tools\Test-Release.ps1), and the installer with stand-ins for Microsoft's runtimes and for
       EmptySpace 1.1 (tools\Test-Installer.ps1).
    4. With -SignCommand, signs our binaries (the installer is signed as ISCC writes it).
    5. Downloads the bundled prerequisites into installer\redist (cached; gitignored). A download or
       a cached copy without Microsoft's signature is not used, and it says when Microsoft has a newer one.
    6. Compiles installer\EmptySpace.iss with Inno Setup 6.
    7. Packs the portable zips (VST3, VST2), each with the licences and a text that says what the
       plugin needs (installer\portable).
    8. Writes RELEASE-NOTES-<version>.md, the text for the GitHub release: the lead of the version's
       CHANGELOG.md section (the text above its first ### heading; the ### sections under it are
       the full record and stay out), then the files with their sizes and SHA-256 hashes, and what they
       were built from.
    9. With -TestInstall, installs a sandboxed variant of the installer silently into a temporary
       folder and uninstalls it again.

    Output lands in dist\<version>\, one folder per version, and only when all of this went well: until
    then it is in dist\partial-<version>. The version comes from <Version> in Directory.Build.props, the
    single place it is set.

.PARAMETER TestInstall
    Installs without elevation and into a temporary folder: on a computer without EmptySpace, over what
    a 1.1 install leaves, and with the VST2 unticked. Each time it checks what is there and what is gone, loads the
    installed plugins, uninstalls (also when a check failed) and checks that nothing is left. Microsoft's
    installers are not started.

.PARAMETER SkipTests
    Leaves out step 3.

.PARAMETER SkipZip
    Leaves out the portable zips.

.PARAMETER NoVst2
    Leaves the VST2 plugin out of the installer and the zips: only the VST3 ships.

.PARAMETER SkipDownload
    Stays off the network: takes the two redistributables that are cached in installer\redist.

.PARAMETER RefreshDownloads
    Downloads the two redistributables again instead of using the cached copies (after Microsoft
    ships a newer runtime).

.PARAMETER SignCommand
    Signs our binaries and the installer with Authenticode: a command line in single quotes, with $f where
    the file name goes, for example
    'signtool sign /fd sha256 /tr http://timestamp.digicert.com /td sha256 /a $f'
    A program with spaces in its path goes into double quotes: '"C:\Program Files (x86)\...\signtool.exe" sign ... $f'
    Without it the release is unsigned and SmartScreen warns on first run.

.EXAMPLE
    .\build-release.ps1 -TestInstall
    .\build-release.ps1 -RefreshDownloads -TestInstall
    .\build-release.ps1 -SkipDownload -SkipTests     # reuse installer\redist, skip the tests
#>
[CmdletBinding()]
param(
    [switch]$SkipDownload,
    [switch]$RefreshDownloads,
    [switch]$SkipTests,
    [switch]$SkipZip,
    [switch]$NoVst2,
    [switch]$TestInstall,
    [string]$SignCommand
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$includeVst2 = -not $NoVst2

$solution     = Join-Path $root 'EmptySpace.slnx'
$vst3Bundle   = Join-Path $root 'EmptySpace.Vst3\bin\x64\Release\net10.0-windows\deploy\EmptySpace.vst3'
$vst2Deploy   = Join-Path $root 'EmptySpace.Vst2\bin\x64\Release\net10.0-windows\deploy'
$vst2Bridge   = Join-Path $vst2Deploy 'EmptySpace.Plugin.dll'
$preview      = Join-Path $root 'EmptySpace.EditorPreview\bin\x64\Release\net10.0-windows\EmptySpace.EditorPreview.dll'
$installerDir = Join-Path $root 'installer'
$issFile      = Join-Path $installerDir 'EmptySpace.iss'
$licensesDir  = Join-Path $installerDir 'licenses'
$redistDir    = Join-Path $installerDir 'redist'
$distRoot     = Join-Path $root 'dist'
$changelog    = Join-Path $root 'CHANGELOG.md'
$ps51         = "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe"
$plugins      = @($vst3Bundle) + $(if ($includeVst2) { @($vst2Bridge) } else { @() })
$folders      = @($vst3Bundle) + $(if ($includeVst2) { @($vst2Deploy) } else { @() })

. (Join-Path $root 'tools\Release.ps1')

# Prerequisites bundled into the installer. Both are permanent Microsoft "latest" redirects.
$dotNetRuntime = @{
    Name = 'windowsdesktop-runtime-win-x64.exe'
    Url  = 'https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe'
    What = '.NET 10 Desktop Runtime (x64)'
}
# The v14 channel, not Visual Studio 2022's (aka.ms/vs/17 still serves 14.44): VST.NET's
# bridge is linked with the 14.5x toolset and needs a runtime at least that new.
$vcRuntime = @{
    Name = 'VC_redist.x64.exe'
    Url  = 'https://aka.ms/vc14/vc_redist.x64.exe'
    What = 'Visual C++ v14 Redistributable (x64)'
}
$prerequisites = @($dotNetRuntime) + $(if ($includeVst2) { @($vcRuntime) } else { @() })

function Write-Step($message)
{
    Write-Host ''
    Write-Host "==> $message" -ForegroundColor Cyan
}

function Invoke-Checked([string]$what, [scriptblock]$command)
{
    & $command
    if ($LASTEXITCODE -ne 0)
    {
        throw "$what failed with exit code $LASTEXITCODE."
    }
}

function Remove-Folder([string]$path)
{
    if (Test-Path -LiteralPath $path)
    {
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}

# The SDK may be a user-local install that is not on PATH, and a machine-wide dotnet.exe may be a
# runtime-only muxer: take the first candidate that actually has a .NET 10 SDK.
function Find-Dotnet
{
    $candidates = @()
    if ($env:DOTNET_ROOT)
    {
        $candidates += Join-Path $env:DOTNET_ROOT 'dotnet.exe'
    }
    $onPath = Get-Command dotnet.exe -ErrorAction SilentlyContinue
    if ($onPath)
    {
        $candidates += $onPath.Source
    }
    $candidates += Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'
    $candidates += Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'

    foreach ($candidate in $candidates)
    {
        if (-not (Test-Path -LiteralPath $candidate))
        {
            continue
        }
        $sdks = & $candidate --list-sdks 2>$null
        if ($sdks | Where-Object { $_ -match '^10\.' })
        {
            return $candidate
        }
    }
    throw 'No .NET 10 SDK found (looked at DOTNET_ROOT, PATH, %USERPROFILE%\.dotnet and Program Files).'
}

# Every file in the plugins' folders has to be one that belongs there. A new one is a reminder: its licence goes
# into installer\licenses, and its name into tools\Test-PluginLoad.ps1.
function Invoke-LoadTest([string]$what, [string[]]$paths, [string]$reports = $env:TEMP, [switch]$SameProcess)
{
    $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $root 'tools\Test-PluginLoad.ps1'), '-Dll', ($paths -join '|'), '-Exact', '-ReportFolder', $reports)
    if ($SameProcess)
    {
        $arguments += '-SameProcess'
    }
    Invoke-Checked $what { & $ps51 @arguments }
}

# --- 1. what would stop it later ----------------------------------------------------------------

[xml]$props = Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props')
$version = "$(($props.Project.PropertyGroup.Version | Where-Object { $_ }) | Select-Object -First 1)".Trim()
# A VST2 host gets one digit for each part after the first.
if ($version -notmatch '^\d+\.\d\.\d$')
{
    throw "<Version> in Directory.Build.props is '$version'. It needs three numbers, the last two of one digit each: 1.2.0."
}
$dotnet = Find-Dotnet
$iscc = Find-Iscc
if (-not $iscc)
{
    throw 'Inno Setup 6 not found. Install it with:  winget install --id JRSoftware.InnoSetup -e'
}
$sign = if ($SignCommand) { Read-SignCommand $SignCommand } else { $null }
if ($sign)
{
    Test-SignCommand $sign
}
$lead = Get-ReleaseLead $changelog $version
$source = Get-Source $root
Write-Step "Building EmptySpace $version$(if ($source) { " from $source" })  (dotnet: $dotnet)"
if (-not $lead)
{
    Write-Warning "CHANGELOG.md has no section for $version, or no text above its first ### heading: the release notes will say nothing about it."
}

# --- 2. build -------------------------------------------------------------------------------------

Write-Step 'Building the solution (x64 Release)'
Remove-Folder (Split-Path (Split-Path $vst3Bundle))
Remove-Folder (Split-Path $vst2Deploy)
# NU1900: without a network nobody can say whether a package has a known hole. A known hole is a warning of its own.
Invoke-Checked 'dotnet build' { & $dotnet build $solution -c Release --no-incremental --nologo -v minimal -warnaserror -warnnotaserror:NU1900 }

foreach ($folder in $folders)
{
    Assert-Precompiled $folder
    Assert-NoOwnPath $folder $root, $env:USERPROFILE
    $files = Get-ChildItem -LiteralPath $folder -Recurse -File
    Write-Host ("    {0,-70} {1,3} files, {2}" -f $folder.Substring($root.Length + 1), $files.Count, (Format-Size ($files | Measure-Object -Property Length -Sum).Sum))
}
Assert-SameCore $vst3Bundle $vst2Deploy

# --- 3. tests -------------------------------------------------------------------------------------

if (-not $SkipTests)
{
    Write-Step 'Running the test suites'
    # What was built, and nothing built again: that would replace the plugins' files with ones nobody has tested.
    Invoke-Checked 'dotnet test' { & $dotnet test $solution -c Release --no-build --nologo -v quiet }

    Write-Step 'Opening the panel (EmptySpace.EditorPreview --smoke)'
    Invoke-Checked 'EmptySpace.EditorPreview' { & $dotnet $preview --smoke }

    Write-Step 'Loading the Release plugins natively (tools\Test-PluginLoad.ps1)'
    Invoke-LoadTest 'Test-PluginLoad' $plugins
    if ($includeVst2)
    {
        Invoke-LoadTest 'Test-PluginLoad (both formats in one process)' $plugins -SameProcess
    }

    foreach ($trial in 'Test-Release', 'Test-Installer')
    {
        Write-Step "Trying $(if ($trial -eq 'Test-Release') { 'the checks of this script' } else { 'the installer with stand-ins' }) (tools\$trial.ps1)"
        Invoke-Checked $trial { & $ps51 -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "tools\$trial.ps1") -Iscc $iscc }
    }
}

# --- 4. sign --------------------------------------------------------------------------------------

if ($sign)
{
    # Our assemblies and the plugin entry points named after us; third-party DLLs stay as their vendors shipped them.
    Write-Step 'Signing our binaries'
    foreach ($file in ($folders | ForEach-Object { Get-ChildItem -LiteralPath $_ -Recurse -File } | Where-Object { $_.Name -like 'EmptySpace*' -and $_.Extension -in '.dll', '.vst3', '.vst2' }))
    {
        Write-Host "    sign     $($file.Name)"
        Invoke-SignTool $sign $file.FullName
        Assert-Signed $file.FullName
    }
}

# --- 5. prerequisites -----------------------------------------------------------------------------

Write-Step 'Preparing bundled prerequisites'
[IO.Directory]::CreateDirectory($redistDir) | Out-Null
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
foreach ($prerequisite in $prerequisites)
{
    Save-Prerequisite $prerequisite $redistDir -Refresh:$RefreshDownloads -SkipDownload:$SkipDownload
}

$stage = Join-Path $distRoot "partial-$version"
$sandbox = Join-Path ([IO.Path]::GetTempPath()) ('emptyspace-install-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
Remove-Folder $stage
[IO.Directory]::CreateDirectory($stage) | Out-Null
try
{
    # --- 6. installer -----------------------------------------------------------------------------

    Write-Step 'Compiling the installer'
    $defines = @(
        "/DAppVersion=$version",
        "/DVst3Bundle=$vst3Bundle",
        "/DVst2Dir=$vst2Deploy",
        "/DLicensesDir=$licensesDir",
        "/DRedistDir=$redistDir"
    )
    if ($includeVst2)
    {
        $defines += '/DIncludeVst2'
    }

    # The sign tool's name and its command travel together, and only to the real installer: the
    # sandboxed build for -TestInstall is never signed.
    $signArguments = if ($sign) { @('/DSignTool=emptyspace', "/Semptyspace=$(Get-InnoSignCommand $sign)") } else { @() }
    Invoke-Checked 'ISCC' { & $iscc '/Q' @defines @signArguments "/DOutputDir=$stage" $issFile }
    $setupExe = Join-Path $stage "EmptySpace-$version-Setup.exe"
    if ($sign)
    {
        Assert-Signed $setupExe
    }

    # --- 7. portable zips -------------------------------------------------------------------------

    if (-not $SkipZip)
    {
        Write-Step 'Packing the portable zips'
        New-PortableZip (Join-Path $stage "EmptySpace-$version-VST3-portable.zip") 'VST3' $vst3Bundle
        if ($includeVst2)
        {
            New-PortableZip (Join-Path $stage "EmptySpace-$version-VST2-portable.zip") 'VST2' $vst2Deploy
        }
    }

    # --- 8. release notes -------------------------------------------------------------------------

    Write-Step 'Writing the release notes'
    $table = @('', '## Files', '', '| File | Size | SHA-256 |', '|---|---|---|')
    foreach ($artifact in (Get-ChildItem -LiteralPath $stage -File | Sort-Object Name))
    {
        $hash = (Get-FileHash -LiteralPath $artifact.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        $table += "| ``$($artifact.Name)`` | $(Format-Size $artifact.Length) | ``$hash`` |"
    }
    $brought = $prerequisites | ForEach-Object { "$($_.What) $((Get-Item -LiteralPath (Join-Path $redistDir $_.Name)).VersionInfo.FileVersion.Trim())" }
    $table += '', "Built$(if ($source) { " from $source" }) with .NET SDK $(& $dotnet --version). The installer brings $($brought -join ' and ')."
    $notes = $(if ($lead) { $lead } else { "EmptySpace $version" }) + "`n" + ($table -join "`n") + "`n"
    [IO.File]::WriteAllText((Join-Path $stage "RELEASE-NOTES-$version.md"), $notes, (New-Object Text.UTF8Encoding $false))

    # --- 9. sandboxed install test ----------------------------------------------------------------

    if ($TestInstall)
    {
        Write-Step 'Testing the installer in a sandbox'
        $setupFolder = Join-Path $sandbox 'setup'
        $box = Join-Path $sandbox 'box'
        [IO.Directory]::CreateDirectory($setupFolder) | Out-Null
        Invoke-Checked 'ISCC (sandbox)' { & $iscc '/Q' @defines "/DSandbox=$box" "/DOutputDir=$setupFolder" '/Fsetup' $issFile }

        $app = Join-Path $box 'Program Files\EmptySpace'
        $uninstaller = Join-Path $app 'unins000.exe'
        $installedBundle = Join-Path $box 'Common Files\VST3\EmptySpace.vst3'
        $installedVst2 = Join-Path $box 'Common Files\VST2\EmptySpace'
        $installedBridge = Join-Path $installedVst2 'EmptySpace.Plugin.dll'
        # What 1.1 leaves in the VST2 folder: the bridge, its own uninstaller, and here a file that no version has now.
        $first = $installedBridge, (Join-Path $installedVst2 'unins000.exe'), (Join-Path $installedVst2 'unins000.dat'), (Join-Path $installedVst2 'Microsoft.Extensions.Dropped.dll')

        $runs = @(@{ What = 'on a computer without EmptySpace'; Vst2 = $false })
        if ($includeVst2)
        {
            $runs += @{ What = 'over EmptySpace 1.1'; First = $true; Vst2 = $true }
            $runs += @{ What = 'over EmptySpace 1.1, with the VST2 unticked'; First = $true; Components = 'vst3'; Vst2 = $false }
        }
        foreach ($run in $runs)
        {
            Write-Host "    installing $($run.What)"
            if ($run.First)
            {
                [IO.Directory]::CreateDirectory($installedVst2) | Out-Null
                foreach ($file in $first)
                {
                    Set-Content -LiteralPath $file -Value 'left by EmptySpace 1.1'
                }
            }
            try
            {
                $log = Join-Path $setupFolder 'setup.log'
                $arguments = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"") + $(if ($run.Components) { @("/COMPONENTS=`"$($run.Components)`"") } else { @() })
                $process = Start-Process -FilePath (Join-Path $setupFolder 'setup.exe') -ArgumentList $arguments -Wait -PassThru
                if ($process.ExitCode -ne 0)
                {
                    Get-Content -LiteralPath $log -Tail 20 | Write-Host
                    throw "The sandboxed install failed with exit code $($process.ExitCode)."
                }
                if (-not (Test-Path -LiteralPath $uninstaller) -or -not (Test-Path -LiteralPath (Join-Path $app 'Licenses\THIRD-PARTY-NOTICES.txt')))
                {
                    throw 'The uninstaller or the licences were not installed.'
                }
                if ((Test-Path -LiteralPath $installedVst2) -ne $run.Vst2)
                {
                    throw "The VST2 folder is $(if ($run.Vst2) { 'missing' } else { 'there' })."
                }
                # -Exact: with a file missing or one too many, such as 1.1's, this fails.
                Invoke-LoadTest 'Test-PluginLoad (installed)' (@($installedBundle) + $(if ($run.Vst2) { @($installedBridge) } else { @() })) $setupFolder
            }
            finally
            {
                if (Test-Path -LiteralPath $uninstaller)
                {
                    # The uninstaller copies itself to %TEMP% and returns at once; wait for it to be done.
                    Start-Process -FilePath $uninstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait
                    $deadline = (Get-Date).AddSeconds(60)
                    while ((Test-Path -LiteralPath $app) -and (Get-Date) -lt $deadline)
                    {
                        Start-Sleep -Milliseconds 200
                    }
                }
            }
            # (It may take the whole sandbox along.)
            $left = @(Get-ChildItem -LiteralPath $box -Recurse -File -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName }) + @($app, $installedBundle, $installedVst2 | Where-Object { Test-Path -LiteralPath $_ })
            if ($left)
            {
                throw "The uninstaller left something behind: $(($left | Select-Object -First 5) -join ', ')"
            }
            Write-Host '    uninstalled, and nothing is left'
        }
    }

    # --- done: into its place ---------------------------------------------------------------------

    # What an earlier run left for this version goes. Anything else in the folder stays.
    $distDir = Join-Path $distRoot $version
    [IO.Directory]::CreateDirectory($distDir) | Out-Null
    Get-ChildItem -LiteralPath $distDir -File | Where-Object { $_.Name -like "EmptySpace-$version-*" -or $_.Name -eq "RELEASE-NOTES-$version.md" } | Remove-Item -Force
    Get-ChildItem -LiteralPath $stage -File | ForEach-Object { Move-Item -LiteralPath $_.FullName -Destination (Join-Path $distDir $_.Name) }
}
finally
{
    Remove-Folder $stage
    if (Test-Path -LiteralPath $sandbox)
    {
        Remove-Item -LiteralPath $sandbox -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Step "Done: $distDir"
Get-ChildItem -LiteralPath $distDir -File | ForEach-Object {
    Write-Host ("    {0}  ({1})" -f $_.Name, (Format-Size $_.Length))
}
foreach ($missing in @(if (-not $lead) { "the release notes say nothing about $version" }; if (-not $sign) { 'nothing is signed' }; if ($SkipTests) { 'nothing was tested' }; if (-not $TestInstall) { 'the installer was not tried (-TestInstall)' }; if ($source -like '*not in it') { 'there are changes that are not committed' }))
{
    Write-Warning $missing
}
Write-Host ''
Write-Host '    Upload these to:  https://github.com/simasgg/EmptySpace/releases' -ForegroundColor DarkGray
