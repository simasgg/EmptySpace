<#
.SYNOPSIS
    Tries the steps of build-release.ps1 that can go wrong without a word, with what they are there
    for, in temporary folders and in under a minute.

.DESCRIPTION
    Downloads:  a server on this machine breaks off, sends something unsigned, or sends a file that
                carries Microsoft's signature; only the last one gets the prerequisite's name, and a
                damaged file from an earlier run is not used. A newer one than the cached is a
                warning. With Inno Setup, a valid signature that is not Microsoft's is refused too.
    Files:      a managed file that was not compiled ahead of time is found among others, and named; so
                is one that holds a path of this computer; two builds of the audio core stop the
                release. Needs the .NET 10 runtime under Program Files, as the plugins do.
    Signing:    a stand-in for the sign tool, in a folder with a space in its name, is started by the
                script and by Inno Setup, however the command names it; one that signs nothing is noticed.
    Zips:       a portable zip, packed as in a release, holds the plugin in its folder, the licences in
                that, the text about the prerequisites beside it, no debug symbols, and forward slashes.
    Notes:      the release text is the lead of that version in CHANGELOG.md, and names the commit.
    Loading:    Test-PluginLoad.ps1 passes the Release plugins in a folder with an odd name, and not one
                with a file missing, too many or damaged; one that hangs is stopped. Left out without
                a Release build.

    The parts run at the same time. Exit code 1 when something did not do what it should.

.PARAMETER Iscc
    Inno Setup's compiler, if it is not where it is usually installed. Without one, what needs it is left out.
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

function Test-Downloads
{
    $signed = Join-Path $env:WINDIR 'System32\where.exe'
    $listener = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $address = "http://127.0.0.1:$($listener.LocalEndpoint.Port)"
    $server = [PowerShell]::Create().AddScript({
        param($listener, $signed)
        $good = [IO.File]::ReadAllBytes($signed)
        while ($true)
        {
            $client = $listener.AcceptTcpClient()
            $stream = $client.GetStream()
            $reader = New-Object IO.StreamReader $stream
            $request = $reader.ReadLine()
            while ($reader.ReadLine())
            {
            }
            $length = 10MB
            $body = New-Object byte[] 1MB
            if ($request -match '/unsigned')
            {
                $length = $body.Length
            }
            elseif ($request -match '/good')
            {
                $body = $good
                $length = $good.Length
            }
            $head = [Text.Encoding]::ASCII.GetBytes("HTTP/1.1 200 OK`r`nContent-Length: $length`r`nConnection: close`r`n`r`n")
            $stream.Write($head, 0, $head.Length)
            if ($request -notmatch '^HEAD')
            {
                $stream.Write($body, 0, $body.Length)
            }
            $stream.Flush()
            $client.Close()
        }
    }).AddArgument($listener).AddArgument($signed)
    [void]$server.BeginInvoke()
    try
    {
        $folder = New-Folder (Join-Path $work 'redist')
        $target = Join-Path $folder 'runtime.exe'
        $package = { param($path) @{ Name = 'runtime.exe'; Url = "$address/$path"; What = 'stand-in' } }

        Assert-Throws 'a download that breaks off fails' 'broke off after 1048576 of 10485760' { Save-Prerequisite (& $package 'cut') $folder 3>$null 6>$null }
        Assert-Throws 'a download nobody has signed fails' 'no valid Microsoft signature' { Save-Prerequisite (& $package 'unsigned') $folder 3>$null 6>$null }
        Write-Result (-not (Get-ChildItem $folder)) 'neither leaves a file behind'

        [IO.File]::WriteAllBytes($target, [IO.File]::ReadAllBytes($signed)[0..20000])
        Assert-Throws 'a damaged file from an earlier run is not used' 'or damaged' { Save-Prerequisite (& $package 'good') $folder -SkipDownload 3>$null 6>$null }
        Save-Prerequisite (& $package 'good') $folder 3>$null 6>$null
        Write-Result ((Get-FileHash $target).Hash -eq (Get-FileHash $signed).Hash) 'but fetched again'

        Assert-Equal 'the newest one is used without a word' '' (Save-Prerequisite (& $package 'good') $folder 3>&1 6>$null)
        $said = Save-Prerequisite (& $package 'unsigned') $folder 3>&1 6>$null
        Write-Result ("$said" -match 'has a newer stand-in' -and (Get-FileHash $target).Hash -eq (Get-FileHash $signed).Hash) 'an older one is used with a warning'
        Assert-Equal 'which -SkipDownload does not look for' '' (Save-Prerequisite (& $package 'unsigned') $folder -SkipDownload 3>&1 6>$null)
        Assert-Throws 'a refresh that breaks off fails' 'broke off' { Save-Prerequisite (& $package 'cut') $folder -Refresh 3>$null 6>$null }
        Write-Result ((Test-Path $target) -and (Test-MicrosoftSigned $target)) 'and keeps the good file'
        if ($Iscc)
        {
            $signature = Get-AuthenticodeSignature $Iscc
            Write-Result ($signature.Status -eq 'Valid' -and -not (Test-MicrosoftSigned $Iscc)) 'a valid signature of somebody else is not enough'
        }
        else
        {
            Write-Host '    left out: a valid signature of somebody else (no Inno Setup)'
        }

        $listener.Stop()
        $said = Save-Prerequisite (& $package 'good') $folder 6>&1
        Write-Result ("$said" -match 'not known') 'without a network the cached one is used'
    }
    finally
    {
        $listener.Stop()
        $server.Stop()
        $server.Dispose()
    }
}

