ServerCleanup — набор безопасных скриптов очистки для Windows Server

НАЗНАЧЕНИЕ
  Аудит диска и точечная очистка временных файлов, кэшей обновлений, журналов,
  IIS-логов, кэшей браузеров и очереди печати на Windows Server 2016/2019/2022.
  Скрипты рассчитаны на терминальные серверы с несколькими пользователями,
  IIS, SQL, 1С и службой печати.

ТРЕБОВАНИЯ
  - Windows Server 2016/2019/2022 (клиентская Windows 10/11 — только для AppX-скрипта)
  - Windows PowerShell 5.1
  - Запуск от имени администратора
  - Рекомендуется предварительный запуск с -WhatIf

СТРУКТУРА
  ServerCleanup\
    ServerCleanup.Common.psm1
    audit_server_disk.ps1
    clear_windows_update_cache.ps1
    clear_windows_logs.ps1
    clear_iis_logs.ps1
    clear_print_spooler.ps1
    clear_windows_temp_all_user_os.ps1
    clear_cache_chrome.ps1
    clear_cache_edge.ps1
    clear_cache_firefox.ps1
    clear_cache_yandex.ps1
    remove_optional_windows_apps.ps1
    Invoke-ServerCleanup.ps1
    README.txt
    Tests\

ЛОГИ И ОТЧЁТЫ
  Логи:   C:\ProgramData\ServerCleanup\Logs\<ScriptName>_yyyy-MM-dd_HH-mm-ss.log
  Отчёты: C:\ProgramData\ServerCleanup\Reports\

КОДЫ ЗАВЕРШЕНИЯ
  0 — успех
  1 — завершено с частичными ошибками
  2 — критическая ошибка
  3 — недостаточно прав
  4 — неподдерживаемая ОС
  5 — операция отменена из-за активных процессов/пользователей или отсутствия подтверждения
  6 — ожидается перезагрузка
  7 — уже запущен другой экземпляр того же скрипта

ОБЩИЕ ПРАВИЛА БЕЗОПАСНОСТИ
  - По умолчанию браузеры НЕ закрываются принудительно.
  - Профили активных пользователей с запущенным браузером пропускаются.
  - Очередь печати очищается только с -Force или интерактивным YES.
  - Crash dumps и WER не удаляются без явных ключей.
  - remove_optional_windows_apps.ps1 предназначен ТОЛЬКО для клиентской Windows.
  - Аудит диска может создать высокую нагрузку; используйте -SkipLargestFiles.

================================================================================
СКРИПТЫ И ПАРАМЕТРЫ
================================================================================

1) audit_server_disk.ps1
   Только аудит, ничего не удаляет.
   Параметры:
     -Drive <string[]>              (по умолчанию системный диск)
     -TopFiles <int>                (по умолчанию 30)
     -SkipLargestFiles
     -SkipWinSxSAnalysis
     -MaxScanMinutes <int>          (по умолчанию 30)
     -ExcludePath <string[]>
   Отчёты:
     C:\ProgramData\ServerCleanup\Reports\Server_Disk_Audit_*.txt
     C:\ProgramData\ServerCleanup\Reports\Server_Disk_Audit_*.json

2) clear_windows_update_cache.ps1
   Очищает только содержимое:
     C:\Windows\SoftwareDistribution\Download
   Не трогает DataStore.
   Параметры:
     -ServiceTimeoutSeconds <int>
     -WhatIf
   При ожидающей перезагрузке — exit 6, без удаления.

3) clear_windows_logs.ps1
   Параметры:
     -Days <int>                    (по умолчанию 30)
     -IncludeCrashDumps             (иначе Minidump не трогается)
     -IncludeWerReports             (иначе WER не трогается)
     -Extensions <string[]>         (по умолчанию .log .cab .etl .tmp .old)
     -WhatIf
   Активные CBS.log / DISM.log / setupact.log / setuperr.log сохраняются.
   Event Log через wevtutil НЕ очищается.

4) clear_iis_logs.ps1
   Каталоги:
     C:\inetpub\logs\LogFiles
     C:\Windows\System32\LogFiles\HTTPERR
   Параметры:
     -Days <int>
     -AdditionalLogPath <string[]>
     -Extensions <string[]>         (.log .old .zip .gz)
     -WhatIf
   IIS не останавливается. Если IIS не установлен — корректный пропуск.

5) clear_print_spooler.ps1
   ВНИМАНИЕ: удаляет ВСЕ текущие задания печати.
   Параметры:
     -Force                         (обязателен в неинтерактивном режиме)
     -ServiceTimeoutSeconds <int>
     -WhatIf
   Восстанавливает исходное состояние службы Spooler.

