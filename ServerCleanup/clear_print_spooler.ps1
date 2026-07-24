#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Очистка очереди печати (Spooler).
#>

[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [switch]$Force,
    [int]$ServiceTimeoutSeconds = 60
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path -Path $PSScriptRoot -ChildPath 'ServerCleanup.Common.psm1') -Force

$scriptName = 'clear_print_spooler'
$exitCode = 0
$result = $null
$serviceState = $null

try {
    if (-not (Test-IsAdministrator)) {
        Write-Error 'Administrator rights required.'
        exit (Get-ServerCleanupExitCode -Name AccessDenied)
    }

    if (-not (Enter-ScriptMutex -Name $scriptName)) {
        Write-Warning 'Another instance is already running.'
        exit (Get-ServerCleanupExitCode -Name AlreadyRunning)
    }

    $logPath = Initialize-CleanupLogging -ScriptName $scriptName -Parameters @{
        Force                 = [bool]$Force
        ServiceTimeoutSeconds = $ServiceTimeoutSeconds
        WhatIf                = [bool]$WhatIfPreference
    }
    $result = New-CleanupResult -ScriptName $scriptName -LogPath $logPath

    Write-Warning 'Будут удалены ВСЕ текущие задания печати.'
    Write-Log 'WARNING: all print jobs will be deleted.' -Level WARN

    $isInteractive = [Environment]::UserInteractive -and -not [Console]::IsInputRedirected
    if (-not $Force -and -not $WhatIfPreference) {
        if (-not $isInteractive) {
            Write-Log 'Non-interactive session without -Force. Cancelled.' -Level WARN
            $result = Complete-CleanupResult -Result $result -Status CancelledActive
            Write-Output $result
            exit $result.ExitCode
        }

        $answer = Read-Host 'Подтвердите очистку очереди печати (YES/NO)'
        if ($answer -ne 'YES') {
            Write-Log 'User cancelled print queue cleanup.' -Level WARN
            $result = Complete-CleanupResult -Result $result -Status CancelledActive
            Write-Output $result
            exit $result.ExitCode
        }
    }

    $spoolPath = Join-Path -Path $env:SystemRoot -ChildPath 'System32\spool\PRINTERS'
    if (-not (Test-Path -LiteralPath $spoolPath)) {
        Write-Log ("Spool path missing: {0}" -f $spoolPath) -Level WARN
        $result.SkippedItems++
        $result = Complete-CleanupResult -Result $result -Status Success
        Write-Output $result
        exit $result.ExitCode
    }

    $result.SizeBeforeBytes = Get-DirectorySize -Path $spoolPath

    try {
        $serviceState = Stop-TrackedService -Name 'Spooler' -TimeoutSeconds $ServiceTimeoutSeconds

        $items = @(Get-ChildItem -LiteralPath $spoolPath -Force -ErrorAction SilentlyContinue)
        foreach ($item in $items) {
            $target = $item.FullName
            if (-not $PSCmdlet.ShouldProcess($target, 'Remove print job file')) {
                $result.SkippedItems++
                continue
            }

            try {
                if ($item.PSIsContainer) {
                    Remove-Item -LiteralPath $target -Recurse -Force -ErrorAction Stop
                    if (-not (Test-Path -LiteralPath $target)) { $result.DeletedDirectories++ }
                    else {
                        $result.FailedItems++
                        Write-Log ("Remaining: {0}" -f $target) -Level ERROR
                    }
                }
                else {
                    Remove-Item -LiteralPath $target -Force -ErrorAction Stop
                    if (-not (Test-Path -LiteralPath $target)) { $result.DeletedFiles++ }
                    else {
                        $result.FailedItems++
                        Write-Log ("Remaining: {0}" -f $target) -Level ERROR
                    }
                }
            }
            catch {
                $result.FailedItems++
                Write-Log ("Delete failed: {0} :: {1}" -f $target, $_.Exception.Message) -Level ERROR
            }
        }

        $remaining = @(Get-ChildItem -LiteralPath $spoolPath -Force -ErrorAction SilentlyContinue)
        foreach ($left in $remaining) {
            Write-Log ("Remaining print object: {0}" -f $left.FullName) -Level WARN
            $result.SkippedItems++
        }
    }
    finally {
        if ($null -ne $serviceState) {
            Restore-TrackedService -State $serviceState -TimeoutSeconds $ServiceTimeoutSeconds
        }
    }

    $result.SizeAfterBytes = Get-DirectorySize -Path $spoolPath
    if ($result.FailedItems -gt 0) {
        $result = Complete-CleanupResult -Result $result -Status Partial
    }
    else {
        $result = Complete-CleanupResult -Result $result -Status Success
    }

    $exitCode = $result.ExitCode
    Write-Output $result
}
catch {
    $exitCode = Get-ServerCleanupExitCode -Name Critical
    if ($result) {
        $result.FailedItems++
        $result = Complete-CleanupResult -Result $result -Status Critical -ExitCode $exitCode
        Write-Output $result
    }
    Write-Log ("Critical error: {0}" -f $_.Exception.Message) -Level ERROR
    Write-Error $_
}
finally {
    if ($null -ne $serviceState) {
        try { Restore-TrackedService -State $serviceState -TimeoutSeconds $ServiceTimeoutSeconds } catch { Write-Verbose $_.Exception.Message }
    }
    Exit-ScriptMutex
}

exit $exitCode