function Test-Files
{
    $folder = New-Folder (Join-Path $work 'plugin [1]\inner')
    $plugin = Split-Path $folder
    $runtime = Get-ChildItem (Join-Path $env:ProgramFiles 'dotnet\shared\Microsoft.NETCore.App\10.*\System.Linq.dll') | Select-Object -Last 1
    $samples = [ordered]@{
        (Join-Path $env:WINDIR 'System32\where.exe') = 'nothing'
        $runtime.FullName                            = 'machine code'
        [PSObject].Assembly.Location                 = 'IL'
    }
    foreach ($sample in $samples.Keys)
    {
        Assert-Equal "$(Split-Path $sample -Leaf) has $($samples[$sample])" $samples[$sample] (Get-ManagedCode $sample)
        [IO.File]::Copy($sample, (Join-Path $folder (Split-Path $sample -Leaf)))
    }
    [IO.File]::WriteAllText((Join-Path $folder 'notes.txt'), 'no program')
    [IO.File]::WriteAllText((Join-Path $folder 'MZ.txt'), 'MZ' + ' ' * 1000)
    Assert-Precompiled $plugin
    Write-Result $true 'a folder without anything to compile passes, with a file of Microsoft''s in it'

    $forgotten = Join-Path $work 'Forgotten.dll'
    Add-Type -TypeDefinition 'public class Forgotten { }' -OutputAssembly $forgotten
    [IO.File]::Copy($forgotten, (Join-Path $folder 'Forgotten.dll'))
    Assert-Throws 'a file that was forgotten stops the release' 'targets\): Forgotten\.dll$' { Assert-Precompiled $plugin }

    $own = 'C:\Users\somebody\Source'
    Assert-NoOwnPath $plugin $own
    Write-Result $true 'files without a path of this computer pass'
    foreach ($encoding in 'UTF8', 'Unicode')
    {
        [IO.File]::WriteAllBytes((Join-Path $folder 'Told.dll'), [byte[]](0xFF, 0x00, 0x81) + [Text.Encoding]::$encoding.GetBytes('c:\users\somebody\source\EmptySpace.pdb'))
        Assert-Throws "one with it in $encoding stops the release" '^Told\.dll names' { Assert-NoOwnPath $plugin 'D:\elsewhere', $own }
    }

    $bundle = New-Folder (Join-Path $work 'EmptySpace.vst3\Contents\x86_64-win')
    $vst2 = New-Folder (Join-Path $work 'vst2')
    foreach ($place in $bundle, $vst2)
    {
        [IO.File]::WriteAllText((Join-Path $place 'EmptySpace.Dsp.dll'), 'the core')
        [IO.File]::WriteAllText((Join-Path $place 'EmptySpace.Ui.dll'), 'the panel')
    }
    Assert-SameCore (Join-Path $work 'EmptySpace.vst3') $vst2
    Write-Result $true 'one core in both plugins passes'
    [IO.File]::WriteAllText((Join-Path $vst2 'EmptySpace.Ui.dll'), 'another panel')
    Assert-Throws 'two builds of the panel stop the release' 'builds of EmptySpace\.Ui\.dll' { Assert-SameCore (Join-Path $work 'EmptySpace.vst3') $vst2 }
}

