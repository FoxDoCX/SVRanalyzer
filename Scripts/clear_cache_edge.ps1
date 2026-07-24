<#
.SYNOPSIS
    Очистка кэша Microsoft Edge для всех пользователей сервера.
.DESCRIPTION
    Закрывает Edge и очищает только кэшированные данные в профилях:
      Default, Profile 1, Profile 2 и т. д.
    Закладки, пароли, история и настройки не удаляются.
#>

#Requires -RunAsAdministrator

try {
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $OutputEncoding = [Console]::OutputEncoding
} catch {}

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

function Get-FolderSizeBytes {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) { return [int64]0 }
    $sum = (Get-ChildItem -LiteralPath $Path -Recurse -Force -File -ErrorAction SilentlyContinue |
        Measure-Object Length -Sum).Sum
    if ($null -eq $sum) { return [int64]0 }
    return [int64]$sum
}

Write-Host "Остановка процессов Microsoft Edge..." -ForegroundColor Cyan
Get-Process -Name "msedge" -ErrorAction SilentlyContinue |
    Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 2

$totalFreed = [int64]0
$processedUsers = 0
$processedProfiles = 0
$failed = 0

$userDirs = Get-ChildItem "$env:SystemDrive\Users" -Directory -Force -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -notin @("Default","Default User","All Users","Public") }

foreach ($userDir in $userDirs) {
    $userData = Join-Path $userDir.FullName "AppData\Local\Microsoft\Edge\User Data"
    if (-not (Test-Path -LiteralPath $userData)) { continue }

    Write-Host "Обработка пользователя: $($userDir.Name)" -ForegroundColor Yellow
    $processedUsers++

    $profiles = Get-ChildItem -LiteralPath $userData -Directory -Force -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -eq "Default" -or $_.Name -match "^Profile \d+$" }

    foreach ($profile in $profiles) {
        $processedProfiles++

        foreach ($relativePath in $directoriesToClean) {
            $targetPath = Join-Path $profile.FullName $relativePath
            if (-not (Test-Path -LiteralPath $targetPath)) { continue }

            $before = Get-FolderSizeBytes -Path $targetPath

            try {
                Get-ChildItem -LiteralPath $targetPath -Force -ErrorAction SilentlyContinue |
                    Remove-Item -Recurse -Force -ErrorAction Stop
            }
            catch {
                $failed++
            }

            $after = Get-FolderSizeBytes -Path $targetPath
            $totalFreed += [math]::Max([int64]0, [int64]($before-$after))
        }
    }
}

Write-Host ""
Write-Host "Обработано пользователей: $processedUsers" -ForegroundColor Green
Write-Host "Обработано профилей Edge: $processedProfiles" -ForegroundColor Green
Write-Host "Не полностью очищено объектов: $failed" -ForegroundColor Yellow
Write-Host "Освобождено: $([math]::Round($totalFreed/1GB,2)) ГБ ($([math]::Round($totalFreed/1MB,2)) МБ)" -ForegroundColor Green
