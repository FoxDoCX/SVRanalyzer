<#
.SYNOPSIS
    Очистка кэша Mozilla Firefox для всех пользователей сервера.
.DESCRIPTION
    Закрывает Firefox и очищает только кэшированные данные.
    Закладки, пароли, история, расширения и настройки не удаляются.
.NOTES
    Требуется запуск от имени администратора.
#>

#Requires -RunAsAdministrator

try {
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $OutputEncoding = [Console]::OutputEncoding
} catch {}

$ErrorActionPreference = "Continue"
$totalFreedBytes = [int64]0
$processedUsers = 0
$processedProfiles = 0
$failedObjects = 0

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

function Clear-FolderContent {
    param([Parameter(Mandatory=$true)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
        return [int64]0
    }

    $before = Get-FolderSizeBytes -Path $Path

    try {
        Get-ChildItem -LiteralPath $Path -Force -ErrorAction SilentlyContinue |
            Remove-Item -Recurse -Force -ErrorAction Stop
    }
    catch {
        $script:failedObjects++
        Write-Warning "Не удалось полностью очистить: $Path. $($_.Exception.Message)"
    }

    $after = Get-FolderSizeBytes -Path $Path
    return [math]::Max([int64]0, [int64]($before - $after))
}

Write-Host "Остановка процессов Mozilla Firefox..." -ForegroundColor Cyan
Get-Process -Name "firefox" -ErrorAction SilentlyContinue |
    Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 2

$userDirs = Get-ChildItem -LiteralPath "$env:SystemDrive\Users" -Directory -Force -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -notin @("Default", "Default User", "All Users", "Public") }

foreach ($userDir in $userDirs) {
    $profilesRoot = Join-Path -Path $userDir.FullName -ChildPath "AppData\Local\Mozilla\Firefox\Profiles"

    if (-not (Test-Path -LiteralPath $profilesRoot -PathType Container)) {
        continue
    }

    Write-Host "Обработка пользователя: $($userDir.Name)" -ForegroundColor Yellow
    $processedUsers++

    $profiles = Get-ChildItem -LiteralPath $profilesRoot -Directory -Force -ErrorAction SilentlyContinue

    foreach ($profile in $profiles) {
        $processedProfiles++
        Write-Host "  Профиль: $($profile.Name)" -ForegroundColor Gray

        $cachePaths = @(
            (Join-Path $profile.FullName "cache2"),
            (Join-Path $profile.FullName "startupCache"),
            (Join-Path $profile.FullName "shader-cache"),
            (Join-Path $profile.FullName "jumpListCache"),
            (Join-Path $profile.FullName "thumbnails")
        )

        foreach ($cachePath in $cachePaths) {
            if (-not (Test-Path -LiteralPath $cachePath -PathType Container)) {
                continue
            }

            $freed = Clear-FolderContent -Path $cachePath
            $totalFreedBytes += $freed

            Write-Host "    Очищено: $cachePath; освобождено $([math]::Round($freed / 1MB, 2)) МБ" -ForegroundColor DarkGray
        }
    }
}

Write-Host ""
Write-Host "--- Отчет об очистке ---" -ForegroundColor Green
Write-Host "Обработано пользователей: $processedUsers" -ForegroundColor Green
Write-Host "Обработано профилей Firefox: $processedProfiles" -ForegroundColor Green
Write-Host "Не полностью очищено объектов: $failedObjects" -ForegroundColor Yellow
Write-Host "Всего освобождено: $([math]::Round($totalFreedBytes / 1GB, 2)) ГБ ($([math]::Round($totalFreedBytes / 1MB, 2)) МБ)" -ForegroundColor Green
Write-Host "Очистка кэша Mozilla Firefox завершена." -ForegroundColor Green
