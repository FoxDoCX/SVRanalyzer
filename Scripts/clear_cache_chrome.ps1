<#
.SYNOPSIS
    Очистка кэша Google Chrome для всех пользователей сервера.
.DESCRIPTION
    Скрипт закрывает Chrome, находит профили браузера в C:\Users
    и очищает только кэшированные данные. Закладки, пароли,
    история и настройки профилей не удаляются.
.NOTES
    Требуется запуск от имени администратора.
#>

#Requires -RunAsAdministrator

# Для корректного отображения русского текста в консоли Windows PowerShell 5.1
try {
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $OutputEncoding = [Console]::OutputEncoding
} catch {
    # Если изменение кодировки недоступно, продолжаем без остановки скрипта
}

$directoriesToClean = @(
    "Cache",
    "Cache_Data",
    "Code Cache",
    "GPUCache",
    "DawnCache",
    "Service Worker\CacheStorage",
    "ShaderCache",
    "GrShaderCache",
    "Media Cache"
)

$totalFreedBytes = [int64]0
$processedUsers = 0
$processedProfiles = 0
$failedObjects = 0

function Get-FolderSize {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    $sum = (
        Get-ChildItem -LiteralPath $Path -Recurse -Force -File -ErrorAction SilentlyContinue |
        Measure-Object -Property Length -Sum
    ).Sum

    if ($null -eq $sum) {
        return [int64]0
    }

    return [int64]$sum
}

Write-Host "Остановка процессов Google Chrome..." -ForegroundColor Cyan
Get-Process -Name "chrome" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 2

$userDirs = Get-ChildItem -LiteralPath "C:\Users" -Directory -Force -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -notin @("Default", "Default User", "All Users", "Public") }

foreach ($userDir in $userDirs) {
    $chromeUserData = Join-Path -Path $userDir.FullName -ChildPath "AppData\Local\Google\Chrome\User Data"

    if (-not (Test-Path -LiteralPath $chromeUserData -PathType Container)) {
        continue
    }

    Write-Host "Обработка пользователя: $($userDir.Name)" -ForegroundColor Yellow

    $profiles = Get-ChildItem -LiteralPath $chromeUserData -Directory -Force -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -eq "Default" -or $_.Name -match "^Profile \d+$" }

    foreach ($profile in $profiles) {
        $processedProfiles++

        foreach ($relativePath in $directoriesToClean) {
            $targetPath = Join-Path -Path $profile.FullName -ChildPath $relativePath

            if (-not (Test-Path -LiteralPath $targetPath -PathType Container)) {
                continue
            }

            $sizeBefore = Get-FolderSize -Path $targetPath

            try {
                Get-ChildItem -LiteralPath $targetPath -Force -ErrorAction SilentlyContinue |
                    Remove-Item -Recurse -Force -ErrorAction Stop
            }
            catch {
                $failedObjects++
                Write-Warning "Не удалось полностью очистить: $targetPath. $($_.Exception.Message)"
            }

            $sizeAfter = Get-FolderSize -Path $targetPath
            $freedBytes = [math]::Max([int64]0, [int64]($sizeBefore - $sizeAfter))
            $totalFreedBytes += $freedBytes

            Write-Host "  Очищено: $targetPath; освобождено $([math]::Round($freedBytes / 1MB, 2)) МБ" -ForegroundColor Gray
        }
    }

    $processedUsers++
}

Write-Host ""
Write-Host "--- Отчет об очистке ---" -ForegroundColor Green
Write-Host "Обработано пользователей: $processedUsers" -ForegroundColor Green
Write-Host "Обработано профилей Chrome: $processedProfiles" -ForegroundColor Green
Write-Host "Не полностью очищено объектов: $failedObjects" -ForegroundColor Yellow
Write-Host "Всего освобождено: $([math]::Round($totalFreedBytes / 1GB, 2)) ГБ ($([math]::Round($totalFreedBytes / 1MB, 2)) МБ)" -ForegroundColor Green
Write-Host "Очистка кэша Google Chrome завершена." -ForegroundColor Green
