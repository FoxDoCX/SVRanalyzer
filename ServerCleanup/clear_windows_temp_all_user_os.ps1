#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Очистка временных файлов Windows Temp и пользовательских Temp.
#>

[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [ValidateRange(0, 3650)]
    [int]$OlderThanDays = 7,

    [switch]$IncludeActiveUsers,

    [bool]$IncludeWindowsTemp = $true,
    [bool]$IncludeUserTemp = $true,

    [string[]]$ExcludePath = @(),
    [string[]]$ExcludeName = @()
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path -Path $PSScriptRoot -ChildPath 'ServerCleanup.Common.psm1') -Force

$scriptName = 'clear_windows_temp_all_user_os'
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
        OlderThanDays       = $OlderThanDays
        IncludeActiveUsers  = [bool]$IncludeActiveUsers
        IncludeWindowsTemp  = [bool]$IncludeWindowsTemp
        IncludeUserTemp     = [bool]$IncludeUserTemp
        ExcludePath         = ($ExcludePath -join ', ')
        ExcludeName         = ($ExcludeName -join ', ')
        WhatIf              = [bool]$WhatIfPreference
    }
    $result = New-CleanupResult -ScriptName $scriptName -LogPath $logPath

    $activeUsers = @()
    if (-not $IncludeActiveUsers) {
        $activeUsers = @(Get-ActiveUserProfileNames)
        Write-Log ("Active users skipped: {0}" -f ($(if ($activeUsers.Count) { $activeUsers -join ', ' } else { '<none>' }))) -Level INFO
    }

    $excludePaths = New-Object System.Collections.Generic.List[string]
    foreach ($p in $ExcludePath) {
        if (-not [string]::IsNullOrWhiteSpace($p)) { $excludePaths.Add($p) | Out-Null }
    }
    if ($script:CleanupLogPath) {
        $excludePaths.Add($script:CleanupLogPath) | Out-Null
        $excludePaths.Add((Split-Path -Parent $script:CleanupLogPath)) | Out-Null
    }
    $logsRoot = Join-Path -Path $env:ProgramData -ChildPath 'ServerCleanup\Logs'
    $excludePaths.Add($logsRoot) | Out-Null

    if ($IncludeWindowsTemp) {
        $winTemp = Join-Path -Path $env:SystemRoot -ChildPath 'Temp'
        Write-Log ("Processing Windows Temp: {0}" -f $winTemp) -Level INFO
        if (Test-Path -LiteralPath $winTemp) {
            $before = Get-DirectorySize -Path $winTemp -SkipReparsePoints
            $result.SizeBeforeBytes += $before
            $stats = Clear-DirectoryContents -Path $winTemp -OlderThanDays $OlderThanDays `
                -ExcludeNames $ExcludeName -ExcludePaths @($excludePaths) `
                -SkipReparsePoints -DeepFirst -Result $result
            $result.SizeAfterBytes += $stats.SizeAfterBytes
            Write-Log ("Windows Temp freed: {0}" -f (Format-ByteSize -Bytes $stats.FreedBytes)) -Level OK
        }
        else {
            $result.SkippedItems++
            Write-Log ("Windows Temp missing: {0}" -f $winTemp) -Level WARN
        }
    }

    if ($IncludeUserTemp) {
        $usersRoot = Join-Path -Path $env:SystemDrive -ChildPath 'Users'
        foreach ($userDir in (Get-UserProfileDirectories -UsersRoot $usersRoot)) {
            if (-not $IncludeActiveUsers) {
                $isActive = $false
                foreach ($active in $activeUsers) {
                    if ($userDir.Name -eq $active) { $isActive = $true; break }
                }
                if ($isActive) {
                    Write-Log ("Skip active user temp: {0}" -f $userDir.Name) -Level WARN
                    $result.SkippedItems++
                    continue
                }
            }

            $userTemp = Join-Path -Path $userDir.FullName -ChildPath 'AppData\Local\Temp'
            if (-not (Test-Path -LiteralPath $userTemp)) {
                $result.SkippedItems++
                continue
            }

            Write-Log ("Processing user temp: {0}" -f $userTemp) -Level INFO
            $before = Get-DirectorySize -Path $userTemp -SkipReparsePoints
            $result.SizeBeforeBytes += $before
            $stats = Clear-DirectoryContents -Path $userTemp -OlderThanDays $OlderThanDays `
                -ExcludeNames $ExcludeName -ExcludePaths @($excludePaths) `
                -SkipReparsePoints -DeepFirst -Result $result
            $result.SizeAfterBytes += $stats.SizeAfterBytes
            Write-Log ("User {0} temp freed: {1}" -f $userDir.Name, (Format-ByteSize -Bytes $stats.FreedBytes)) -Level OK
        }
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
