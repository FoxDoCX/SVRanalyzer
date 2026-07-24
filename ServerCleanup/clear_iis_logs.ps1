#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Очистка старых журналов IIS и HTTPERR.
#>

[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [ValidateRange(1, 3650)]
    [int]$Days = 30,

    [string[]]$AdditionalLogPath = @(),

    [string[]]$Extensions = @('.log', '.old', '.zip', '.gz')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path -Path $PSScriptRoot -ChildPath 'ServerCleanup.Common.psm1') -Force

$scriptName = 'clear_iis_logs'
$exitCode = 0
$result = $null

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
        Days              = $Days
        AdditionalLogPath = ($AdditionalLogPath -join ', ')
        Extensions        = ($Extensions -join ', ')
        WhatIf            = [bool]$WhatIfPreference
    }
    $result = New-CleanupResult -ScriptName $scriptName -LogPath $logPath

    $iisPath = Join-Path -Path $env:SystemDrive -ChildPath 'inetpub\logs\LogFiles'
    $httpErrPath = Join-Path -Path $env:SystemRoot -ChildPath 'System32\LogFiles\HTTPERR'

    $groups = @(
        [PSCustomObject]@{ Name = 'IIS'; Path = $iisPath },
        [PSCustomObject]@{ Name = 'HTTPERR'; Path = $httpErrPath }
    )

    foreach ($extra in $AdditionalLogPath) {
        if (-not [string]::IsNullOrWhiteSpace($extra)) {
            $groups += [PSCustomObject]@{ Name = 'Additional'; Path = $extra }
        }
    }

    $groupStats = @{}

    foreach ($group in $groups) {
        $path = $group.Path
        if (-not (Test-Path -LiteralPath $path)) {
            Write-Log ("{0} path missing (IIS may be absent): {1}" -f $group.Name, $path) -Level INFO
            $result.SkippedItems++
            continue
        }

        Write-Log ("Processing {0}: {1}" -f $group.Name, $path) -Level INFO
        $before = Get-DirectorySize -Path $path
        $result.SizeBeforeBytes += $before

        # Keep currently written logs by skipping files modified in last few minutes via OlderThanDays floor.
        $stats = Clear-DirectoryContents -Path $path -OlderThanDays $Days -Extensions $Extensions `
            -SkipReparsePoints -DeepFirst -Result $result

        $result.SizeAfterBytes += $stats.SizeAfterBytes
        $groupStats[$group.Name] = $stats
        Write-Log ("{0} freed: {1}; deleted files: {2}" -f $group.Name, (Format-ByteSize -Bytes $stats.FreedBytes), $stats.DeletedFiles) -Level OK
    }

    $result.Details['GroupStats'] = $groupStats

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
    Exit-ScriptMutex
}

exit $exitCode
