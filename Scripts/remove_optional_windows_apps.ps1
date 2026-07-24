<#
.SYNOPSIS
    Windows Apps Remover v2 для Windows 10.

.DESCRIPTION
    Удаляет только заранее определенные необязательные встроенные Appx-приложения:
      1. Отдельно для каждой учетной записи, в которой пакет зарегистрирован.
      2. Из provisioned packages, чтобы приложения не устанавливались новым пользователям.

    Скрипт не удаляет Win32/MSI/EXE-программы и не затрагивает системные библиотеки,
    Microsoft Store, App Installer, Windows Security, Edge/WebView2, оболочку Windows,
    VCLibs, UI.Xaml и .NET Native.

    Без параметра -Apply выполняется только предварительный просмотр.

.PARAMETER Apply
    Выполнить реальное удаление.

.PARAMETER Keep
    Дополнительные пакеты, которые нужно сохранить.
    Пример:
    -Keep Microsoft.WindowsCamera,Microsoft.WindowsMaps

.NOTES
    Запускать в Windows PowerShell 5.1 от имени администратора.
#>

#Requires -RunAsAdministrator

[CmdletBinding()]
param(
    [switch]$Apply,
    [string[]]$Keep = @()
)

try {
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $OutputEncoding = [Console]::OutputEncoding
} catch {}

$ErrorActionPreference = "Continue"

# Удаляем только этот явный список необязательных приложений.
$TargetPackages = @(
    "Microsoft.3DBuilder",
    "Microsoft.Microsoft3DViewer",
    "Microsoft.BingFinance",
    "Microsoft.BingFoodAndDrink",
    "Microsoft.BingHealthAndFitness",
    "Microsoft.BingNews",
    "Microsoft.BingSports",
    "Microsoft.BingTravel",
    "Microsoft.BingWeather",
    "Microsoft.GetHelp",
    "Microsoft.Getstarted",
    "Microsoft.Messaging",
    "Microsoft.MicrosoftOfficeHub",
    "Microsoft.MicrosoftSolitaireCollection",
    "Microsoft.MixedReality.Portal",
    "Microsoft.NetworkSpeedTest",
    "Microsoft.Office.OneNote",
    "Microsoft.Office.Sway",
    "Microsoft.OneConnect",
    "Microsoft.People",
    "Microsoft.Print3D",
    "Microsoft.SkypeApp",
    "Microsoft.Wallet",
    "Microsoft.WindowsAlarms",
    "Microsoft.WindowsCamera",
    "Microsoft.WindowsFeedbackHub",
    "Microsoft.WindowsMaps",
    "Microsoft.WindowsPhone",
    "Microsoft.WindowsSoundRecorder",
    "Microsoft.XboxApp",
    "Microsoft.XboxGameOverlay",
    "Microsoft.XboxGamingOverlay",
    "Microsoft.XboxIdentityProvider",
    "Microsoft.XboxSpeechToTextOverlay",
    "Microsoft.YourPhone",
    "Microsoft.ZuneMusic",
    "Microsoft.ZuneVideo",
    "Microsoft.549981C3F5F10",
    "microsoft.windowscommunicationsapps"
)

# Эти приложения сохраняются по умолчанию.
$DefaultKeep = @(
    "Microsoft.Windows.Photos",
    "Microsoft.ScreenSketch",
    "MicrosoftCorporationII.QuickAssist",
    "Microsoft.WindowsCalculator",
    "Microsoft.WindowsNotepad",
    "Microsoft.MSPaint",
    "Microsoft.WindowsTerminal"
)

