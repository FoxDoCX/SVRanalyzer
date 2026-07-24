<#
.SYNOPSIS
    Очистка зависших заданий печати.
.DESCRIPTION
    Останавливает службу Spooler, удаляет файлы из очереди печати,
    запускает службу и выводит результат.
.NOTES
    Будут удалены все текущие задания печати.
#>

#Requires -RunAsAdministrator

try {
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $OutputEncoding = [Console]::OutputEncoding
} catch {}

$spoolPath = "$env:SystemRoot\System32\spool\PRINTERS"

function Get-FolderSizeBytes {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) { return [int64]0 }
    $sum = (Get-ChildItem -LiteralPath $Path -Recurse -Force -File -ErrorAction SilentlyContinue |
        Measure-Object Length -Sum).Sum
    if ($null -eq $sum) { return [int64]0 }
    return [int64]$sum
}

$before = Get-FolderSizeBytes -Path $spoolPath
$service = Get-Service -Name Spooler -ErrorAction Stop
$wasRunning = ($service.Status -eq "Running")

Write-Host "Остановка службы печати..." -ForegroundColor Cyan
Stop-Service -Name Spooler -Force -ErrorAction Stop

try {
    if (Test-Path -LiteralPath $spoolPath) {
        Get-ChildItem -LiteralPath $spoolPath -Force -ErrorAction SilentlyContinue |
            Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
    }
}
finally {
    Write-Host "Запуск службы печати..." -ForegroundColor Cyan
    Start-Service -Name Spooler -ErrorAction SilentlyContinue
}

$after = Get-FolderSizeBytes -Path $spoolPath
$freed = [math]::Max([int64]0, [int64]($before-$after))
$status = (Get-Service -Name Spooler).Status

Write-Host "Очередь печати очищена." -ForegroundColor Green
Write-Host "Состояние Spooler: $status" -ForegroundColor Green
Write-Host "Освобождено: $([math]::Round($freed/1MB,2)) МБ" -ForegroundColor Green
