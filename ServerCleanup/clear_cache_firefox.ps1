#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Очистка кэша Mozilla Firefox для пользователей сервера.
#>

[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [switch]$ForceCloseBrowsers,
    [switch]$SkipActiveSessions,
    [string[]]$UserName = @(),
    [int]$OlderThanDays = 0
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path -Path $PSScriptRoot -ChildPath 'ServerCleanup.Common.psm1') -Force

$scriptName = 'clear_cache_firefox'
$exitCode = 0
$result = $null

$cacheRelativePaths = @(
    'cache2',
    'startupCache',
    'shader-cache',
    'jumpListCache',
    'thumbnails'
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
        ForceCloseBrowsers = [bool]$ForceCloseBrowsers
        SkipActiveSessions = [bool]$SkipActiveSessions
        UserName           = ($UserName -join ', ')
        OlderThanDays      = $OlderThanDays
        WhatIf             = [bool]$WhatIfPreference
    }
    $result = New-CleanupResult -ScriptName $scriptName -LogPath $logPath

    $allowedPrefixes = @(
        (Join-Path $env:ProgramFiles 'Mozilla Firefox'),
        (Join-Path ${env:ProgramFiles(x86)} 'Mozilla Firefox')
    ) | Where-Object { $_ }

    $processInfo = Get-BrowserProcessOwners -ProcessNames @('firefox') -AllowedPathPrefixes $allowedPrefixes
    $busyUsers = @($processInfo.Owners)

    if ($ForceCloseBrowsers) {
        Write-Warning 'Принудительное закрытие Mozilla Firefox для всех обнаруженных сессий.'
        Write-Log 'ForceCloseBrowsers enabled for firefox.' -Level WARN
        $stopResult = Stop-BrowserProcessesSafe -ProcessNames @('firefox') -AllowedPathPrefixes $allowedPrefixes
        if ($stopResult.RemainingCount -gt 0) {
            Write-Log ("Firefox processes still running: {0}" -f $stopResult.RemainingCount) -Level WARN
        }
        $processInfo = Get-BrowserProcessOwners -ProcessNames @('firefox') -AllowedPathPrefixes $allowedPrefixes
        $busyUsers = @($processInfo.Owners)
    }
    else {
        Write-Log 'Browsers will NOT be force-closed. Busy profiles will be skipped.' -Level INFO
        if ($busyUsers.Count -gt 0) {
            Write-Log ("Users with active Firefox: {0}" -f ($busyUsers -join ', ')) -Level WARN
        }
    }

    if ($SkipActiveSessions) {
        $active = @(Get-ActiveUserProfileNames)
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
                Write-Log ("Skip busy Firefox user profile: {0}" -f $userDir.Name) -Level WARN
                $result.SkippedItems++
                continue
            }
        }

        # Local cache only; do not touch Roaming profile data.
        $profilesRoot = Join-Path -Path $userDir.FullName -ChildPath 'AppData\Local\Mozilla\Firefox\Profiles'
        if (-not (Test-Path -LiteralPath $profilesRoot)) {
            $result.SkippedItems++
            continue
        }

        Write-Log ("Processing user: {0}" -f $userDir.Name) -Level INFO

        $knownProfiles = $null
        $profilesIni = Join-Path -Path $userDir.FullName -ChildPath 'AppData\Roaming\Mozilla\Firefox\profiles.ini'
        if (Test-Path -LiteralPath $profilesIni) {
            try {
                $ini = Get-Content -LiteralPath $profilesIni -ErrorAction Stop
                $knownProfiles = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
                foreach ($line in $ini) {
                    if ($line -match '^\s*Path=(.+)$') {
                        $leaf = Split-Path -Path $Matches[1].Trim() -Leaf
                        [void]$knownProfiles.Add($leaf)
                    }
                }
            }
            catch {
                Write-Log ("profiles.ini parse failed for {0}: {1}" -f $userDir.Name, $_.Exception.Message) -Level WARN
            }
        }

        $profiles = @(Get-ChildItem -LiteralPath $profilesRoot -Directory -Force -ErrorAction SilentlyContinue)
        foreach ($browserProfile in $profiles) {
            if ($null -ne $knownProfiles -and $knownProfiles.Count -gt 0 -and -not $knownProfiles.Contains($browserProfile.Name)) {
                Write-Log ("Skip unknown Firefox profile folder: {0}" -f $browserProfile.FullName) -Level WARN
                $result.SkippedItems++
                continue
            }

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