# Дополнительная защита системных и инфраструктурных пакетов.
$ProtectedPatterns = @(
    "Microsoft.AAD.BrokerPlugin",
    "Microsoft.AccountsControl",
    "Microsoft.AppResolverUX",
    "Microsoft.AsyncTextService",
    "Microsoft.BioEnrollment",
    "Microsoft.CredDialogHost",
    "Microsoft.DesktopAppInstaller",
    "Microsoft.ECApp",
    "Microsoft.LockApp",
    "Microsoft.MicrosoftEdge",
    "Microsoft.NET.Native.",
    "Microsoft.PPIProjection",
    "Microsoft.SecHealthUI",
    "Microsoft.StorePurchaseApp",
    "Microsoft.UI.Xaml",
    "Microsoft.VCLibs",
    "Microsoft.Win32WebViewHost",
    "Microsoft.Windows.Apprep.ChxApp",
    "Microsoft.Windows.AssignedAccessLockApp",
    "Microsoft.Windows.CallingShellApp",
    "Microsoft.Windows.CapturePicker",
    "Microsoft.Windows.CloudExperienceHost",
    "Microsoft.Windows.ContentDeliveryManager",
    "Microsoft.Windows.Cortana",
    "Microsoft.Windows.OOBE",
    "Microsoft.Windows.ParentalControls",
    "Microsoft.Windows.PeopleExperienceHost",
    "Microsoft.Windows.PinningConfirmationDialog",
    "Microsoft.Windows.Search",
    "Microsoft.Windows.ShellExperienceHost",
    "Microsoft.Windows.StartMenuExperienceHost",
    "Microsoft.WindowsStore",
    "MicrosoftWindows.Client.",
    "MicrosoftWindows.UndockedDevKit",
    "MicrosoftWebView2"
)

$AllKeep = @($DefaultKeep + $Keep) | Sort-Object -Unique
$timestamp = Get-Date -Format "yyyy-MM-dd_HH-mm-ss"
$logPath = Join-Path $env:SystemDrive "WindowsApps_Removal_v2_$timestamp.log"

[System.IO.File]::WriteAllText(
    $logPath,
    "Журнал Windows Apps Remover v2`r`n",
    (New-Object System.Text.UTF8Encoding($true))
)

function Write-Log {
    param(
        [string]$Message,
        [ValidateSet("INFO","OK","WARN","ERROR")]
        [string]$Level = "INFO"
    )

    $line = "{0} [{1}] {2}" -f (Get-Date -Format "yyyy-MM-dd HH:mm:ss"), $Level, $Message
    Add-Content -LiteralPath $logPath -Value $line -Encoding UTF8

    switch ($Level) {
        "OK"    { Write-Host $line -ForegroundColor Green }
        "WARN"  { Write-Host $line -ForegroundColor Yellow }
        "ERROR" { Write-Host $line -ForegroundColor Red }
        default { Write-Host $line }
    }
}

function Test-IsProtected {
    param([Parameter(Mandatory=$true)][string]$Name)

    if ($AllKeep -contains $Name) {
        return $true
    }

    foreach ($pattern in $ProtectedPatterns) {
        if ($Name -like "$pattern*") {
            return $true
        }
    }

    return $false
}

function Get-SidString {
    param($PackageUserInfo)

    if ($null -eq $PackageUserInfo) {
        return $null
    }

    if ($PackageUserInfo.UserSecurityId) {
        if ($PackageUserInfo.UserSecurityId.Value) {
            return [string]$PackageUserInfo.UserSecurityId.Value
        }

        return [string]$PackageUserInfo.UserSecurityId
    }

    return $null
}

$os = Get-CimInstance Win32_OperatingSystem
Write-Log "Компьютер: $env:COMPUTERNAME"
Write-Log "ОС: $($os.Caption), версия $($os.Version), сборка $($os.BuildNumber)"
Write-Log "Режим: $(if ($Apply) {'УДАЛЕНИЕ'} else {'ПРЕДВАРИТЕЛЬНЫЙ ПРОСМОТР'})"
Write-Log "Сохраняемые пакеты: $($AllKeep -join ', ')"

if ($os.ProductType -ne 1) {
    Write-Log "Обнаружена серверная ОС. Скрипт предназначен для клиентской Windows." "ERROR"
    exit 10
}

$effectiveTargets = $TargetPackages |
    Sort-Object -Unique |
    Where-Object { -not (Test-IsProtected -Name $_) }

