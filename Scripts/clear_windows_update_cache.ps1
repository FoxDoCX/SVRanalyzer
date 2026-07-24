<#
.SYNOPSIS
    Безопасная очистка кэша загрузок Windows Update.
.DESCRIPTION
    Проверяет отсутствие активной перезагрузки после обновлений,
    останавливает службы Windows Update и BITS,
    очищает только SoftwareDistribution\Download,
    затем запускает службы обратно.
.NOTES
    Требуется запуск от имени администратора.
#>

#Requires -RunAsAdministrator

try {
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $OutputEncoding = [Console]::OutputEncoding
} catch {}

$cachePath = "$env:SystemRoot\SoftwareDistribution\Download"

function Get-FolderSizeBytes {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) { return [int64]0 }
    $sum = (Get-ChildItem -LiteralPath $Path -Recurse -Force -File -ErrorAction SilentlyContinue |
        Measure-Object Length -Sum).Sum
    if ($null -eq $sum) { return [int64]0 }
    return [int64]$sum
}

$rebootPending = (Test-Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending") -or
                 (Test-Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")

if ($rebootPending) {
    Write-Warning "Обнаружена ожидающая перезагрузка после обновлений. Очистка отменена."
    exit 2
}

$before = Get-FolderSizeBytes -Path $cachePath
Write-Host "Размер кэша до очистки: $([math]::Round($before/1MB,2)) МБ" -ForegroundColor Cyan

$services = @("wuauserv", "bits")
$initialStates = @{}

foreach ($serviceName in $services) {
    $service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    if ($service) {
        $initialStates[$serviceName] = $service.Status
        if ($service.Status -ne "Stopped") {
            Stop-Service -Name $serviceName -Force -ErrorAction Stop
        }
    }
}

try {
    if (Test-Path -LiteralPath $cachePath) {
        Get-ChildItem -LiteralPath $cachePath -Force -ErrorAction SilentlyContinue |
            Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
    }
}
finally {
    foreach ($serviceName in $services) {
        if ($initialStates[$serviceName] -eq "Running") {
            Start-Service -Name $serviceName -ErrorAction SilentlyContinue
        }
    }
}

$after = Get-FolderSizeBytes -Path $cachePath
$freed = [math]::Max([int64]0, [int64]($before-$after))

Write-Host "Очистка завершена." -ForegroundColor Green
Write-Host "Освобождено: $([math]::Round($freed/1GB,2)) ГБ ($([math]::Round($freed/1MB,2)) МБ)" -ForegroundColor Green
