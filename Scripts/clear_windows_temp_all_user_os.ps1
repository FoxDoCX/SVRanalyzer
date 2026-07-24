<#
.SYNOPSIS
    Очистка временных файлов всех пользовательских профилей и C:\Windows\Temp.
.DESCRIPTION
    Очищает:
      - C:\Users\<пользователь>\AppData\Local\Temp
      - C:\Windows\Temp

    Удаляются только доступные файлы и папки внутри Temp.
    Занятые системой объекты пропускаются.
    Требуется запуск от имени администратора.
.NOTES
    Date: July 2026
#>

#Requires -RunAsAdministrator

$ErrorActionPreference = "Continue"
$totalFreedBytes = 0
$deletedFiles = 0
$deletedDirectories = 0
$failedItems = 0
$processedTempFolders = 0

function Get-DirectorySize {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    $size = (
        Get-ChildItem -LiteralPath $Path -Recurse -Force -File -ErrorAction SilentlyContinue |
        Measure-Object -Property Length -Sum
    ).Sum

    if ($null -eq $size) {
        return 0
    }

    return [int64]$size
}

function Clear-TempDirectory {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
        return
    }

    $script:processedTempFolders++
    $sizeBefore = Get-DirectorySize -Path $Path

    Write-Host "`nОчистка: $Description" -ForegroundColor Cyan
    Write-Host "Путь: $Path" -ForegroundColor DarkGray
    Write-Host "Размер до очистки: $([math]::Round($sizeBefore / 1MB, 2)) МБ" -ForegroundColor Gray

    $items = Get-ChildItem -LiteralPath $Path -Force -ErrorAction SilentlyContinue

    foreach ($item in $items) {
        try {
            if ($item.PSIsContainer) {
                Remove-Item -LiteralPath $item.FullName -Recurse -Force -ErrorAction Stop
                $script:deletedDirectories++
            }
            else {
                Remove-Item -LiteralPath $item.FullName -Force -ErrorAction Stop
                $script:deletedFiles++
            }
        }
        catch {
            $script:failedItems++
            Write-Warning "Не удалось удалить: $($item.FullName). $($_.Exception.Message)"
        }
    }

    $sizeAfter = Get-DirectorySize -Path $Path
    $freedBytes = [math]::Max(0, $sizeBefore - $sizeAfter)
    $script:totalFreedBytes += $freedBytes

    Write-Host "Освобождено: $([math]::Round($freedBytes / 1MB, 2)) МБ" -ForegroundColor Green
}

Write-Host "Запуск очистки временных файлов..." -ForegroundColor Yellow

# 1. Системная временная папка
Clear-TempDirectory -Path "C:\Windows\Temp" -Description "Системная папка Windows Temp"

# 2. Временные папки всех локальных профилей пользователей
$userProfiles = Get-ChildItem -LiteralPath "C:\Users" -Directory -Force -ErrorAction SilentlyContinue |
    Where-Object {
        $_.Name -notin @("Default", "Default User", "All Users", "Public")
    }

foreach ($userProfile in $userProfiles) {
    $userTempPath = Join-Path -Path $userProfile.FullName -ChildPath "AppData\Local\Temp"
    Clear-TempDirectory -Path $userTempPath -Description "Temp пользователя $($userProfile.Name)"
}

Write-Host "`n--- Итоговый отчет ---" -ForegroundColor Yellow
Write-Host "Обработано папок Temp: $processedTempFolders"
Write-Host "Удалено файлов: $deletedFiles"
Write-Host "Удалено папок: $deletedDirectories"
Write-Host "Не удалось удалить объектов: $failedItems"
Write-Host "Всего освобождено: $([math]::Round($totalFreedBytes / 1GB, 2)) ГБ ($([math]::Round($totalFreedBytes / 1MB, 2)) МБ)" -ForegroundColor Green
Write-Host "Очистка завершена. Занятые системой файлы были пропущены." -ForegroundColor Green
