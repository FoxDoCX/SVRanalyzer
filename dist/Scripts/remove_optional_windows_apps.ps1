#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Удаление необязательных встроенных Appx-приложений (только клиентская Windows 10/11).
.DESCRIPTION
    Без -Apply выполняется только предварительный просмотр.
    На Windows Server скрипт завершается с кодом 4.
#>

[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [switch]$Apply,

    [Alias('Keep')]
    [string[]]$KeepPackage = @(),

    [string[]]$RemovePackage = @()
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path -Path $PSScriptRoot -ChildPath 'ServerCleanup.Common.psm1') -Force

$scriptName = 'remove_optional_windows_apps'
$exitCode = 0
$result = $null

$DefaultTargets = @(
    'Microsoft.3DBuilder',
    'Microsoft.Microsoft3DViewer',
    'Microsoft.BingFinance',
    'Microsoft.BingFoodAndDrink',
    'Microsoft.BingHealthAndFitness',
    'Microsoft.BingNews',
    'Microsoft.BingSports',
    'Microsoft.BingTravel',
    'Microsoft.BingWeather',
    'Microsoft.GetHelp',
    'Microsoft.Getstarted',
    'Microsoft.Messaging',
    'Microsoft.MicrosoftOfficeHub',
    'Microsoft.MicrosoftSolitaireCollection',
    'Microsoft.MixedReality.Portal',
    'Microsoft.NetworkSpeedTest',
    'Microsoft.Office.OneNote',
    'Microsoft.Office.Sway',
    'Microsoft.OneConnect',
    'Microsoft.People',
    'Microsoft.Print3D',
    'Microsoft.SkypeApp',
    'Microsoft.Wallet',
    'Microsoft.WindowsAlarms',
    'Microsoft.WindowsFeedbackHub',
    'Microsoft.WindowsMaps',
    'Microsoft.WindowsPhone',
    'Microsoft.WindowsSoundRecorder',
    'Microsoft.XboxApp',
    'Microsoft.XboxGameOverlay',
    'Microsoft.XboxGamingOverlay',
    'Microsoft.XboxIdentityProvider',
    'Microsoft.XboxSpeechToTextOverlay',
    'Microsoft.YourPhone',
    'Microsoft.ZuneMusic',
    'Microsoft.ZuneVideo',
    'Microsoft.549981C3F5F10',
    'microsoft.windowscommunicationsapps'
)

$DefaultKeep = @(
    'Microsoft.Windows.Photos',
    'Microsoft.ScreenSketch',
    'MicrosoftCorporationII.QuickAssist',
    'Microsoft.WindowsCalculator',
    'Microsoft.WindowsNotepad',
    'Microsoft.MSPaint',
    'Microsoft.WindowsTerminal',
    'Microsoft.WindowsCamera'
)

$ProtectedPatterns = @(
    'Microsoft.AAD.BrokerPlugin',
    'Microsoft.AccountsControl',
    'Microsoft.AppResolverUX',
    'Microsoft.AsyncTextService',
    'Microsoft.BioEnrollment',
    'Microsoft.CredDialogHost',
    'Microsoft.DesktopAppInstaller',
    'Microsoft.ECApp',
    'Microsoft.LockApp',
    'Microsoft.MicrosoftEdge',
    'Microsoft.NET.Native.',
    'Microsoft.PPIProjection',
    'Microsoft.SecHealthUI',
    'Microsoft.StorePurchaseApp',
    'Microsoft.UI.Xaml',
    'Microsoft.VCLibs',
    'Microsoft.Win32WebViewHost',
    'Microsoft.Windows.Apprep.ChxApp',
    'Microsoft.Windows.AssignedAccessLockApp',
    'Microsoft.Windows.CallingShellApp',
    'Microsoft.Windows.CapturePicker',
    'Microsoft.Windows.CloudExperienceHost',
    'Microsoft.Windows.ContentDeliveryManager',
    'Microsoft.Windows.Cortana',
    'Microsoft.Windows.OOBE',
    'Microsoft.Windows.ParentalControls',
    'Microsoft.Windows.PeopleExperienceHost',
    'Microsoft.Windows.PinningConfirmationDialog',
    'Microsoft.Windows.Search',
    'Microsoft.Windows.ShellExperienceHost',
    'Microsoft.Windows.StartMenuExperienceHost',
    'Microsoft.WindowsStore',
    'MicrosoftWindows.Client.',
    'MicrosoftWindows.UndockedDevKit',
    'MicrosoftWebView2',
    'MicrosoftWindows.Client.WebExperience'
)