$foundRegistrations = 0
$removedRegistrations = 0
$removedProvisioned = 0
$alreadyAbsent = 0
$failed = 0

Write-Host ""
Write-Host "Этап 1. Удаление регистрации пакетов по SID пользователей..." -ForegroundColor Cyan

foreach ($target in $effectiveTargets) {
    $packages = @(Get-AppxPackage -AllUsers -Name $target -ErrorAction SilentlyContinue)

    if ($packages.Count -eq 0) {
        $alreadyAbsent++
        continue
    }

    foreach ($package in $packages) {
        $userInfos = @($package.PackageUserInformation)

        if ($userInfos.Count -eq 0) {
            Write-Log "У пакета нет зарегистрированных пользователей: $($package.PackageFullName)" "WARN"
            continue
        }

        foreach ($userInfo in $userInfos) {
            $sid = Get-SidString -PackageUserInfo $userInfo
            $state = [string]$userInfo.InstallState

            if ([string]::IsNullOrWhiteSpace($sid)) {
                Write-Log "Не удалось определить SID для пакета $($package.PackageFullName)." "WARN"
                continue
            }

            if ($state -and $state -notmatch "Installed|Staged") {
                Write-Log "Пропуск состояния '$state': $($package.Name), SID $sid"
                continue
            }

            $foundRegistrations++
            Write-Log "Найдена регистрация: $($package.Name), SID $sid, состояние $state"

            if (-not $Apply) {
                Write-Log "ПРЕДПРОСМОТР: регистрация была бы удалена для SID $sid." "WARN"
                continue
            }

            try {
                Remove-AppxPackage -Package $package.PackageFullName -User $sid -ErrorAction Stop
                $removedRegistrations++
                Write-Log "Удалена регистрация: $($package.PackageFullName), SID $sid" "OK"
            }
            catch {
                $failed++
                Write-Log ("Ошибка удаления {0} для SID {1}: {2}" -f $package.PackageFullName, $sid, $_.Exception.Message) "ERROR"
            }
        }
    }
}

Write-Host ""
Write-Host "Этап 2. Удаление provisioned packages для новых пользователей..." -ForegroundColor Cyan

$provisioned = @(Get-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue)

foreach ($target in $effectiveTargets) {
    $matches = @($provisioned | Where-Object { $_.DisplayName -eq $target })

    foreach ($package in $matches) {
        Write-Log "Найден provisioned package: $($package.DisplayName) | $($package.PackageName)"

        if (-not $Apply) {
            Write-Log "ПРЕДПРОСМОТР: provisioned package был бы удален." "WARN"
            continue
        }

        try {
            Remove-AppxProvisionedPackage -Online -PackageName $package.PackageName -AllUsers -ErrorAction Stop | Out-Null
            $removedProvisioned++
            Write-Log "Удален provisioned package: $($package.PackageName)" "OK"
        }
        catch {
            $failed++
            Write-Log "Ошибка удаления provisioned package $($package.PackageName): $($_.Exception.Message)" "ERROR"
        }
    }
}

Write-Host ""
Write-Host "---------------- ИТОГ ----------------" -ForegroundColor Cyan
Write-Host "Найдено пользовательских регистраций: $foundRegistrations"
Write-Host "Удалено пользовательских регистраций: $removedRegistrations" -ForegroundColor Green
Write-Host "Удалено provisioned packages: $removedProvisioned" -ForegroundColor Green
Write-Host "Целевых пакетов уже отсутствовало: $alreadyAbsent"
Write-Host "Ошибок: $failed" -ForegroundColor $(if ($failed) {"Yellow"} else {"Green"})
Write-Host "Журнал: $logPath"

if (-not $Apply) {
    Write-Host ""
    Write-Host "Ничего не удалено. Для удаления повторите запуск с параметром -Apply." -ForegroundColor Yellow
}
else {
    Write-Host ""
    Write-Host "Работа завершена. После проверки рекомендуется перезагрузить компьютер." -ForegroundColor Green
}
