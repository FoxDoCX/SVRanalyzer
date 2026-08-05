# SVRanalyzer

Портативная утилита для **аудита и очистки Windows Server** (и клиентских Windows) с русской GUI.  
Создатель: **FoxDoC** · аккаунт GitHub: [FoxDoCX](https://github.com/FoxDoCX)

Один файл `SVRanalyzer.exe` (self-contained, win-x64) — без установки .NET на целевой машине. Запуск **от администратора** (UAC).

## Возможности

- Аудит диска (диски, типовые каталоги, профили, reboot pending, сессии)
- Очистка: Temp, Windows Update cache, журналы Windows/IIS, кэши браузеров (Chrome/Edge/Firefox/Yandex)
- Delivery Optimization, thumbcache, очередь печати, WinSxS через DISM (осторожно)
- Оценка места до очистки, пресеты, фильтры пользователей и whitelist путей (1С/SQL/Veeam)
- После аудита — меню **«Папки»**: выборочная очистка найденных каталогов («Очистить» / «Очистить все»)
- Планировщик задач Windows из GUI
- Тихий CLI (`--quiet`) для скриптов и ночных заданий
- HTML-отчёт после прогона, светлая/тёмная тема

**Безопасность по умолчанию:** режим WhatIf (только проверка). WinSxS / Installer в меню папок **без галочки** — прямая очистка отключена.

## Скачать

Свежий билд: вкладка [**Releases**](https://github.com/FoxDoCX/SVRanalyzer/releases) → `SVRanalyzer.exe`.

## Быстрый старт (GUI)

1. Скачайте `SVRanalyzer.exe` из Releases.
2. Запустите от администратора.
3. Оставьте включённым **«Только проверка»**.
4. Выберите пресет **«Безопасный набор»** или отметьте операции.
5. **«Оценить место»** → **«Запустить»**.
6. После аудита откроется **«Папки»** (или кнопка в шапке) для точечной очистки.
7. Логи и отчёты: `C:\ProgramData\ServerCleanup\`

## CLI (тихий режим)

```bat
SVRanalyzer.exe --quiet --preset safe --whatif
SVRanalyzer.exe --quiet --preset weekly --apply
SVRanalyzer.exe --quiet --tasks wu,temp,chrome --whatif
SVRanalyzer.exe --quiet --tasks temp --users User1,User2 --whatif
SVRanalyzer.exe --quiet --tasks temp --exclude-path "C:\ProgramData\1C" --whatif
SVRanalyzer.exe --help
```

| Параметр | Описание |
|----------|----------|
| `--quiet` / `-q` | без GUI |
| `--preset` / `-p` | `safe` \| `system` \| `browsers` \| `weekly` \| свой |
| `--tasks` / `-t` | id через запятую |
| `--users` | только эти профили |
| `--exclude-users` | пропустить профили |
| `--exclude-path` | whitelist пути (можно несколько раз) |
| `--whatif` | только проверка (по умолчанию в quiet) |
| `--apply` | реальное удаление |

Коды выхода: `0` успех · `1` частичные ошибки · `2` критическая · `5` отмена · `6` reboot pending · `7` занято

## Сборка из исходников

Требования: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), Windows x64.

```bat
dotnet publish src\SVRanalyzer\SVRanalyzer.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
```

Результат: `dist\SVRanalyzer.exe`.

## Структура репозитория

```
ServerCleanup/          PowerShell-модуль и скрипты (встраиваются в EXE)
src/SVRanalyzer/        WPF (.NET 8) GUI + C#-движок очистки
Scripts/                архив старых скриптов (см. README внутри)
```

## Важно

- Предназначено для админов Windows Server / RDS.
- На терминальном сервере активные профили и браузеры по умолчанию **не форсятся**.
- Опасные операции (печать, AppX, WinSxS/DISM) требуют явного подтверждения / снятия WhatIf.
- Автор не несёт ответственности за потерю данных при реальной очистке — сначала WhatIf.

## Лицензия

MIT — см. [LICENSE](LICENSE).

---

© FoxDoC
