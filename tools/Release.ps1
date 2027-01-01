<#
.SYNOPSIS
    The steps of build-release.ps1 that can go wrong without a word: fetching Microsoft's runtimes,
    what is in the plugins' files, signing, packing the zips and the text of the release. In a file of
    their own, so that Test-Release.ps1 can try them without building a release.
#>

Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

function Format-Size($bytes)
{
    return $(if ($bytes -lt 100KB) { '{0:N1} KB' -f ($bytes / 1KB) } else { '{0:N1} MB' -f ($bytes / 1MB) })
}

# Inno Setup's compiler, or nothing.
function Find-Iscc
{
    $folders = @("$env:LOCALAPPDATA\Programs\Inno Setup 6", "${env:ProgramFiles(x86)}\Inno Setup 6", "$env:ProgramFiles\Inno Setup 6")
    foreach ($key in 'HKCU:\Software', 'HKLM:\Software', 'HKLM:\Software\WOW6432Node')
    {
        $folders += (Get-ItemProperty "$key\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1" -ErrorAction SilentlyContinue).InstallLocation
    }
    return $folders | Where-Object { $_ } | ForEach-Object { Join-Path $_ 'ISCC.exe' } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}

function New-Request([string]$url)
{
    $request = [Net.WebRequest]::CreateHttp($url)
    $request.UserAgent = 'build-release'
    return $request
}

# Windows PowerShell's Invoke-WebRequest takes a connection that breaks off for the end of the file.
function Save-Download([string]$url, [string]$path)
{
    $response = (New-Request $url).GetResponse()
    try
    {
        $expected = $response.ContentLength
        $source = $response.GetResponseStream()
        $file = [IO.File]::Create($path)
        try
        {
            $source.CopyTo($file)
        }
        finally
        {
            $file.Dispose()
            $source.Dispose()
        }
    }
    finally
    {
        $response.Dispose()
    }

    $length = (Get-Item -LiteralPath $path).Length
    if ($expected -ge 0 -and $length -ne $expected)
    {
        throw "The download broke off after $length of $expected bytes: $url"
    }
}

function Test-MicrosoftSigned([string]$path)
{
    $signature = Get-AuthenticodeSignature -LiteralPath $path

    return $signature.Status -eq 'Valid' -and $signature.SignerCertificate.Subject -match '(^|, )O=Microsoft Corporation(,|$)'
}

# Microsoft's addresses always send the newest version. Where that has another size than the cached file, the
# release would bring a runtime whose security holes have been closed since.
function Write-Outdated([hashtable]$prerequisite, [IO.FileInfo]$cached)
{
    $request = New-Request $prerequisite.Url
    $request.Method = 'HEAD'
    $request.Timeout = 15000
    try
    {
        $response = $request.GetResponse()
        $newest = $response.ContentLength
        $response.Dispose()
    }
    catch
    {
        Write-Host "             whether there is a newer one is not known: $($_.Exception.GetBaseException().Message)"
        return
    }
    if ($newest -gt 0 -and $newest -ne $cached.Length)
    {
        Write-Warning "Microsoft has a newer $($prerequisite.What) than the cached one. -RefreshDownloads fetches it."
    }
}

# Puts a redistributable into $folder, or leaves the one that is there. Either has to carry
# Microsoft's signature, which covers every byte: a cut-off file has none. Nothing takes the name
# before that.
function Save-Prerequisite([hashtable]$prerequisite, [string]$folder, [switch]$Refresh, [switch]$SkipDownload)
{
    $target = Join-Path $folder $prerequisite.Name
    if ((Test-Path -LiteralPath $target) -and -not $Refresh)
    {
        if (Test-MicrosoftSigned $target)
        {
            $file = Get-Item -LiteralPath $target
            Write-Host ('    cached   {0} {1} ({2}, downloaded {3:yyyy-MM-dd})' -f $prerequisite.Name, $file.VersionInfo.FileVersion, (Format-Size $file.Length), $file.LastWriteTime)
            if (-not $SkipDownload)
            {
                Write-Outdated $prerequisite $file
            }
            return
        }
        Write-Warning "The cached $($prerequisite.Name) is damaged: it has no valid Microsoft signature."
    }
    if ($SkipDownload)
    {
        throw "$($prerequisite.Name) is missing from $folder or damaged, and -SkipDownload was given."
    }

    Write-Host "    download $($prerequisite.What)..."
    $partial = Join-Path $folder ('partial-' + $prerequisite.Name)
    try
    {
        Save-Download $prerequisite.Url $partial
        if (-not (Test-MicrosoftSigned $partial))
        {
            throw "What $($prerequisite.Url) sent has no valid Microsoft signature."
        }
        Move-Item -LiteralPath $partial -Destination $target -Force
    }
    finally
    {
        if (Test-Path -LiteralPath $partial)
        {
            Remove-Item -LiteralPath $partial -Force
        }
    }
    $file = Get-Item -LiteralPath $target
    Write-Host ('    saved    {0} {1} ({2})' -f $prerequisite.Name, $file.VersionInfo.FileVersion, (Format-Size $file.Length))
}

