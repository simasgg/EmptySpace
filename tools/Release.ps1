<#
.SYNOPSIS
    The step of build-release.ps1 that depends on something outside the build: fetching Microsoft's
    runtimes. In a file of its own, so that it can be tried without building a release.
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
