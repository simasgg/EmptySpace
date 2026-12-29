<#
.SYNOPSIS
    Tries the step of build-release.ps1 that depends on something outside the build, with what can go
    wrong there, in a temporary folder and in a few seconds.

.DESCRIPTION
    Downloads:  a server on this machine breaks off, sends something unsigned, or sends a file that
                carries Microsoft's signature; only the last one gets the prerequisite's name, and a
                damaged file from an earlier run is not used. With -Iscc, a valid signature that is
                not Microsoft's is refused too.

    Runs under Windows PowerShell 5.1, whose Invoke-WebRequest takes a broken connection for the end of
    the file. Exit code 1 when something did not do what it should.

.PARAMETER Iscc
    Inno Setup's compiler, a program somebody else has signed. Without it that part is left out.
#>
[CmdletBinding()]
param([string]$Iscc)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Release.ps1')

# With a space in its name, as a folder for temporary files can have.
$work = Join-Path ([IO.Path]::GetTempPath()) ('emptyspace release-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $work -Force | Out-Null
$script:failures = 0

function Write-Result([bool]$good, [string]$what)
{
    if ($good)
    {
        Write-Host "    ok      $what"
        return
    }
    Write-Host "    FAILED  $what" -ForegroundColor Red
    $script:failures++
}

function Assert-Throws([string]$what, [string]$pattern, [scriptblock]$action)
{
    try
    {
        & $action
    }
    catch
    {
        Write-Result ($_.Exception.Message -match $pattern) "$what ($($_.Exception.Message.Split("`n")[0]))"
        return
    }
    Write-Result $false "${what}: nothing stopped it"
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
            $stream.Write($body, 0, $body.Length)
            $stream.Flush()
            $client.Close()
        }
    }).AddArgument($listener).AddArgument($signed)
    [void]$server.BeginInvoke()
    try
    {
        $folder = (New-Item -ItemType Directory -Path (Join-Path $work 'redist') -Force).FullName
        $target = Join-Path $folder 'runtime.exe'
        $package = { param($path) @{ Name = 'runtime.exe'; Url = "$address/$path"; What = 'a stand-in' } }

        Assert-Throws 'a download that breaks off fails' 'broke off after 1048576 of 10485760' { Save-Prerequisite (& $package 'cut') $folder 3>$null 6>$null }
        Assert-Throws 'a download nobody has signed fails' 'no valid Microsoft signature' { Save-Prerequisite (& $package 'unsigned') $folder 3>$null 6>$null }
        Write-Result (-not (Get-ChildItem $folder)) 'neither leaves a file behind'

        [IO.File]::WriteAllBytes($target, [IO.File]::ReadAllBytes($signed)[0..20000])
        Assert-Throws 'a damaged file from an earlier run is not used' 'or damaged' { Save-Prerequisite (& $package 'good') $folder -SkipDownload 3>$null 6>$null }
        Save-Prerequisite (& $package 'good') $folder 3>$null 6>$null
        Write-Result ((Get-FileHash $target).Hash -eq (Get-FileHash $signed).Hash) 'but fetched again'
        Save-Prerequisite (& $package 'cut') $folder -SkipDownload 3>$null 6>$null
        Write-Result $true 'a good one is'
        Assert-Throws 'a refresh that breaks off fails' 'broke off' { Save-Prerequisite (& $package 'cut') $folder -Refresh 3>$null 6>$null }
        Write-Result ((Test-Path $target) -and (Test-MicrosoftSigned $target)) 'and keeps the good file'
        if ($Iscc)
        {
            $signature = Get-AuthenticodeSignature $Iscc
            Write-Result ($signature.Status -eq 'Valid' -and -not (Test-MicrosoftSigned $Iscc)) 'a valid signature of somebody else is not enough'
        }
        else
        {
            Write-Host '    left out: a valid signature of somebody else (-Iscc)'
        }
    }
    finally
    {
        $listener.Stop()
        $server.Stop()
        $server.Dispose()
    }
}

try
{
    Test-Downloads
}
finally
{
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:failures)
{
    Write-Host "$($script:failures) of the checks failed." -ForegroundColor Red
    exit 1
}
Write-Host '    every check held'