# What .NET finds in a file: 'machine code' that was compiled ahead of time (ReadyToRun), 'IL', which it
# compiles method by method as each is called first, or 'nothing' - a native program, VST.NET's bridge,
# which is both, or no program at all.
function Get-ManagedCode([string]$path)
{
    $bytes = [IO.File]::ReadAllBytes($path)
    $header = if ($bytes.Length -ge 512) { [BitConverter]::ToInt32($bytes, 0x3C) } else { -1 }
    if ($header -lt 0 -or $header -gt $bytes.Length - 512 -or [BitConverter]::ToUInt32($bytes, $header) -ne 0x00004550)   # "PE"
    {
        return 'nothing'
    }
    $optional = $header + 24
    $directories = $optional + $(if ([BitConverter]::ToUInt16($bytes, $optional) -eq 0x20B) { 112 } else { 96 })
    $sections = $optional + [BitConverter]::ToUInt16($bytes, $header + 20)
    $sectionCount = [BitConverter]::ToUInt16($bytes, $header + 6)
    $offsetOf = {
        param([uint32]$address)
        for ($section = $sections; $section -lt $sections + 40 * $sectionCount; $section += 40)
        {
            $start = [BitConverter]::ToUInt32($bytes, $section + 12)
            if ($address -ge $start -and $address -lt $start + [BitConverter]::ToUInt32($bytes, $section + 16))
            {
                return $address - $start + [BitConverter]::ToUInt32($bytes, $section + 20)
            }
        }
    }

    $managed = [BitConverter]::ToUInt32($bytes, $directories + 14 * 8)
    if (-not $managed)
    {
        return 'nothing'
    }
    $managed = & $offsetOf $managed
    $ahead = [BitConverter]::ToUInt32($bytes, $managed + 64)
    if ($ahead -and [BitConverter]::ToUInt32($bytes, (& $offsetOf $ahead)) -eq 0x00525452)   # "RTR"
    {
        return 'machine code'
    }
    return $(if ([BitConverter]::ToUInt32($bytes, $managed + 16) -band 1) { 'IL' } else { 'nothing' })
}

# A file ReadyToRun.targets does not name would be compiled while it plays, and the first blocks come too
# late. Microsoft's own keep their signature instead: they run when the plugin is created.
function Assert-Precompiled([string]$folder)
{
    $late = Get-ChildItem -LiteralPath $folder -Recurse -File | Where-Object { (Get-ManagedCode $_.FullName) -eq 'IL' -and -not (Test-MicrosoftSigned $_.FullName) }
    if ($late)
    {
        throw "Not compiled ahead of time (ReadyToRun.targets): $(($late | ForEach-Object { $_.Name }) -join ', ')"
    }
}

# A compiled file can hold the path of its source. PathMap in Directory.Build.props takes it out.
function Assert-NoOwnPath([string]$folder, [string[]]$paths)
{
    $latin = [Text.Encoding]::GetEncoding(28591)
    $words = $paths | ForEach-Object { $path = $_; [Text.Encoding]::UTF8, [Text.Encoding]::Unicode | ForEach-Object { $latin.GetString($_.GetBytes($path)) } }
    foreach ($file in (Get-ChildItem -LiteralPath $folder -Recurse -File))
    {
        $text = $latin.GetString([IO.File]::ReadAllBytes($file.FullName))
        if ($words | Where-Object { $text.IndexOf($_, [StringComparison]::OrdinalIgnoreCase) -ge 0 })
        {
            throw "$($file.Name) names a folder of this computer."
        }
    }
}

# Both formats have one audio core and one panel: built twice, only one of them would be the tested one.
function Assert-SameCore([string]$bundle, [string]$vst2Folder)
{
    foreach ($name in 'EmptySpace.Dsp.dll', 'EmptySpace.Ui.dll')
    {
        $hashes = (Join-Path $bundle "Contents\x86_64-win\$name"), (Join-Path $vst2Folder $name) | ForEach-Object { (Get-FileHash -LiteralPath $_).Hash }
        if ($hashes[0] -ne $hashes[1])
        {
            throw "The VST3 and the VST2 hold two different builds of $name."
        }
    }
}

# --- signing ----------------------------------------------------------------------------------

# A sign command as somebody types it: the program, quoted or not and with or without PowerShell's &, and its
# arguments, with $f where the file goes. The script and Inno Setup both run it, each in its own way.
function Read-SignCommand([string]$command)
{
    $text = $command.Trim()
    if ($text.StartsWith('&'))
    {
        $text = $text.Substring(1).TrimStart()
    }
    if ($text -notmatch '^"(?<tool>[^"]+)"\s*(?<arguments>.*)$' -and $text -notmatch "^'(?<tool>[^']+)'\s*(?<arguments>.*)$" -and $text -notmatch '^(?<tool>[^\s"'']+)\s*(?<arguments>.*)$')
    {
        throw "-SignCommand names no program: $command"
    }
    $tool = $Matches.tool
    # Both ways of signing put $f in quotes themselves, and a second pair would take them off again.
    $arguments = $Matches.arguments.Replace('"$f"', '$f')
    if (-not $arguments.Contains('$f'))
    {
        throw '-SignCommand has no $f where the file name goes. In double quotes PowerShell replaces it with nothing: put the command in single quotes.'
    }
    $found = Get-Command $tool -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $found)
    {
        throw "The program -SignCommand names was not found: $tool"
    }
    return @{ Tool = $found.Source; Arguments = $arguments }
}