function Test-Signing
{
    # The stand-in is cmd.exe under another name, told to note the file in a log.
    $folder = New-Folder (Join-Path $work 'sign tool')
    $tool = Join-Path $folder 'fakesign.exe'
    Copy-Item (Join-Path $env:WINDIR 'System32\cmd.exe') $tool
    Copy-Item (Join-Path $env:WINDIR 'System32\where.exe') (Join-Path $work 'sign.exe')    # Windows starts this for a path without its quotes
    $log = Join-Path $work 'signed.txt'
    $file = Join-Path (New-Folder (Join-Path $work 'to sign')) 'EmptySpace $q.dll'
    [IO.File]::WriteAllText($file, 'x')
    $rest = "/c echo SIGNED `$f>>`"$log`""
    $env:PATH = "$folder;$env:PATH"
    Set-Location -LiteralPath $folder
    foreach ($command in "`"$tool`" $rest", "& `"$tool`" $rest", "& '$tool' $rest", "fakesign $rest", ".\fakesign.exe $rest", "fakesign.exe $($rest.Replace('$f', '"$f"'))")
    {
        $shown = $command.Substring(0, $command.IndexOf(' /c')).Replace($work, '...') + $(if ($command.Contains('"$f"')) { ' "$f"' })
        Remove-Item $log -ErrorAction SilentlyContinue
        Invoke-SignTool (Read-SignCommand $command) $file
        Assert-Equal "the script signs with  $shown" "SIGNED `"$file`"" (Get-Content $log -ErrorAction SilentlyContinue)
        if ($Iscc)
        {
            Remove-Item $log -ErrorAction SilentlyContinue
            $probe = Join-Path $work 'probe.iss'
            Set-Content $probe "[Setup]`nAppName=probe`nAppVersion=1`nDefaultDirName={tmp}`nOutputDir=$work\probe`nSignTool=emptyspace`nSignToolRetryCount=0`n" -Encoding ASCII
            # It ends in an error, since the stand-in leaves no signature; what counts is that it ran.
            $ErrorActionPreference = 'Continue'
            & $Iscc '/Q' "/Semptyspace=$(Get-InnoSignCommand (Read-SignCommand $command))" $probe 2>&1 | Out-Null
            $ErrorActionPreference = 'Stop'
            Write-Result ([bool]((Get-Content $log -ErrorAction SilentlyContinue | Select-Object -First 1) -like 'SIGNED "*"')) "Inno Setup signs with  $shown"
        }
    }
    if (-not $Iscc)
    {
        Write-Host '    left out: signing by Inno Setup (there is none)'
    }
    Assert-Throws 'a tool that fails stops the release' 'exit code 7' { Invoke-SignTool (Read-SignCommand "`"$tool`" /c exit 7 `$f") $file }
    Assert-Throws 'a tool that ends well and signs nothing does, too' 'no whole signature' { Test-SignCommand (Read-SignCommand "fakesign $rest") }
    Assert-Signed (Join-Path $env:WINDIR 'System32\where.exe')
    Write-Result $true 'a signed file passes'
    Assert-Throws 'a command without $f is refused' 'has no \$f' { Read-SignCommand "`"$tool`" /c echo" }
    Assert-Throws 'a tool that is not there is refused' 'was not found' { Read-SignCommand '"C:\no such\signtool.exe" sign $f' }
}

function Test-Zips
{
    $plugin = Join-Path $work 'bundle [1]'
    New-Folder (Join-Path $plugin 'Contents') | Out-Null
    [IO.File]::WriteAllText((Join-Path $plugin 'Contents\EmptySpace.dll'), 'the plugin')
    [IO.File]::WriteAllText((Join-Path $plugin 'Contents\EmptySpace.pdb'), 'its symbols')
    $texts = (Get-ChildItem -LiteralPath (Join-Path $root 'installer\licenses')).Name
    foreach ($format in 'VST3', 'VST2')
    {
        $folder, $licenses = if ($format -eq 'VST3') { 'EmptySpace.vst3', 'Contents/Resources/Licenses' } else { 'EmptySpace', 'Licenses' }
        $expected = @('READ ME FIRST.txt', "$folder/Contents/EmptySpace.dll") + ($texts | ForEach-Object { "$folder/$licenses/$_" })
        $path = Join-Path $work "$format.zip"
        [IO.File]::WriteAllText($path, 'an older one')
        New-PortableZip $path $format $plugin
        $zip = [IO.Compression.ZipFile]::OpenRead($path)
        $wrong = Compare-Object $expected $zip.Entries.FullName | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" }
        $zip.Dispose()
        Write-Result (-not $wrong) "the $format zip holds the plugin in $folder with $($texts.Count) licences, and the text beside it $($wrong -join ', ')"
    }
}

function Test-Notes
{
    $changelog = Join-Path $work 'CHANGELOG.md'
    [IO.File]::WriteAllText($changelog, "# Changelog`n`nAbout it.`n`n## 1.2.0 - today`n`n**The lead.** $([char]0x2014)`n`n- One`n`n### Fixed`n`n- Two`n`n## [1.1.0]`n`nThe first.`n`n## 1.0.0`n`n### Added`n`n- All`n")
    Assert-Equal 'the notes are the text above the first ### heading' "**The lead.** $([char]0x2014)`n`n- One" (Get-ReleaseLead $changelog '1.2.0')
    Assert-Equal 'of the version alone, in brackets, too' 'The first.' (Get-ReleaseLead $changelog '1.1.0')
    foreach ($version in '1.0.0', '1.2', '1.3.0')
    {
        Assert-Equal "there is nothing to say about $version" '' (Get-ReleaseLead $changelog $version)
    }
    Assert-Equal 'nor without a changelog' '' (Get-ReleaseLead (Join-Path $work 'no such.md') '1.2.0')

    if (-not (Get-Command git -CommandType Application -ErrorAction SilentlyContinue))
    {
        Write-Host '    left out: the commit (there is no git)'
        return
    }
    $repository = New-Folder (Join-Path $work 'repository')
    Assert-Equal 'a copy without a repository names no commit' '' (Get-Source $repository)
    $file = Join-Path $repository 'a.txt'
    [IO.File]::WriteAllText($file, 'a')
    & git -C $repository -c init.defaultBranch=main init --quiet
    & git -C $repository -c core.safecrlf=false add -A
    & git -C $repository -c user.name=test -c user.email=test@example.invalid -c commit.gpgsign=false commit --quiet -m start
    Write-Result ((Get-Source $repository) -match '^commit [0-9a-f]{7,}$') 'a release is built from its commit'
    [IO.File]::WriteAllText($file, 'b')
    Write-Result ((Get-Source $repository) -match '^commit [0-9a-f]{7,} and changes that are not in it$') 'or from more than that'
}

function Test-Loading
{
    $built = @{
        'EmptySpace.vst3' = Join-Path $root 'EmptySpace.Vst3\bin\x64\Release\net10.0-windows\deploy\EmptySpace.vst3'
        'EmptySpace'      = Join-Path $root 'EmptySpace.Vst2\bin\x64\Release\net10.0-windows\deploy'
    }
    if ($built.Values | Where-Object { -not (Test-Path -LiteralPath $_) })
    {
        Write-Host '    left out: loading the plugins (there is no Release build)'
        return
    }
    function New-Copy([string]$name)
    {
        $folder = Join-Path $work $name
        foreach ($plugin in $built.Keys)
        {
            robocopy $built[$plugin] (Join-Path $folder $plugin) /E /NFL /NDL /NJH /NJS | Out-Null
        }
        return $folder
    }

    # Letters of two languages, brackets and a space. This file is ASCII, for Windows PowerShell.
    $good = New-Copy "$([char]0x161)al$([char]0xFC) [1] x"
    $short = New-Copy 'short'
    Remove-Item "$short\EmptySpace\Microsoft.Extensions.Options.dll", "$short\EmptySpace.vst3\Contents\x86_64-win\NPlug.dll"
    $foreign = New-Copy 'foreign'
    Set-Content "$foreign\EmptySpace\old.dll" 'x'
    $damaged = New-Copy 'damaged'
    Set-Content "$damaged\EmptySpace\EmptySpace.Dsp.dll" 'x'
    $vst3, $vst2 = 'EmptySpace.vst3', 'EmptySpace\EmptySpace.Plugin.dll'
    # Two of VST.NET's bridges in one process hang.
    $two = "$good\$vst2|$(Join-Path $built['EmptySpace'] 'EmptySpace.Plugin.dll')"
    $checks = @(
        @{ What = 'both plugins load from a folder with an odd name'; Dll = "$good\$vst3|$good\$vst2"; Exit = 0; Says = 'PASS - \d+ tests of the validator.*PASS - 14 parameters' }
        @{ What = 'a file that is missing is named'; Dll = "$short\$vst3|$short\$vst2"; Exit = 1; Says = 'missing: \S+NPlug\.dll.*missing: Microsoft\.Extensions\.Options\.dll' }
        @{ What = 'and one too many, with -Exact'; Dll = "$foreign\$vst2"; More = '-Exact'; Exit = 1; Says = 'not a part of it: old\.dll' }
        @{ What = 'a damaged one ends the test with what VST.NET says'; Dll = "$damaged\$vst2"; Exit = 1; Says = 'FAIL - .*EmptySpace\.Dsp' }
        @{ What = 'a plugin that hangs is stopped'; Dll = $two; More = '-SameProcess', '-TimeLimit', '10'; Exit = 1; Says = 'no answer in 10 s' }
    )
    foreach ($check in $checks)
    {
        $check.Output = Join-Path $work "load $($checks.IndexOf($check)).txt"
        $check.Process = Start-Script $check.Output (Join-Path $PSScriptRoot 'Test-PluginLoad.ps1') (@('-ReportFolder', $work, '-Dll', $check.Dll) + $check.More)
    }
    foreach ($check in $checks)
    {
        $said = (Wait-Script $check.Process $check.Output) -join ' '
        $good = $check.Process.ExitCode -eq $check.Exit -and $said -match $check.Says
        Write-Result $good "$($check.What)$(if (-not $good) { ": exit $($check.Process.ExitCode), $said" })"
    }
}

exit (Invoke-Parts $PSCommandPath ('Downloads', 'Files', 'Signing', 'Zips', 'Notes', 'Loading') $Part $(if ($Iscc) { '-Iscc', $Iscc }))
