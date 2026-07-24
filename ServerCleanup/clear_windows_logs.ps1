#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Очистка старых архивных журналов Windows.
#>

[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [ValidateRange(1, 3650)]
    [int]$Days = 30,

    [switch]$IncludeCrashDumps,
    [switch]$IncludeWerReports,

    [string[]]$Extensions = @('.log', '.cab', '.etl', '.tmp', '.old')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path -Path $PSScriptRoot -ChildPath 'ServerCleanup.Common.psm1') -Force

$scriptName = 'clear_windows_logs'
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
        IncludeCrashDumps = [bool]$IncludeCrashDumps
        IncludeWerReports = [bool]$IncludeWerReports
        Extensions        = ($Extensions -join ', ')
        WhatIf            = [bool]$WhatIfPreference
    }
    $result = New-CleanupResult -ScriptName $scriptName -LogPath $logPath

    $protectedNames = @('CBS.log', 'DISM.log', 'setupact.log', 'setuperr.log')
    $paths = @(
        (Join-Path $env:SystemRoot 'Logs\CBS'),
        (Join-Path $env:SystemRoot 'Logs\DISM'),
        (Join-Path $env:SystemRoot 'Logs\MoSetup'),
        (Join-Path $env:SystemRoot 'Panther')
    )

    if ($IncludeWerReports) {
        $paths += @(
            (Join-Path $env:ProgramData 'Microsoft\Windows\WER\ReportArchive'),
            (Join-Path $env:ProgramData 'Microsoft\Windows\WER\ReportQueue')
        )
    }
    else {
        Write-Log 'WER reports skipped (use -IncludeWerReports).' -Level INFO
    }

    if ($IncludeCrashDumps) {
        Write-Warning 'Будут удалены старые crash dump файлы из Minidump.'
        $paths += (Join-Path $env:SystemRoot 'Minidump')
    }
    else {
        Write-Log 'Minidump skipped (use -IncludeCrashDumps).' -Level INFO
    }

    foreach ($path in $paths) {
        if (-not (Test-Path -LiteralPath $path)) {
            Write-Log ("Path missing: {0}" -f $path) -Level INFO
            $result.SkippedItems++
            continue
        }

        Write-Log ("Processing: {0}" -f $path) -Level INFO
        $before = Get-DirectorySize -Path $path
        $result.SizeBeforeBytes += $before

        $stats = Clear-DirectoryContents -Path $path -OlderThanDays $Days -Extensions $Extensions `
            -ExcludeNames $protectedNames -SkipReparsePoints -DeepFirst -Result $result

        $result.SizeAfterBytes += $stats.SizeAfterBytes
        Write-Log ("Freed in {0}: {1}" -f $path, (Format-ByteSize -Bytes $stats.FreedBytes)) -Level OK
    }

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
