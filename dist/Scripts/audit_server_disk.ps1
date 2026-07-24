#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Аудит использования диска Windows Server без удаления данных.
#>

[CmdletBinding(SupportsShouldProcess = $false)]
param(
    [string[]]$Drive = @($env:SystemDrive),
    [int]$TopFiles = 30,
    [switch]$SkipLargestFiles,
    [switch]$SkipWinSxSAnalysis,
    [int]$MaxScanMinutes = 30,
    [string[]]$ExcludePath = @(
        'Program Files\Microsoft SQL Server',
        'Program Files\PostgreSQL',
        'ProgramData\1C',
        'ProgramData\Kaspersky Lab',
        'ProgramData\KasperskyLab',
        'ProgramData\Veeam'
    )
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path -Path $PSScriptRoot -ChildPath 'ServerCleanup.Common.psm1') -Force

$scriptName = 'audit_server_disk'
$exitCode = 0
$result = $null

function Add-ReportLine {
    param(
        [System.Collections.Generic.List[string]]$Buffer,
        [string]$Text = ''
    )
    $Buffer.Add($Text) | Out-Null
}

function Add-TopFile {
    param(
        [System.Collections.Generic.List[object]]$List,
        [System.IO.FileInfo]$File,
        [int]$Limit
    )

    if ($List.Count -lt $Limit) {
        $List.Add([PSCustomObject]@{
            FullName      = $File.FullName
            Length        = [int64]$File.Length
            LastWriteTime = $File.LastWriteTime
        }) | Out-Null
        if ($List.Count -eq $Limit) {
            [void]($List | Sort-Object Length)
        }
        return
    }

    if ($File.Length -le $List[0].Length) {
        return
    }

    $List[0] = [PSCustomObject]@{
        FullName      = $File.FullName
        Length        = [int64]$File.Length
        LastWriteTime = $File.LastWriteTime
    }

    for ($i = 0; $i -lt ($List.Count - 1); $i++) {
        if ($List[$i].Length -gt $List[$i + 1].Length) {
            $tmp = $List[$i]
            $List[$i] = $List[$i + 1]
            $List[$i + 1] = $tmp
        }
        else {
            break
        }
    }
}

function Get-FolderSizeSafe {
    param(
        [string]$Path,
        [System.Collections.Generic.HashSet[string]]$ExcludeSet,
        [datetime]$Deadline,
        [System.Collections.Generic.List[string]]$Unread
    )

    if (-not (Test-Path -LiteralPath $Path)) {
        return [int64]0
    }

    $total = [int64]0
    $stack = New-Object System.Collections.Generic.Stack[string]
    $stack.Push($Path)

    while ($stack.Count -gt 0) {
        if ((Get-Date) -gt $Deadline) {
            break
        }

        $current = $stack.Pop()
        $fullCurrent = [System.IO.Path]::GetFullPath($current)
        if ($ExcludeSet.Contains($fullCurrent)) {
            continue
        }

        try {
            $dirInfo = New-Object System.IO.DirectoryInfo($current)
            foreach ($file in $dirInfo.EnumerateFiles()) {
                try {
                    if (Test-IsReparsePoint -Item $file) { continue }
                    $total += [int64]$file.Length
                }
                catch {
                    $Unread.Add(("FILE {0} :: {1}" -f $file.FullName, $_.Exception.Message)) | Out-Null
                }
            }

            foreach ($dir in $dirInfo.EnumerateDirectories()) {
                try {
                    if (Test-IsReparsePoint -Item $dir) { continue }
                    $fullDir = [System.IO.Path]::GetFullPath($dir.FullName)
                    if ($ExcludeSet.Contains($fullDir)) { continue }
                    $stack.Push($dir.FullName)
                }
                catch {
                    $Unread.Add(("DIR {0} :: {1}" -f $dir.FullName, $_.Exception.Message)) | Out-Null
                }
            }
        }
        catch {
            $Unread.Add(("PATH {0} :: {1}" -f $current, $_.Exception.Message)) | Out-Null
        }
    }

    return $total
}

