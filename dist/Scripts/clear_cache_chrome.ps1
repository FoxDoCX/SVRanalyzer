#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Очистка кэша Google Chrome для пользователей сервера.
#>

[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [switch]$ForceCloseBrowsers,
    [switch]$SkipActiveSessions,
    [string[]]$UserName = @(),
    [int]$OlderThanDays = 0,
    [switch]$IncludeSystemProfile
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path -Path $PSScriptRoot -ChildPath 'ServerCleanup.Common.psm1') -Force

$scriptName = 'clear_cache_chrome'
$exitCode = 0
$result = $null

$cacheRelativePaths = @(
    'Cache',
    'Cache\Cache_Data',
    'Code Cache',
    'GPUCache',
    'DawnCache',
    'GrShaderCache',
    'ShaderCache',
    'Media Cache',
    'Service Worker\CacheStorage'
)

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
        ForceCloseBrowsers   = [bool]$ForceCloseBrowsers
        SkipActiveSessions   = [bool]$SkipActiveSessions
        UserName             = ($UserName -join ', ')
        OlderThanDays        = $OlderThanDays
        IncludeSystemProfile = [bool]$IncludeSystemProfile
        WhatIf               = [bool]$WhatIfPreference
    }
    $result = New-CleanupResult -ScriptName $scriptName -LogPath $logPath

    $allowedPrefixes = @(
        (Join-Path $env:ProgramFiles 'Google\Chrome'),
        (Join-Path ${env:ProgramFiles(x86)} 'Google\Chrome'),
        (Join-Path $env:LocalAppData 'Google\Chrome')
    ) | Where-Object { $_ }

    $processInfo = Get-BrowserProcessOwners -ProcessNames @('chrome') -AllowedPathPrefixes $allowedPrefixes
    $busyUsers = @($processInfo.Owners)

    if ($ForceCloseBrowsers) {
        Write-Warning 'Принудительное закрытие Google Chrome для всех обнаруженных сессий.'
        Write-Log 'ForceCloseBrowsers enabled for chrome.' -Level WARN
        $stopResult = Stop-BrowserProcessesSafe -ProcessNames @('chrome') -AllowedPathPrefixes $allowedPrefixes
        if ($stopResult.RemainingCount -gt 0) {
            Write-Log ("Chrome processes still running: {0}" -f $stopResult.RemainingCount) -Level WARN
        }
        $processInfo = Get-BrowserProcessOwners -ProcessNames @('chrome') -AllowedPathPrefixes $allowedPrefixes
        $busyUsers = @($processInfo.Owners)
    }
    else {
        Write-Log 'Browsers will NOT be force-closed. Busy profiles will be skipped.' -Level INFO
        if ($busyUsers.Count -gt 0) {
            Write-Log ("Users with active Chrome: {0}" -f ($busyUsers -join ', ')) -Level WARN
        }
    }

    if ($SkipActiveSessions) {
        $active = @(Get-ActiveUserProfileNames)
        Write-Log ("SkipActiveSessions users: {0}" -f ($active -join ', ')) -Level INFO
        foreach ($a in $active) {
            if ($busyUsers -notcontains $a) { $busyUsers += $a }
        }
    }

    $usersRoot = Join-Path -Path $env:SystemDrive -ChildPath 'Users'
    foreach ($userDir in (Get-UserProfileDirectories -UsersRoot $usersRoot -UserName $UserName)) {
        if (-not $ForceCloseBrowsers) {
            $isBusy = $false
            foreach ($busy in $busyUsers) {
                if ($userDir.Name -eq $busy) { $isBusy = $true; break }
            }
            if ($isBusy) {
                Write-Log ("Skip busy Chrome user profile: {0}" -f $userDir.Name) -Level WARN
                $result.SkippedItems++
                continue
            }
        }

        $userData = Join-Path -Path $userDir.FullName -ChildPath 'AppData\Local\Google\Chrome\User Data'
        if (-not (Test-Path -LiteralPath $userData)) {
            $result.SkippedItems++
            continue
        }

        Write-Log ("Processing user: {0}" -f $userDir.Name) -Level INFO
        $profiles = @(Get-ChildItem -LiteralPath $userData -Directory -Force -ErrorAction SilentlyContinue |
            Where-Object {
                $_.Name -eq 'Default' -or
                $_.Name -like 'Profile *' -or
                $_.Name -eq 'Guest Profile' -or
                ($IncludeSystemProfile -and $_.Name -eq 'System Profile')
            })

        if (-not $IncludeSystemProfile) {
            $profiles = @($profiles | Where-Object { $_.Name -ne 'System Profile' })
        }

        foreach ($browserProfile in $profiles) {
            foreach ($rel in $cacheRelativePaths) {
                $target = Join-Path -Path $browserProfile.FullName -ChildPath $rel
                if (-not (Test-Path -LiteralPath $target -PathType Container)) {
                    continue
                }

                $before = Get-DirectorySize -Path $target
                $result.SizeBeforeBytes += $before
                $stats = Clear-DirectoryContents -Path $target -OlderThanDays $OlderThanDays -SkipReparsePoints -DeepFirst -Result $result
                $result.SizeAfterBytes += $stats.SizeAfterBytes
                Write-Log ("Cleared {0}; freed {1}" -f $target, (Format-ByteSize -Bytes $stats.FreedBytes)) -Level OK
            }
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
