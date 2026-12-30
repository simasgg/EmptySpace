<#
.SYNOPSIS
    The steps of build-release.ps1 that can go wrong without a word: fetching Microsoft's runtimes,
    compiling the plugins ahead of time and packing the zips. In a file of their own, so that
    Test-Release.ps1 can try them without building a release.
#>

function Format-Size($bytes)
{
    return '{0:N1} MB' -f ($bytes / 1MB)
}

# Windows PowerShell's Invoke-WebRequest takes a connection that breaks off for the end of the file.
function Save-Download([string]$url, [string]$path)
{
    $request = [Net.WebRequest]::CreateHttp($url)
    $request.UserAgent = 'build-release'
    $response = $request.GetResponse()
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

function Remove-Symbols([string]$folder)
{
    Get-ChildItem $folder -Recurse -Filter *.pdb -ErrorAction SilentlyContinue | Remove-Item -Force
}

# The portable zip of a format: the plugin's folder with the licences in it, and beside it the text that
# says what has to be installed first.
function New-PortableZip([string]$zipPath, [ValidateSet('VST3', 'VST2')][string]$format, [string]$plugin)
{
    if (Test-Path $zipPath)
    {
        Remove-Item $zipPath -Force
    }

    # Staged under a named folder so the zip extracts into it, not into loose DLLs.
    $installer = Join-Path (Split-Path $PSScriptRoot) 'installer'
    $stage = Join-Path ([IO.Path]::GetTempPath()) ('emptyspace-zip-' + [Guid]::NewGuid().ToString('N'))
    $folder = Join-Path $stage $(if ($format -eq 'VST3') { 'EmptySpace.vst3' } else { 'EmptySpace' })
    $licenses = Join-Path $folder $(if ($format -eq 'VST3') { 'Contents\Resources\Licenses' } else { 'Licenses' })
    New-Item -ItemType Directory -Path $stage -Force | Out-Null
    try
    {
        Copy-Item $plugin $folder -Recurse
        New-Item -ItemType Directory -Path $licenses -Force | Out-Null
        Copy-Item (Join-Path $installer 'licenses\*') $licenses -Recurse
        Copy-Item (Join-Path $installer "portable\$format\*") $stage
        Remove-Symbols $stage
        Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zipPath
    }
    finally
    {
        Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
    }
}
