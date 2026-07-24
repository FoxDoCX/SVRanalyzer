#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Безопасная очистка кэша загрузок Windows Update.
#>

[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [int]$ServiceTimeoutSeconds = 60
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path -Path $PSScriptRoot -ChildPath 'ServerCleanup.Common.psm1') -Force

$scriptName = 'clear_windows_update_cache'
$exitCode = 0
$result = $null
$serviceStates = @()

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
        ServiceTimeoutSeconds = $ServiceTimeoutSeconds
        WhatIf                = [bool]$WhatIfPreference
    }
    $result = New-CleanupResult -ScriptName $scriptName -LogPath $logPath

    $pending = Get-PendingRebootStatus
    Write-Log ("Pending reboot: {0}" -f ($pending | ConvertTo-Json -Compress)) -Level INFO
    if ($pending.IsPending) {
        Write-Log 'Reboot pending detected. Cleanup cancelled.' -Level WARN
        $result = Complete-CleanupResult -Result $result -Status RebootPending
        Write-Output $result
        exit $result.ExitCode
    }

    $cachePath = Join-Path -Path $env:SystemRoot -ChildPath 'SoftwareDistribution\Download'
    if (-not (Test-Path -LiteralPath $cachePath)) {
        Write-Log ("Cache path missing: {0}" -f $cachePath) -Level WARN
        $result.SkippedItems++
        $result = Complete-CleanupResult -Result $result -Status Success
        Write-Output $result
        exit $result.ExitCode
    }

    $result.SizeBeforeBytes = Get-DirectorySize -Path $cachePath
    Write-Log ("Size before: {0}" -f (Format-ByteSize -Bytes $result.SizeBeforeBytes)) -Level INFO

    try {
        foreach ($svcName in @('wuauserv', 'bits')) {
            $state = Stop-TrackedService -Name $svcName -TimeoutSeconds $ServiceTimeoutSeconds
            if ($null -ne $state) {
                $serviceStates += $state
            }
        }

        $items = @(Get-ChildItem -LiteralPath $cachePath -Force -ErrorAction SilentlyContinue)
        foreach ($item in $items) {
            $target = $item.FullName
            if (-not $PSCmdlet.ShouldProcess($target, 'Remove cache item')) {
                $result.SkippedItems++
                continue
            }

            try {
                if ($item.PSIsContainer) {
                    Remove-Item -LiteralPath $target -Recurse -Force -ErrorAction Stop
                    if (-not (Test-Path -LiteralPath $target)) {
                        $result.DeletedDirectories++
                    }
                    else {
                        $result.FailedItems++
                        Write-Log ("Remaining after delete: {0}" -f $target) -Level ERROR
                    }
                }
                else {
                    Remove-Item -LiteralPath $target -Force -ErrorAction Stop
                    if (-not (Test-Path -LiteralPath $target)) {
                        $result.DeletedFiles++
                    }
                    else {
                        $result.FailedItems++
                        Write-Log ("Remaining after delete: {0}" -f $target) -Level ERROR
                    }
                }
            }
            catch {
                $result.FailedItems++
                Write-Log ("Delete failed: {0} :: {1}" -f $target, $_.Exception.Message) -Level ERROR
            }
        }

        $remaining = @(Get-ChildItem -LiteralPath $cachePath -Force -ErrorAction SilentlyContinue)
        foreach ($left in $remaining) {
            Write-Log ("Remaining object: {0}" -f $left.FullName) -Level WARN
            $result.SkippedItems++
        }
    }
    finally {
        foreach ($state in $serviceStates) {
            Restore-TrackedService -State $state -TimeoutSeconds $ServiceTimeoutSeconds
        }
    }

    $result.SizeAfterBytes = Get-DirectorySize -Path $cachePath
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
    foreach ($state in $serviceStates) {
        try { Restore-TrackedService -State $state -TimeoutSeconds $ServiceTimeoutSeconds } catch { Write-Verbose $_.Exception.Message }
    }
    Exit-ScriptMutex
}

exit $exitCode