6) clear_windows_temp_all_user_os.ps1
   Параметры:
     -OlderThanDays <int>           (по умолчанию 7)
     -IncludeActiveUsers
     -IncludeWindowsTemp <bool>     (по умолчанию $true)
     -IncludeUserTemp <bool>        (по умолчанию $true)
     -ExcludePath <string[]>
     -ExcludeName <string[]>
     -WhatIf
   По умолчанию пропускает профили активных пользователей.

7-10) Браузерные скрипты
   clear_cache_chrome.ps1
   clear_cache_edge.ps1
   clear_cache_firefox.ps1
   clear_cache_yandex.ps1

   Общие параметры:
     -ForceCloseBrowsers            (по умолчанию ВЫКЛ)
     -SkipActiveSessions
     -UserName <string[]>
     -OlderThanDays <int>
     -IncludeSystemProfile          (Chrome/Edge/Yandex)

   ВНИМАНИЕ: на терминальном сервере НЕ используйте -ForceCloseBrowsers
   без явной необходимости — это закроет браузеры всех пользователей.

   Удаляется только кэш. Не удаляются cookies, пароли, закладки, история,
   расширения, настройки и файлы авторизации.

   Yandex: очищается только "Service Worker\CacheStorage", НЕ весь Service Worker.

11) remove_optional_windows_apps.ps1
   ТОЛЬКО клиентская Windows 10/11. На Server — exit 4.
   Без -Apply ничего не удаляет (preview).
   Параметры:
     -Apply
     -KeepPackage <string[]>
     -RemovePackage <string[]>
     -WhatIf
   Camera / Calculator / Photos / Terminal / Store / Security сохраняются.

12) Invoke-ServerCleanup.ps1
   Оркестратор.
   Параметры:
     -RunAudit
     -ClearWindowsUpdate
     -ClearWindowsLogs
     -ClearIisLogs
     -ClearPrintQueue
     -ClearWindowsTemp
     -ClearChrome
     -ClearEdge
     -ClearFirefox
     -ClearYandex
     -AllSafe
     -WhatIf

   -AllSafe НЕ делает:
     - закрытие браузеров
     - очистку профилей активных пользователей
     - удаление очереди печати
     - удаление crash dumps
     - удаление AppX
     - тяжёлый поиск крупнейших файлов
     - операции, требующие принудительного подтверждения

================================================================================
ПРИМЕРЫ БЕЗОПАСНОГО ЗАПУСКА
================================================================================

Предпросмотр безопасного набора:
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Invoke-ServerCleanup.ps1 -AllSafe -WhatIf

Безопасный набор:
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Invoke-ServerCleanup.ps1 -AllSafe

Аудит без тяжёлого сканирования:
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\audit_server_disk.ps1 -SkipLargestFiles -SkipWinSxSAnalysis

Temp старше 7 дней:
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\clear_windows_temp_all_user_os.ps1 -WhatIf
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\clear_windows_temp_all_user_os.ps1 -OlderThanDays 7

Кэш Chrome без закрытия браузеров:
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\clear_cache_chrome.ps1 -SkipActiveSessions -WhatIf

Очередь печати (опасно):
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\clear_print_spooler.ps1 -WhatIf
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\clear_print_spooler.ps1 -Force

Логи Windows + dumps (опасно):
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\clear_windows_logs.ps1 -IncludeCrashDumps -IncludeWerReports -WhatIf

AppX preview (только Win10/11):
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\remove_optional_windows_apps.ps1
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\remove_optional_windows_apps.ps1 -Apply

================================================================================
ПЛАНИРОВЩИК ЗАДАНИЙ
================================================================================

Пример (ежедневно 03:00, безопасный набор):
  Program/script:
    powershell.exe
  Arguments:
    -NoProfile -ExecutionPolicy Bypass -File "C:\Tools\ServerCleanup\Invoke-ServerCleanup.ps1" -AllSafe
  Run whether user is logged on or not
  Run with highest privileges

Рекомендуется сначала несколько ночей гонять с -WhatIf и проверять логи.

================================================================================
ТЕСТЫ И АНАЛИЗ
================================================================================

Pester:
  Import-Module Pester -MinimumVersion 5.0
  Invoke-Pester -Path .\Tests

PSScriptAnalyzer:
  Invoke-ScriptAnalyzer -Path .\ -Recurse -ExcludeRule PSAvoidUsingWriteHost

================================================================================
ПОДХОДИТ ДЛЯ WINDOWS SERVER
================================================================================
  Да: audit, WU cache, windows logs, IIS logs, print spooler, temp, browser caches, Invoke-ServerCleanup
  Нет (только клиентская Windows): remove_optional_windows_apps.ps1
