<#
.SYNOPSIS
    Аудит использования диска Windows Server без удаления данных.
.DESCRIPTION
    Формирует читаемый текстовый отчет:
      - сведения о системе;
      - локальные диски;
      - размеры типовых каталогов;
      - размеры пользовательских профилей;
      - 30 крупнейших файлов;
      - сведения о теневых копиях;
      - анализ WinSxS;
      - признаки ожидающей перезагрузки.
.NOTES
    Ничего не удаляет.
    Требуется запуск от имени администратора.
    Отчет сохраняется в UTF-8 с BOM.
#>

#Requires -RunAsAdministrator

$ErrorActionPreference = "SilentlyContinue"

try {
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $OutputEncoding = [Console]::OutputEncoding
} catch {}

$systemDrive = $env:SystemDrive
$reportPath = Join-Path $systemDrive ("Server_Disk_Audit_{0}.txt" -f (Get-Date -Format "yyyy-MM-dd_HH-mm-ss"))

function Add-ReportLine {
    param([string]$Text = "")
    Add-Content -LiteralPath $reportPath -Value $Text -Encoding UTF8
}

function Add-Section {
    param([string]$Title)
    Add-ReportLine ""
    Add-ReportLine ("=" * 70)
    Add-ReportLine $Title
    Add-ReportLine ("=" * 70)
}

function Get-FolderSizeBytes {
    param([Parameter(Mandatory=$true)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path)) {
        return [int64]0
    }

    $sum = (
        Get-ChildItem -LiteralPath $Path -Recurse -Force -File -ErrorAction SilentlyContinue |
        Measure-Object -Property Length -Sum
    ).Sum

    if ($null -eq $sum) {
        return [int64]0
    }

    return [int64]$sum
}

function Format-Size {
    param([int64]$Bytes)

    if ($Bytes -ge 1TB) { return ("{0:N2} ТБ" -f ($Bytes / 1TB)) }
    if ($Bytes -ge 1GB) { return ("{0:N2} ГБ" -f ($Bytes / 1GB)) }
    if ($Bytes -ge 1MB) { return ("{0:N2} МБ" -f ($Bytes / 1MB)) }
    if ($Bytes -ge 1KB) { return ("{0:N2} КБ" -f ($Bytes / 1KB)) }
    return "$Bytes байт"
}

# Создаем файл отчета в UTF-8 с BOM
[System.IO.File]::WriteAllText(
    $reportPath,
    "ОТЧЕТ ПО ИСПОЛЬЗОВАНИЮ ДИСКА WINDOWS SERVER`r`n",
    (New-Object System.Text.UTF8Encoding($true))
)

Add-ReportLine "Дата: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
Add-ReportLine "Сервер: $env:COMPUTERNAME"

Add-Section "1. ОПЕРАЦИОННАЯ СИСТЕМА"

$os = Get-CimInstance Win32_OperatingSystem
Add-ReportLine "Название: $($os.Caption)"
Add-ReportLine "Версия: $($os.Version)"
Add-ReportLine "Сборка: $($os.BuildNumber)"
Add-ReportLine "Последняя загрузка: $($os.LastBootUpTime)"
Add-ReportLine "Аптайм, дней: $([math]::Round(((Get-Date) - $os.LastBootUpTime).TotalDays, 1))"

Add-Section "2. ЛОКАЛЬНЫЕ ДИСКИ"

$disks = Get-CimInstance Win32_LogicalDisk -Filter "DriveType=3"
foreach ($disk in $disks) {
    $freePercent = if ($disk.Size) { [math]::Round(($disk.FreeSpace / $disk.Size) * 100, 1) } else { 0 }

    Add-ReportLine ""
    Add-ReportLine "Диск: $($disk.DeviceID)"
    Add-ReportLine "Метка: $($disk.VolumeName)"
    Add-ReportLine "Размер: $(Format-Size $disk.Size)"
    Add-ReportLine "Свободно: $(Format-Size $disk.FreeSpace) ($freePercent%)"
}

Add-Section "3. РАЗМЕРЫ ТИПОВЫХ КАТАЛОГОВ"

