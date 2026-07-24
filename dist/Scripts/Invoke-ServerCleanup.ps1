#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Оркестратор безопасных операций ServerCleanup.
#>

[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'Medium')]
param(
    [switch]$RunAudit,
    [switch]$ClearWindowsUpdate,
    [switch]$ClearWindowsLogs,
    [switch]$ClearIisLogs,
    [switch]$ClearPrintQueue,
    [switch]$ClearWindowsTemp,
    [switch]$ClearChrome,
    [switch]$ClearEdge,
    [switch]$ClearFirefox,
    [switch]$ClearYandex,
    [switch]$AllSafe
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path -Path $PSScriptRoot -ChildPath 'ServerCleanup.Common.psm1') -Force

$scriptName = 'Invoke-ServerCleanup'
$exitCode = 0
$result = $null

function Invoke-ChildScript {
    param(
        [Parameter(Mandatory = $true)][string]$FileName,
        [string[]]$Arguments = @()
    )

    $path = Join-Path -Path $PSScriptRoot -ChildPath $FileName
    if (-not (Test-Path -LiteralPath $path)) {
        throw ("Child script not found: {0}" -f $path)
    }

    Write-Log ("Starting: {0} {1}" -f $FileName, ($Arguments -join ' ')) -Level INFO

    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $path) + $Arguments
    if ($WhatIfPreference) {
        $argList += '-WhatIf'
    }

    $output = & powershell.exe @argList 2>&1
    $childExit = $LASTEXITCODE
    if ($null -eq $childExit) { $childExit = 0 }

    foreach ($line in @($output)) {
        Write-Log ("[{0}] {1}" -f $FileName, ([string]$line)) -Level INFO
    }

    return [PSCustomObject]@{
        ScriptName = $FileName
        ExitCode   = [int]$childExit
        Output     = @($output | ForEach-Object { [string]$_ })
    }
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

    if ($AllSafe) {
        $RunAudit = $true
        $ClearWindowsUpdate = $true
        $ClearWindowsLogs = $true
        $ClearIisLogs = $true
        $ClearWindowsTemp = $true
        $ClearChrome = $true
        $ClearEdge = $true
        $ClearFirefox = $true
        $ClearYandex = $true
        # Explicitly NOT: ClearPrintQueue, ForceCloseBrowsers, crash dumps, AppX, heavy largest-files.
    }

    $selected = @(
        $RunAudit, $ClearWindowsUpdate, $ClearWindowsLogs, $ClearIisLogs,
        $ClearPrintQueue, $ClearWindowsTemp, $ClearChrome, $ClearEdge, $ClearFirefox, $ClearYandex
    ) | Where-Object { $_ }

    if ($selected.Count -eq 0) {
        Write-Warning 'Не выбрано ни одной операции. Используйте -AllSafe или отдельные ключи.'
        exit 0
    }

    $logPath = Initialize-CleanupLogging -ScriptName $scriptName -Parameters @{
        RunAudit           = [bool]$RunAudit
        ClearWindowsUpdate = [bool]$ClearWindowsUpdate
        ClearWindowsLogs   = [bool]$ClearWindowsLogs
        ClearIisLogs       = [bool]$ClearIisLogs
        ClearPrintQueue    = [bool]$ClearPrintQueue
        ClearWindowsTemp   = [bool]$ClearWindowsTemp
        ClearChrome        = [bool]$ClearChrome
        ClearEdge          = [bool]$ClearEdge
        ClearFirefox       = [bool]$ClearFirefox
        ClearYandex        = [bool]$ClearYandex
        AllSafe            = [bool]$AllSafe
        WhatIf             = [bool]$WhatIfPreference
    }
    $result = New-CleanupResult -ScriptName $scriptName -LogPath $logPath

    $children = New-Object System.Collections.Generic.List[object]

    if ($RunAudit) {
        $children.Add((Invoke-ChildScript -FileName 'audit_server_disk.ps1' -Arguments @(
            '-SkipLargestFiles', '-SkipWinSxSAnalysis', '-MaxScanMinutes', '10'
        ))) | Out-Null
    }
    if ($ClearWindowsUpdate) {
        $children.Add((Invoke-ChildScript -FileName 'clear_windows_update_cache.ps1')) | Out-Null
    }
    if ($ClearWindowsLogs) {
        $children.Add((Invoke-ChildScript -FileName 'clear_windows_logs.ps1' -Arguments @('-Days', '30'))) | Out-Null
    }
    if ($ClearIisLogs) {
        $children.Add((Invoke-ChildScript -FileName 'clear_iis_logs.ps1' -Arguments @('-Days', '30'))) | Out-Null
    }
    if ($ClearPrintQueue) {
        Write-Warning 'ClearPrintQueue требует -Force у дочернего скрипта в неинтерактивном режиме.'
        $children.Add((Invoke-ChildScript -FileName 'clear_print_spooler.ps1' -Arguments @('-Force'))) | Out-Null
    }
    if ($ClearWindowsTemp) {
        $children.Add((Invoke-ChildScript -FileName 'clear_windows_temp_all_user_os.ps1' -Arguments @('-OlderThanDays', '7'))) | Out-Null
    }
    if ($ClearChrome) {
        $children.Add((Invoke-ChildScript -FileName 'clear_cache_chrome.ps1' -Arguments @('-SkipActiveSessions'))) | Out-Null
    }
    if ($ClearEdge) {
        $children.Add((Invoke-ChildScript -FileName 'clear_cache_edge.ps1' -Arguments @('-SkipActiveSessions'))) | Out-Null
    }
    if ($ClearFirefox) {
        $children.Add((Invoke-ChildScript -FileName 'clear_cache_firefox.ps1' -Arguments @('-SkipActiveSessions'))) | Out-Null
    }
    if ($ClearYandex) {
        $children.Add((Invoke-ChildScript -FileName 'clear_cache_yandex.ps1' -Arguments @('-SkipActiveSessions'))) | Out-Null
    }

    $hasPartial = $false
    $hasCritical = $false
    foreach ($child in $children) {
        Write-Log ("Child finished: {0} exit={1}" -f $child.ScriptName, $child.ExitCode) -Level INFO
        if ($child.ExitCode -eq 1) { $hasPartial = $true }
        if ($child.ExitCode -in @(2, 3, 4)) { $hasCritical = $true }
        if ($child.ExitCode -notin @(0, 1, 5, 6, 7)) {
            # treat unknown non-zero as partial unless critical family
            if ($child.ExitCode -ne 0) { $hasPartial = $true }
        }
        if ($child.ExitCode -eq 2) { $hasCritical = $true }
    }

    $reportRoot = Join-Path -Path $env:ProgramData -ChildPath 'ServerCleanup\Reports'
    if (-not (Test-Path -LiteralPath $reportRoot)) {
        New-Item -Path $reportRoot -ItemType Directory -Force | Out-Null
    }
    $stamp = Get-Date -Format 'yyyy-MM-dd_HH-mm-ss'
    $txtPath = Join-Path -Path $reportRoot -ChildPath ("ServerCleanup_Summary_{0}.txt" -f $stamp)
    $jsonPath = Join-Path -Path $reportRoot -ChildPath ("ServerCleanup_Summary_{0}.json" -f $stamp)

    $summary = [PSCustomObject]@{
        ComputerName = $env:COMPUTERNAME
        GeneratedAt  = Get-Date
        AllSafe      = [bool]$AllSafe
        WhatIf       = [bool]$WhatIfPreference
        Children     = @($children)
        LogPath      = $logPath
    }

    $txtLines = @(
        'ServerCleanup summary',
        ("Computer: {0}" -f $env:COMPUTERNAME),
        ("Generated: {0}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')),
        ("AllSafe: {0}" -f [bool]$AllSafe),
        ("WhatIf: {0}" -f [bool]$WhatIfPreference),
        ''
    )
    foreach ($child in $children) {
        $txtLines += ("{0} => exit {1}" -f $child.ScriptName, $child.ExitCode)
    }

    [System.IO.File]::WriteAllText($txtPath, ($txtLines -join [Environment]::NewLine), (New-Object System.Text.UTF8Encoding($true)))
    [System.IO.File]::WriteAllText($jsonPath, (ConvertTo-JsonCompat -InputObject $summary -Depth 8), (New-Object System.Text.UTF8Encoding($true)))

    $result.Details['SummaryTxt'] = $txtPath
    $result.Details['SummaryJson'] = $jsonPath
    $result.Details['Children'] = @($children)

    if ($hasCritical) {
        $result = Complete-CleanupResult -Result $result -Status Critical
    }
    elseif ($hasPartial) {
        $result = Complete-CleanupResult -Result $result -Status Partial
    }
    else {
        $result = Complete-CleanupResult -Result $result -Status Success
    }

    $exitCode = $result.ExitCode
    Write-Output $result
    Write-Output ("Summary TXT: {0}" -f $txtPath)
    Write-Output ("Summary JSON: {0}" -f $jsonPath)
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
