<#
.SYNOPSIS
    What Test-Release.ps1 and Test-Installer.ps1 share: a temporary folder, a line for each check, and
    parts that run at the same time.
#>

# With a space in its name, as a folder for temporary files can have.
$work = Join-Path ([IO.Path]::GetTempPath()) ('emptyspace checks-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
[IO.Directory]::CreateDirectory($work) | Out-Null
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

function Assert-Equal([string]$what, [string]$wanted, [string]$got)
{
    $good = $got -ceq $wanted
    Write-Result $good "$what$(if (-not $good) { ": '$got' instead of '$wanted'" })"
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

function New-Folder([string]$path)
{
    return [IO.Directory]::CreateDirectory($path).FullName
}

# Starts a script in a Windows PowerShell of its own, which writes into the file $output.
function Start-Script([string]$output, [string]$script, [string[]]$arguments)
{
    $line = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $script) + $arguments | ForEach-Object { "`"$_`"" }
    $process = Start-Process (Join-Path $PSHOME 'powershell.exe') -ArgumentList ($line -join ' ') -NoNewWindow -RedirectStandardOutput $output -RedirectStandardError "$output.errors" -PassThru
    $null = $process.Handle    # or the exit code is lost
    return $process
}

# What such a script wrote, when it is done.
function Wait-Script([Diagnostics.Process]$process, [string]$output)
{
    $process.WaitForExit()
    return $output, "$output.errors" | ForEach-Object { Get-Content -LiteralPath $_ }
}

# The main part of both scripts: runs their parts at the same time, or, in one of those processes, that part.
function Invoke-Parts([string]$script, [string[]]$parts, [string]$part, [string[]]$arguments)
{
    try
    {
        if ($part)
        {
            & "Test-$part" | Out-Host
            return [int]($script:failures -gt 0)
        }

        $running = $parts | ForEach-Object { @{ Name = $_; Output = (Join-Path $work "$_.txt") } }
        foreach ($run in $running)
        {
            $run.Process = Start-Script $run.Output $script (@('-Part', $run.Name) + $arguments)
        }
        $failed = 0
        foreach ($run in $running)
        {
            Wait-Script $run.Process $run.Output | Out-Host
            if ($run.Process.ExitCode -ne 0)
            {
                Write-Host "    FAILED  $($run.Name)" -ForegroundColor Red
                $failed = 1
            }
        }
        if (-not $failed)
        {
            Write-Host '    every check held'
        }
        return $failed
    }
    finally
    {
        Set-Location -LiteralPath $PSScriptRoot
        Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    }
}