try {
    if (-not (Test-IsAdministrator)) {
        Write-Error 'Administrator rights required.'
        exit (Get-ServerCleanupExitCode -Name AccessDenied)
    }

    if (-not (Enter-ScriptMutex -Name $scriptName)) {
        Write-Warning 'Another instance is already running.'
        exit (Get-ServerCleanupExitCode -Name AlreadyRunning)
    }

    $paramMap = @{
        Drive              = ($Drive -join ', ')
        TopFiles           = $TopFiles
        SkipLargestFiles   = [bool]$SkipLargestFiles
        SkipWinSxSAnalysis = [bool]$SkipWinSxSAnalysis
        MaxScanMinutes     = $MaxScanMinutes
        ExcludePath        = ($ExcludePath -join ', ')
    }

    $logPath = Initialize-CleanupLogging -ScriptName $scriptName -Parameters $paramMap
    $result = New-CleanupResult -ScriptName $scriptName -LogPath $logPath

    Write-Log 'Disk audit starts. Large scans may load disk heavily.' -Level WARN
    Write-Warning 'Аудит может создать высокую нагрузку на диск. Используйте -SkipLargestFiles / -ExcludePath / -MaxScanMinutes.'

    $reportRoot = Join-Path -Path $env:ProgramData -ChildPath 'ServerCleanup\Reports'
    if (-not (Test-Path -LiteralPath $reportRoot)) {
        New-Item -Path $reportRoot -ItemType Directory -Force | Out-Null
    }

    $stamp = Get-Date -Format 'yyyy-MM-dd_HH-mm-ss'
    $txtPath = Join-Path -Path $reportRoot -ChildPath ("Server_Disk_Audit_{0}.txt" -f $stamp)
    $jsonPath = Join-Path -Path $reportRoot -ChildPath ("Server_Disk_Audit_{0}.json" -f $stamp)

    $buffer = New-Object System.Collections.Generic.List[string]
    $unread = New-Object System.Collections.Generic.List[string]
    $excludeSet = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $deadline = (Get-Date).AddMinutes($MaxScanMinutes)

    foreach ($driveRoot in $Drive) {
        $root = if ($driveRoot.EndsWith('\')) { $driveRoot.TrimEnd('\') } else { $driveRoot }
        foreach ($rel in $ExcludePath) {
            $candidate = if ([System.IO.Path]::IsPathRooted($rel)) { $rel } else { Join-Path -Path $root -ChildPath $rel }
            if (Test-Path -LiteralPath $candidate) {
                [void]$excludeSet.Add([System.IO.Path]::GetFullPath($candidate))
            }
            else {
                [void]$excludeSet.Add($candidate)
            }
        }
    }

    $os = Get-CimInstance -ClassName Win32_OperatingSystem
    Add-ReportLine $buffer 'ОТЧЕТ ПО ИСПОЛЬЗОВАНИЮ ДИСКА WINDOWS SERVER'
    Add-ReportLine $buffer ("Дата: {0}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
    Add-ReportLine $buffer ("Сервер: {0}" -f $env:COMPUTERNAME)
    Add-ReportLine $buffer ''
    Add-ReportLine $buffer ('=' * 70)
    Add-ReportLine $buffer '1. ОПЕРАЦИОННАЯ СИСТЕМА'
    Add-ReportLine $buffer ('=' * 70)
    Add-ReportLine $buffer ("Название: {0}" -f $os.Caption)
    Add-ReportLine $buffer ("Версия: {0}" -f $os.Version)
    Add-ReportLine $buffer ("Сборка: {0}" -f $os.BuildNumber)
    Add-ReportLine $buffer ("Последняя загрузка: {0}" -f $os.LastBootUpTime)
    Add-ReportLine $buffer ("Аптайм, дней: {0}" -f ([math]::Round(((Get-Date) - $os.LastBootUpTime).TotalDays, 1)))

    $diskInfo = @()
    Add-ReportLine $buffer ''
    Add-ReportLine $buffer ('=' * 70)
    Add-ReportLine $buffer '2. ЛОКАЛЬНЫЕ ДИСКИ'
    Add-ReportLine $buffer ('=' * 70)

    foreach ($disk in @(Get-CimInstance -ClassName Win32_LogicalDisk -Filter 'DriveType=3')) {
        $freePercent = if ($disk.Size) { [math]::Round(($disk.FreeSpace / $disk.Size) * 100, 1) } else { 0 }
        Add-ReportLine $buffer ''
        Add-ReportLine $buffer ("Диск: {0}" -f $disk.DeviceID)
        Add-ReportLine $buffer ("Метка: {0}" -f $disk.VolumeName)
        Add-ReportLine $buffer ("Размер: {0}" -f (Format-ByteSize -Bytes $disk.Size))
        Add-ReportLine $buffer ("Свободно: {0} ({1}%)" -f (Format-ByteSize -Bytes $disk.FreeSpace), $freePercent)
        $diskInfo += [PSCustomObject]@{
            DeviceId    = $disk.DeviceID
            VolumeName  = $disk.VolumeName
            SizeBytes   = [int64]$disk.Size
            FreeBytes   = [int64]$disk.FreeSpace
            FreePercent = $freePercent
        }
    }

    $folderResults = @()
    Add-ReportLine $buffer ''
    Add-ReportLine $buffer ('=' * 70)
    Add-ReportLine $buffer '3. РАЗМЕРЫ ТИПОВЫХ КАТАЛОГОВ'
    Add-ReportLine $buffer ('=' * 70)

    foreach ($driveRoot in $Drive) {
        $root = $driveRoot.TrimEnd('\')
        $paths = @(
            (Join-Path $root 'Windows\Installer'),
            (Join-Path $root 'Windows\WinSxS'),
            (Join-Path $root 'Windows\Temp'),
            (Join-Path $root 'Windows\SoftwareDistribution\Download'),
            (Join-Path $root 'Windows\Logs'),
            (Join-Path $root 'Windows\System32\winevt\Logs'),
            (Join-Path $root 'Windows\System32\spool\PRINTERS'),
            (Join-Path $root 'ProgramData\Microsoft\Windows\WER'),
            (Join-Path $root 'inetpub\logs\LogFiles')
        )

        foreach ($path in ($paths | Select-Object -Unique)) {
            if (-not (Test-Path -LiteralPath $path)) { continue }
            $size = Get-FolderSizeSafe -Path $path -ExcludeSet $excludeSet -Deadline $deadline -Unread $unread
            $folderResults += [PSCustomObject]@{ Path = $path; SizeBytes = $size }
            Add-ReportLine $buffer ("{0,-70} {1,12}" -f $path, (Format-ByteSize -Bytes $size))
        }
    }

    $userResults = @()
    Add-ReportLine $buffer ''
    Add-ReportLine $buffer ('=' * 70)
    Add-ReportLine $buffer '4. ПРОФИЛИ ПОЛЬЗОВАТЕЛЕЙ'
    Add-ReportLine $buffer ('=' * 70)

    foreach ($driveRoot in $Drive) {
        $usersRoot = Join-Path -Path $driveRoot.TrimEnd('\') -ChildPath 'Users'
        if (-not (Test-Path -LiteralPath $usersRoot)) { continue }

        foreach ($userDir in (Get-UserProfileDirectories -UsersRoot $usersRoot)) {
            $size = Get-FolderSizeSafe -Path $userDir.FullName -ExcludeSet $excludeSet -Deadline $deadline -Unread $unread
            $userResults += [PSCustomObject]@{
                Name          = $userDir.Name
                Path          = $userDir.FullName
                SizeBytes     = $size
                LastWriteTime = $userDir.LastWriteTime
            }
            Add-ReportLine $buffer ("{0,-30} {1,12}   Изменен: {2}" -f $userDir.Name, (Format-ByteSize -Bytes $size), $userDir.LastWriteTime)
        }
    }

    $largest = New-Object System.Collections.Generic.List[object]
    Add-ReportLine $buffer ''
    Add-ReportLine $buffer ('=' * 70)
    Add-ReportLine $buffer ("5. {0} КРУПНЕЙШИХ ФАЙЛОВ" -f $TopFiles)
    Add-ReportLine $buffer ('=' * 70)

    if ($SkipLargestFiles) {
        Add-ReportLine $buffer 'Пропущено по параметру -SkipLargestFiles.'
    }
    else {
        Write-Log ("Largest files scan started. Limit={0}, MaxScanMinutes={1}" -f $TopFiles, $MaxScanMinutes) -Level INFO
        foreach ($driveRoot in $Drive) {
            $root = $driveRoot.TrimEnd('\') + '\'
            $stack = New-Object System.Collections.Generic.Stack[string]
            $stack.Push($root)

            while ($stack.Count -gt 0) {
                if ((Get-Date) -gt $deadline) {
                    Write-Log 'Largest files scan stopped by MaxScanMinutes.' -Level WARN
                    Add-ReportLine $buffer 'Сканирование прервано по MaxScanMinutes.'
                    break
                }

                $current = $stack.Pop()
                $fullCurrent = [System.IO.Path]::GetFullPath($current)
                if ($excludeSet.Contains($fullCurrent.TrimEnd('\'))) { continue }

                try {
                    $dirInfo = New-Object System.IO.DirectoryInfo($current)
                    foreach ($file in $dirInfo.EnumerateFiles()) {
                        try {
                            if (Test-IsReparsePoint -Item $file) { continue }
                            Add-TopFile -List $largest -File $file -Limit $TopFiles
                        }
                        catch {
                            $unread.Add(("FILE {0} :: {1}" -f $file.FullName, $_.Exception.Message)) | Out-Null
                        }
                    }

                    foreach ($dir in $dirInfo.EnumerateDirectories()) {
                        try {
                            if (Test-IsReparsePoint -Item $dir) { continue }
                            $fullDir = [System.IO.Path]::GetFullPath($dir.FullName)
                            if ($excludeSet.Contains($fullDir)) { continue }
                            $stack.Push($dir.FullName)
                        }
                        catch {
                            $unread.Add(("DIR {0} :: {1}" -f $dir.FullName, $_.Exception.Message)) | Out-Null
                        }
                    }
                }
                catch {
                    $unread.Add(("PATH {0} :: {1}" -f $current, $_.Exception.Message)) | Out-Null
                }
            }
        }

        $index = 1
        foreach ($file in @($largest | Sort-Object Length -Descending)) {
            Add-ReportLine $buffer ''
            Add-ReportLine $buffer ("{0}. Размер: {1}" -f $index, (Format-ByteSize -Bytes $file.Length))
            Add-ReportLine $buffer ("   Путь: {0}" -f $file.FullName)
            Add-ReportLine $buffer ("   Изменен: {0}" -f $file.LastWriteTime)
            $index++
        }
    }

    $pending = Get-PendingRebootStatus
    Add-ReportLine $buffer ''
    Add-ReportLine $buffer ('=' * 70)
    Add-ReportLine $buffer '6. ОЖИДАЮЩАЯ ПЕРЕЗАГРУЗКА'
    Add-ReportLine $buffer ('=' * 70)
    Add-ReportLine $buffer ("Component Based Servicing: {0}" -f $pending.ComponentBasedServicing)
    Add-ReportLine $buffer ("Windows Update: {0}" -f $pending.WindowsUpdate)
    Add-ReportLine $buffer ("PendingFileRenameOperations: {0}" -f $pending.PendingFileRenameOperations)
    Add-ReportLine $buffer ("ComputerRename: {0}" -f $pending.ComputerRename)
    Add-ReportLine $buffer ("SCCM Client: {0}" -f $pending.SccmClient)
    Add-ReportLine $buffer ("ИТОГ: {0}" -f $(if ($pending.IsPending) { 'сервер ожидает перезагрузку.' } else { 'признаков ожидающей перезагрузки не обнаружено.' }))

    Add-ReportLine $buffer ''
    Add-ReportLine $buffer ('=' * 70)
    Add-ReportLine $buffer '7. ТЕНЕВЫЕ КОПИИ'
    Add-ReportLine $buffer ('=' * 70)
    $vssOutput = & vssadmin.exe list shadowstorage 2>&1
    $vssExit = $LASTEXITCODE
    Add-ReportLine $buffer ("vssadmin exit code: {0}" -f $vssExit)
    foreach ($line in @($vssOutput)) {
        Add-ReportLine $buffer ([string]$line)
    }

    $dismOutput = @()
    $dismExit = $null
    Add-ReportLine $buffer ''
    Add-ReportLine $buffer ('=' * 70)
    Add-ReportLine $buffer '8. АНАЛИЗ ХРАНИЛИЩА КОМПОНЕНТОВ WINSXS'
    Add-ReportLine $buffer ('=' * 70)
    if ($SkipWinSxSAnalysis) {
        Add-ReportLine $buffer 'Пропущено по параметру -SkipWinSxSAnalysis.'
    }
    else {
        $dismOutput = & dism.exe /English /Online /Cleanup-Image /AnalyzeComponentStore 2>&1
        $dismExit = $LASTEXITCODE
        Add-ReportLine $buffer ("DISM exit code: {0}" -f $dismExit)
        foreach ($line in @($dismOutput)) {
            Add-ReportLine $buffer ([string]$line)
        }
    }

    Add-ReportLine $buffer ''
    Add-ReportLine $buffer ('=' * 70)
    Add-ReportLine $buffer '9. НЕПРОЧИТАННЫЕ КАТАЛОГИ/ФАЙЛЫ'
    Add-ReportLine $buffer ('=' * 70)
    if ($unread.Count -eq 0) {
        Add-ReportLine $buffer 'Нет.'
    }
    else {
        foreach ($item in ($unread | Select-Object -First 500)) {
            Add-ReportLine $buffer $item
        }
        if ($unread.Count -gt 500) {
            Add-ReportLine $buffer ("... и ещё {0}" -f ($unread.Count - 500))
        }
    }

    Add-ReportLine $buffer ''
    Add-ReportLine $buffer ('=' * 70)
    Add-ReportLine $buffer '10. ЗАВЕРШЕНИЕ'
    Add-ReportLine $buffer ('=' * 70)
    Add-ReportLine $buffer ("TXT: {0}" -f $txtPath)
    Add-ReportLine $buffer ("JSON: {0}" -f $jsonPath)

    $text = ($buffer -join [Environment]::NewLine)
    [System.IO.File]::WriteAllText($txtPath, $text, (New-Object System.Text.UTF8Encoding($true)))

    $jsonObject = [PSCustomObject]@{
        ComputerName     = $env:COMPUTERNAME
        GeneratedAt      = Get-Date
        OperatingSystem  = [PSCustomObject]@{ Caption = $os.Caption; Version = $os.Version; Build = $os.BuildNumber }
        Disks            = $diskInfo
        Folders          = $folderResults
        UserProfiles     = $userResults
        LargestFiles     = @($largest | Sort-Object Length -Descending)
        PendingReboot    = $pending
        VssExitCode      = $vssExit
        VssOutput        = @($vssOutput | ForEach-Object { [string]$_ })
        DismExitCode     = $dismExit
        DismOutput       = @($dismOutput | ForEach-Object { [string]$_ })
        UnreadableCount  = $unread.Count
        ReportTxtPath    = $txtPath
        ReportJsonPath   = $jsonPath
        LogPath          = $logPath
    }

    [System.IO.File]::WriteAllText($jsonPath, (ConvertTo-JsonCompat -InputObject $jsonObject -Depth 8), (New-Object System.Text.UTF8Encoding($true)))

    $result.Details['ReportTxtPath'] = $txtPath
    $result.Details['ReportJsonPath'] = $jsonPath
    $result.SkippedItems = $unread.Count

    if ($unread.Count -gt 0) {
        $result = Complete-CleanupResult -Result $result -Status Partial
        $exitCode = $result.ExitCode
    }
    else {
        $result = Complete-CleanupResult -Result $result -Status Success
        $exitCode = $result.ExitCode
    }

    Write-Output $result
    Write-Output ("Report TXT: {0}" -f $txtPath)
    Write-Output ("Report JSON: {0}" -f $jsonPath)
}
catch {
    $exitCode = Get-ServerCleanupExitCode -Name Critical
    if ($result) {
        $result.FailedItems++
        $result = Complete-CleanupResult -Result $result -Status Critical -ExitCode $exitCode
        Write-Output $result
    }
    Write-Log ("Critical error: {0}" -f $_.Exception.Message) -Level ERROR
    Write-Error $_
}
finally {
    Exit-ScriptMutex
}

exit $exitCode