$paths = @(
    "$systemDrive\Users",
    "$systemDrive\Windows\Installer",
    "$systemDrive\Windows\WinSxS",
    "$systemDrive\Windows\Temp",
    "$systemDrive\Windows\SoftwareDistribution\Download",
    "$systemDrive\Windows\Logs",
    "$systemDrive\Windows\System32\winevt\Logs",
    "$systemDrive\Windows\System32\spool\PRINTERS",
    "$systemDrive\ProgramData\Microsoft\Windows\WER",
    "$systemDrive\ProgramData\Kaspersky Lab",
    "$systemDrive\ProgramData\KasperskyLab",
    "$systemDrive\ProgramData\Veeam",
    "$systemDrive\Program Files\Microsoft SQL Server",
    "$systemDrive\Program Files\PostgreSQL",
    "$systemDrive\inetpub\logs\LogFiles"
)

$folderResults = foreach ($path in $paths | Select-Object -Unique) {
    if (Test-Path -LiteralPath $path) {
        [PSCustomObject]@{
            Path = $path
            Size = Get-FolderSizeBytes -Path $path
        }
    }
}

foreach ($item in ($folderResults | Sort-Object Size -Descending)) {
    Add-ReportLine ("{0,-70} {1,12}" -f $item.Path, (Format-Size $item.Size))
}

Add-Section "4. ПРОФИЛИ ПОЛЬЗОВАТЕЛЕЙ"

$userResults = foreach ($userDir in (Get-ChildItem "$systemDrive\Users" -Directory -Force -ErrorAction SilentlyContinue)) {
    [PSCustomObject]@{
        Name = $userDir.Name
        Size = Get-FolderSizeBytes -Path $userDir.FullName
        Modified = $userDir.LastWriteTime
    }
}

foreach ($user in ($userResults | Sort-Object Size -Descending)) {
    Add-ReportLine ("{0,-30} {1,12}   Изменен: {2}" -f $user.Name, (Format-Size $user.Size), $user.Modified)
}

Add-Section "5. 30 КРУПНЕЙШИХ ФАЙЛОВ НА СИСТЕМНОМ ДИСКЕ"

$largestFiles = Get-ChildItem "$systemDrive\" -Recurse -Force -File -ErrorAction SilentlyContinue |
    Sort-Object Length -Descending |
    Select-Object -First 30

$index = 1
foreach ($file in $largestFiles) {
    Add-ReportLine ""
    Add-ReportLine ("{0}. Размер: {1}" -f $index, (Format-Size $file.Length))
    Add-ReportLine "   Путь: $($file.FullName)"
    Add-ReportLine "   Изменен: $($file.LastWriteTime)"
    $index++
}

Add-Section "6. ОЖИДАЮЩАЯ ПЕРЕЗАГРУЗКА"

$pendingCBS = Test-Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending"
$pendingWU  = Test-Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"
$pendingRename = $null -ne (Get-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager" -Name PendingFileRenameOperations -ErrorAction SilentlyContinue)

Add-ReportLine "Component Based Servicing: $pendingCBS"
Add-ReportLine "Windows Update: $pendingWU"
Add-ReportLine "PendingFileRenameOperations: $pendingRename"
Add-ReportLine ""
if ($pendingCBS -or $pendingWU -or $pendingRename) {
    Add-ReportLine "ИТОГ: сервер ожидает перезагрузку."
} else {
    Add-ReportLine "ИТОГ: признаков ожидающей перезагрузки не обнаружено."
}

Add-Section "7. ТЕНЕВЫЕ КОПИИ"

$vssOutput = & vssadmin list shadowstorage 2>&1
if ($vssOutput) {
    foreach ($line in $vssOutput) {
        Add-ReportLine ([string]$line)
    }
} else {
    Add-ReportLine "Сведения не получены."
}

Add-Section "8. АНАЛИЗ ХРАНИЛИЩА КОМПОНЕНТОВ WINSXS"

$dismOutput = & dism.exe /English /Online /Cleanup-Image /AnalyzeComponentStore 2>&1
if ($dismOutput) {
    foreach ($line in $dismOutput) {
        Add-ReportLine ([string]$line)
    }
} else {
    Add-ReportLine "Сведения DISM не получены."
}

Add-Section "9. ЗАВЕРШЕНИЕ"

Add-ReportLine "Аудит завершен."
Add-ReportLine "Отчет: $reportPath"

Write-Host ""
Write-Host "Аудит завершен." -ForegroundColor Green
Write-Host "Отчет: $reportPath" -ForegroundColor Green