function Test-IsProtectedPackage {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [string[]]$KeepList
    )

    foreach ($k in $KeepList) {
        if ($Name -eq $k) { return $true }
    }

    foreach ($pattern in $ProtectedPatterns) {
        if ($Name -like ($pattern + '*')) { return $true }
    }

    return $false
}

function Get-SidString {
    param($PackageUserInfo)

    if ($null -eq $PackageUserInfo) { return $null }
    if ($PackageUserInfo.UserSecurityId) {
        if ($PackageUserInfo.UserSecurityId.Value) {
            return [string]$PackageUserInfo.UserSecurityId.Value
        }
        return [string]$PackageUserInfo.UserSecurityId
    }
    return $null
}

function Resolve-SidToAccount {
    param([string]$Sid)

    if ([string]::IsNullOrWhiteSpace($Sid)) { return $null }
    try {
        $obj = New-Object System.Security.Principal.SecurityIdentifier($Sid)
        return $obj.Translate([System.Security.Principal.NTAccount]).Value
    }
    catch {
        return $null
    }
}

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
        Apply         = [bool]$Apply
        KeepPackage   = ($KeepPackage -join ', ')
        RemovePackage = ($RemovePackage -join ', ')
        WhatIf        = [bool]$WhatIfPreference
    }
    $result = New-CleanupResult -ScriptName $scriptName -LogPath $logPath

    $os = Get-CimInstance -ClassName Win32_OperatingSystem
    Write-Log ("OS: {0}; ProductType={1}; Build={2}" -f $os.Caption, $os.ProductType, $os.BuildNumber) -Level INFO

    if ([int]$os.ProductType -ne 1) {
        Write-Log 'Windows Server detected. This script is for client Windows 10/11 only.' -Level ERROR
        $result = Complete-CleanupResult -Result $result -Status UnsupportedOs
        Write-Output $result
        exit $result.ExitCode
    }

    $allKeep = @($DefaultKeep + $KeepPackage) | Sort-Object -Unique
    $targets = @($DefaultTargets)
    if ($RemovePackage -and $RemovePackage.Count -gt 0) {
        $targets = @($targets + $RemovePackage) | Sort-Object -Unique
    }

    $effectiveTargets = @($targets | Where-Object { -not (Test-IsProtectedPackage -Name $_ -KeepList $allKeep) })

    $reportRoot = Join-Path -Path $env:ProgramData -ChildPath 'ServerCleanup\Reports'
    if (-not (Test-Path -LiteralPath $reportRoot)) {
        New-Item -Path $reportRoot -ItemType Directory -Force | Out-Null
    }
    $stamp = Get-Date -Format 'yyyy-MM-dd_HH-mm-ss'
    $beforePath = Join-Path -Path $reportRoot -ChildPath ("WindowsApps_Before_{0}.json" -f $stamp)
    $afterPath = Join-Path -Path $reportRoot -ChildPath ("WindowsApps_After_{0}.json" -f $stamp)

    $installedAllUsers = @(Get-AppxPackage -AllUsers -ErrorAction SilentlyContinue)
    $provisioned = @(Get-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue)

    $beforeReport = [PSCustomObject]@{
        GeneratedAt        = Get-Date
        Mode               = $(if ($Apply) { 'APPLY' } else { 'PREVIEW' })
        EffectiveTargets   = $effectiveTargets
        KeepPackage        = $allKeep
        MatchingInstalled  = @($installedAllUsers | Where-Object { $effectiveTargets -contains $_.Name } | Select-Object Name, PackageFullName, PackageUserInformation)
        MatchingProvisioned = @($provisioned | Where-Object { $effectiveTargets -contains $_.DisplayName } | Select-Object DisplayName, PackageName)
    }
    [System.IO.File]::WriteAllText($beforePath, (ConvertTo-JsonCompat -InputObject $beforeReport -Depth 8), (New-Object System.Text.UTF8Encoding($true)))
    Write-Log ("Before report: {0}" -f $beforePath) -Level INFO

    $foundRegistrations = 0
    $removedRegistrations = 0
    $removedProvisioned = 0
    $alreadyAbsent = 0

    Write-Log 'Stage 1: user registrations' -Level INFO
    foreach ($target in $effectiveTargets) {
        $packages = @($installedAllUsers | Where-Object { $_.Name -eq $target })
        if ($packages.Count -eq 0) {
            $alreadyAbsent++
            continue
        }

        foreach ($package in $packages) {
            $userInfos = @($package.PackageUserInformation)
            if ($userInfos.Count -eq 0) {
                Write-Log ("No user registrations: {0}" -f $package.PackageFullName) -Level WARN
                continue
            }

            foreach ($userInfo in $userInfos) {
                $sid = Get-SidString -PackageUserInfo $userInfo
                $account = Resolve-SidToAccount -Sid $sid
                $state = [string]$userInfo.InstallState
                $foundRegistrations++

                Write-Log ("Found: {0}; SID={1}; User={2}; State={3}" -f $package.Name, $sid, $account, $state) -Level INFO

                if ($state -and $state -notmatch 'Installed|Staged') {
                    $result.SkippedItems++
                    continue
                }

                if (-not $Apply) {
                    Write-Log ("PREVIEW: would remove registration for SID {0}" -f $sid) -Level WARN
                    $result.SkippedItems++
                    continue
                }

                if (-not $PSCmdlet.ShouldProcess(("{0} SID={1}" -f $package.PackageFullName, $sid), 'Remove-AppxPackage')) {
                    $result.SkippedItems++
                    continue
                }

                try {
                    Remove-AppxPackage -Package $package.PackageFullName -User $sid -ErrorAction Stop
                    $removedRegistrations++
                    Write-Log ("Removed registration: {0} / {1}" -f $package.PackageFullName, $sid) -Level OK
                }
                catch {
                    $result.FailedItems++
                    Write-Log ("Remove registration failed: {0} / {1} :: {2}" -f $package.PackageFullName, $sid, $_.Exception.Message) -Level ERROR
                }
            }
        }
    }

    Write-Log 'Stage 2: provisioned packages' -Level INFO
    foreach ($target in $effectiveTargets) {
        $provMatches = @($provisioned | Where-Object { $_.DisplayName -eq $target })
        foreach ($package in $provMatches) {
            Write-Log ("Found provisioned: {0} | {1}" -f $package.DisplayName, $package.PackageName) -Level INFO

            if (-not $Apply) {
                Write-Log 'PREVIEW: would remove provisioned package.' -Level WARN
                $result.SkippedItems++
                continue
            }

            if (-not $PSCmdlet.ShouldProcess($package.PackageName, 'Remove-AppxProvisionedPackage')) {
                $result.SkippedItems++
                continue
            }

            try {
                Remove-AppxProvisionedPackage -Online -PackageName $package.PackageName -AllUsers -ErrorAction Stop | Out-Null
                $removedProvisioned++
                Write-Log ("Removed provisioned: {0}" -f $package.PackageName) -Level OK
            }
            catch {
                $result.FailedItems++
                Write-Log ("Remove provisioned failed: {0} :: {1}" -f $package.PackageName, $_.Exception.Message) -Level ERROR
            }
        }
    }

    $installedAfter = @(Get-AppxPackage -AllUsers -ErrorAction SilentlyContinue)
    $provisionedAfter = @(Get-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue)
    $afterReport = [PSCustomObject]@{
        GeneratedAt         = Get-Date
        MatchingInstalled   = @($installedAfter | Where-Object { $effectiveTargets -contains $_.Name } | Select-Object Name, PackageFullName)
        MatchingProvisioned = @($provisionedAfter | Where-Object { $effectiveTargets -contains $_.DisplayName } | Select-Object DisplayName, PackageName)
        RemovedRegistrations = $removedRegistrations
        RemovedProvisioned   = $removedProvisioned
        FoundRegistrations   = $foundRegistrations
        AlreadyAbsent        = $alreadyAbsent
        FailedItems          = $result.FailedItems
        BeforeReportPath     = $beforePath
    }
    [System.IO.File]::WriteAllText($afterPath, (ConvertTo-JsonCompat -InputObject $afterReport -Depth 8), (New-Object System.Text.UTF8Encoding($true)))
    Write-Log ("After report: {0}" -f $afterPath) -Level INFO

    $result.Details['BeforeReport'] = $beforePath
    $result.Details['AfterReport'] = $afterPath
    $result.Details['RemovedRegistrations'] = $removedRegistrations
    $result.Details['RemovedProvisioned'] = $removedProvisioned

    if (-not $Apply) {
        Write-Log 'Preview only. Nothing removed. Re-run with -Apply to delete.' -Level WARN
        $result = Complete-CleanupResult -Result $result -Status Success
    }
    elseif ($result.FailedItems -gt 0) {
        $result = Complete-CleanupResult -Result $result -Status Partial
    }
    else {
        $result = Complete-CleanupResult -Result $result -Status Success
        Write-Log 'Completed. Reboot recommended after verification.' -Level OK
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