function Invoke-SignTool([hashtable]$sign, [string]$file)
{
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = $sign.Tool
    $start.Arguments = [regex]::Replace($sign.Arguments, '\$[fq$]', { param($match) switch ($match.Value) { '$f' { "`"$file`"" } '$q' { '"' } '$$' { '$' } } })
    $start.UseShellExecute = $false
    $process = [Diagnostics.Process]::Start($start)
    $process.WaitForExit()
    if ($process.ExitCode -ne 0)
    {
        throw "Signing $(Split-Path $file -Leaf) failed with exit code $($process.ExitCode)."
    }
}

# For ISCC's /S, which has $q for a quote and $f for the file in quotes.
function Get-InnoSignCommand([hashtable]$sign)
{
    return '$q' + $sign.Tool + '$q ' + $sign.Arguments.Replace('"', '$q')
}

# A command that ends well need not have signed.
function Assert-Signed([string]$file)
{
    $status = (Get-AuthenticodeSignature -LiteralPath $file).Status
    if ($status -in 'NotSigned', 'HashMismatch')
    {
        throw "$(Split-Path $file -Leaf) has no whole signature after the sign command: $status."
    }
}

# On a file that does not matter, before the release is built: a wrong password shows at once.
function Test-SignCommand([hashtable]$sign)
{
    $probe = Join-Path ([IO.Path]::GetTempPath()) ('emptyspace-sign-' + [Guid]::NewGuid().ToString('N').Substring(0, 8) + '.dll')
    Add-Type -TypeDefinition "public class Probe$([Guid]::NewGuid().ToString('N')) { }" -OutputAssembly $probe
    try
    {
        Invoke-SignTool $sign $probe
        Assert-Signed $probe
    }
    finally
    {
        Remove-Item -LiteralPath $probe -Force
    }
}

# --- the zips -----------------------------------------------------------------------------------

# The portable zip of a format: the plugin's folder with the licences in it, and beside it the text that
# says what has to be installed first. Not with Compress-Archive, which writes backslashes into the names.
function New-PortableZip([string]$zipPath, [ValidateSet('VST3', 'VST2')][string]$format, [string]$plugin)
{
    $installer = Join-Path (Split-Path $PSScriptRoot) 'installer'
    # A named folder, so that the zip does not spill loose DLLs.
    $folder, $licenses = if ($format -eq 'VST3') { 'EmptySpace.vst3', 'Contents\Resources\Licenses' } else { 'EmptySpace', 'Licenses' }
    $layout = [ordered]@{ '' = (Join-Path $installer "portable\$format"); "$folder\" = $plugin; "$folder\$licenses\" = (Join-Path $installer 'licenses') }
    if (Test-Path -LiteralPath $zipPath)
    {
        Remove-Item -LiteralPath $zipPath -Force
    }
    $zip = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
    try
    {
        foreach ($target in $layout.Keys)
        {
            $source = (Get-Item -LiteralPath $layout[$target]).FullName.TrimEnd('\') + '\'
            foreach ($file in (Get-ChildItem -LiteralPath $source -Recurse -File | Where-Object { $_.Extension -ne '.pdb' } | Sort-Object FullName))
            {
                $name = ($target + $file.FullName.Substring($source.Length)).Replace('\', '/')
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $name, [IO.Compression.CompressionLevel]::Optimal)
            }
        }
    }
    finally
    {
        $zip.Dispose()
    }
}

# --- the text of the release ----------------------------------------------------------------------

# The lead of the version's section in CHANGELOG.md: the text above its first ### heading. The ### sections
# under it (Added, Changed, Fixed, ...) are the full record. Nothing when there is no such text.
function Get-ReleaseLead([string]$changelog, [string]$version)
{
    if (-not (Test-Path -LiteralPath $changelog))
    {
        return ''
    }
    $lead = @()
    $inside = $false
    foreach ($line in (Get-Content -LiteralPath $changelog -Encoding UTF8))
    {
        if ($inside -and $line -match '^###? ')
        {
            break
        }
        if ($inside)
        {
            $lead += $line
        }
        elseif ($line -match "^## \[?$([regex]::Escape($version))\]?(\s|$)")
        {
            $inside = $true
        }
    }
    return ($lead -join "`n").Trim()
}

# The commit a release is built from, and whether the files are what was committed. Nothing outside a repository.
function Get-Source([string]$root)
{
    $ErrorActionPreference = 'Continue'    # what git says on its error channel is no error of ours
    if (-not (Get-Command git -CommandType Application -ErrorAction SilentlyContinue))
    {
        return ''
    }
    $commit = & git -C $root rev-parse --short HEAD 2>$null
    if (-not $commit)
    {
        return ''
    }
    return "commit $commit$(if (& git -C $root status --porcelain 2>$null) { ' and changes that are not in it' })"
}
