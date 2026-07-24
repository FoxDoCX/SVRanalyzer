<#
.SYNOPSIS
    Очистка кэша Яндекс Браузера для всех пользователей на терминальном сервере
.DESCRIPTION
    Скрипт находит профили Яндекс Браузера в папках пользователей и очищает кэш.
    Требует запуска от имени администратора.
.NOTES
    Date: July 2026
#>

#Requires -RunAsAdministrator

# 1. Останавливаем процессы Яндекс Браузера, чтобы разблокировать файлы кэша
Write-Host "Остановка процессов Яндекс Браузера..." -ForegroundColor Cyan
Get-Process -Name "browser" -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 2

# 2. Папки кэша, которые можно очищать
$directoriesToClean = @(
    "Cache",
    "Cache_Data",
    "Code Cache",
    "GPUCache",
    "DawnCache",
    "Service Worker",
    "ShaderCache",
    "GrShaderCache",
    "Media Cache"
)

$totalFreedSize = 0
$processedUsers = 0
$processedProfiles = 0

# 3. Перебираем профили пользователей в C:\Users
$userDirs = Get-ChildItem -Path "C:\Users" -Directory -ErrorAction SilentlyContinue

foreach ($userDir in $userDirs) {
    $yandexUserData = Join-Path -Path $userDir.FullName -ChildPath "AppData\Local\Yandex\YandexBrowser\User Data"

    if (-not (Test-Path -LiteralPath $yandexUserData)) {
        continue
    }

    Write-Host "Обработка пользователя: $($userDir.Name)" -ForegroundColor Yellow

    # Профили Яндекс Браузера: Default, Profile 1, Profile 2 и т. д.
    $profiles = Get-ChildItem -LiteralPath $yandexUserData -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -eq "Default" -or $_.Name -match "^Profile \d+$" }

    foreach ($profile in $profiles) {
        $processedProfiles++

        foreach ($dir in $directoriesToClean) {
            $targetPath = Join-Path -Path $profile.FullName -ChildPath $dir

            if (-not (Test-Path -LiteralPath $targetPath)) {
                continue
            }

            try {
                $folderSize = (
                    Get-ChildItem -LiteralPath $targetPath -Recurse -Force -File -ErrorAction SilentlyContinue |
                    Measure-Object -Property Length -Sum
                ).Sum

                if ($null -eq $folderSize) {
                    $folderSize = 0
                }

                Remove-Item -LiteralPath $targetPath -Recurse -Force -ErrorAction Stop
                New-Item -Path $targetPath -ItemType Directory -Force | Out-Null

                $totalFreedSize += $folderSize

                Write-Host "  Очищено: $targetPath; освобождено $([math]::Round($folderSize / 1MB, 2)) МБ" -ForegroundColor Gray
            }
            catch {
                Write-Warning "Не удалось очистить: $targetPath. $($_.Exception.Message)"
            }
        }
    }

    $processedUsers++
}

# 4. Итоговый отчет
Write-Host "`n--- Отчет об очистке ---" -ForegroundColor Green
Write-Host "Обработано пользователей: $processedUsers" -ForegroundColor Green
Write-Host "Обработано профилей браузера: $processedProfiles" -ForegroundColor Green
Write-Host "Освобождено места: $([math]::Round($totalFreedSize / 1MB, 2)) МБ" -ForegroundColor Green
Write-Host "Очистка кэша Яндекс Браузера завершена." -ForegroundColor Green
