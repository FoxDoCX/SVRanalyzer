<#
.SYNOPSIS
    Очистка старых журналов IIS и HTTPERR.
.PARAMETER Days
    Возраст файлов в днях. По умолчанию 30.
.DESCRIPTION
    Удаляет старые журналы из:
      - C:\inetpub\logs\LogFiles
      - C:\Windows\System32\LogFiles\HTTPERR
    Службы IIS не останавливаются.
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
    "$env:SystemDrive\inetpub\logs\LogFiles",
    "$env:SystemRoot\System32\LogFiles\HTTPERR"
)

$totalFreed = [int64]0
$deleted = 0
$failed = 0

foreach ($path in $paths) {
    if (-not (Test-Path -LiteralPath $path)) {
        Write-Host "Папка отсутствует: $path" -ForegroundColor DarkGray
        continue
    }

    Write-Host "Обработка: $path" -ForegroundColor Cyan

    Get-ChildItem -LiteralPath $path -Recurse -Force -File -ErrorAction SilentlyContinue |
        Where-Object { $_.LastWriteTime -lt $cutoff } |
        ForEach-Object {
            try {
                $size = $_.Length
                Remove-Item -LiteralPath $_.FullName -Force -ErrorAction Stop
                $totalFreed += $size
                $deleted++
            }
            catch {
                $failed++
            }
        }
}

Write-Host ""
Write-Host "Удалено файлов: $deleted" -ForegroundColor Green
Write-Host "Не удалось удалить: $failed" -ForegroundColor Yellow
Write-Host "Освобождено: $([math]::Round($totalFreed/1GB,2)) ГБ ($([math]::Round($totalFreed/1MB,2)) МБ)" -ForegroundColor Green
