<#
.SYNOPSIS
    Очистка старых архивных журналов Windows.
.DESCRIPTION
    Удаляет файлы старше заданного количества дней из:
      - C:\Windows\Logs\CBS
      - C:\Windows\Logs\DISM
      - C:\Windows\Logs\MoSetup
      - C:\Windows\Panther
      - WER ReportArchive и ReportQueue
      - Minidump
    Активные журналы и MEMORY.DMP не удаляются.
.PARAMETER Days
    Возраст файлов в днях. По умолчанию 30.
#>

#Requires -RunAsAdministrator

param(
    [ValidateRange(1,3650)]
    [int]$Days = 30
)

try {
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $OutputEncoding = [Console]::OutputEncoding
} catch {}

$cutoff = (Get-Date).AddDays(-$Days)
$paths = @(
    "$env:SystemRoot\Logs\CBS",
    "$env:SystemRoot\Logs\DISM",
    "$env:SystemRoot\Logs\MoSetup",
    "$env:SystemRoot\Panther",
    "$env:ProgramData\Microsoft\Windows\WER\ReportArchive",
    "$env:ProgramData\Microsoft\Windows\WER\ReportQueue",
    "$env:SystemRoot\Minidump"
)

$totalFreed = [int64]0
$deleted = 0
$failed = 0

foreach ($path in $paths) {
    if (-not (Test-Path -LiteralPath $path)) { continue }

    Write-Host "Обработка: $path" -ForegroundColor Cyan

    $files = Get-ChildItem -LiteralPath $path -Recurse -Force -File -ErrorAction SilentlyContinue |
        Where-Object {
            $_.LastWriteTime -lt $cutoff -and
            $_.Name -notin @("CBS.log", "DISM.log", "setupact.log", "setuperr.log")
        }

    foreach ($file in $files) {
        try {
            $size = $file.Length
            Remove-Item -LiteralPath $file.FullName -Force -ErrorAction Stop
            $totalFreed += $size
            $deleted++
        }
        catch {
            $failed++
        }
    }

    Get-ChildItem -LiteralPath $path -Recurse -Force -Directory -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending |
        ForEach-Object {
            if (-not (Get-ChildItem -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue)) {
                Remove-Item -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue
            }
        }
}

Write-Host ""
Write-Host "Удалено файлов: $deleted" -ForegroundColor Green
Write-Host "Не удалось удалить: $failed" -ForegroundColor Yellow
Write-Host "Освобождено: $([math]::Round($totalFreed/1GB,2)) ГБ ($([math]::Round($totalFreed/1MB,2)) МБ)" -ForegroundColor Green
