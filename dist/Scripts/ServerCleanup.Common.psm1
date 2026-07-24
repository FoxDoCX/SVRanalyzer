#Requires -Version 5.1
<#
.SYNOPSIS
    Общие функции набора ServerCleanup для Windows PowerShell 5.1.
#>

Set-StrictMode -Version Latest

$script:CleanupLogPath = $null
$script:CleanupMutex = $null
$script:CleanupMutexName = $null

$script:ExcludedProfileNames = @(
    'Default',
    'Default User',
    'Public',
    'All Users',
    'defaultuser0',
    'WDAGUtilityAccount'
)

function Get-ServerCleanupExitCode {
    param(
        [Parameter(Mandatory = $true)]
        [ValidateSet('Success', 'Partial', 'Critical', 'AccessDenied', 'UnsupportedOs', 'CancelledActive', 'RebootPending', 'AlreadyRunning')]
        [string]$Name
    )

    switch ($Name) {
        'Success'         { return 0 }
        'Partial'         { return 1 }
        'Critical'        { return 2 }
        'AccessDenied'    { return 3 }
        'UnsupportedOs'   { return 4 }
        'CancelledActive' { return 5 }
        'RebootPending'   { return 6 }
        'AlreadyRunning'  { return 7 }
        default           { return 2 }
    }
}

function Test-IsAdministrator {
    try {
        $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
        $principal = New-Object Security.Principal.WindowsPrincipal($identity)
        return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    }
    catch {
        Write-Verbose $_.Exception.Message
        return $false
    }
}

function Format-ByteSize {
    param(
        [Parameter(Mandatory = $true)]
        [AllowNull()]
        [Nullable[int64]]$Bytes
    )

    if ($null -eq $Bytes) {
        $Bytes = [int64]0
    }

    $value = [int64]$Bytes
    if ($value -lt 0) {
        $value = [int64]0
    }

    if ($value -ge 1TB) { return ('{0:N2} TB' -f ($value / 1TB)) }
    if ($value -ge 1GB) { return ('{0:N2} GB' -f ($value / 1GB)) }
    if ($value -ge 1MB) { return ('{0:N2} MB' -f ($value / 1MB)) }
    if ($value -ge 1KB) { return ('{0:N2} KB' -f ($value / 1KB)) }
    return ('{0} bytes' -f $value)
}

function Get-LongPath {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    if ([string]::IsNullOrWhiteSpace($Path)) {
        return $Path
    }

    if ($Path.StartsWith('\\?\')) {
        return $Path
    }

    if ($Path.StartsWith('\\')) {
        return ('\\?\UNC\{0}' -f $Path.Substring(2))
    }

    return ('\\?\{0}' -f $Path)
}

function Test-IsReparsePoint {
    param(
        [Parameter(Mandatory = $true)]
        [System.IO.FileSystemInfo]$Item
    )

    return (($Item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -eq [System.IO.FileAttributes]::ReparsePoint)
}

function Get-DirectorySize {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [switch]$SkipReparsePoints
    )

    if (-not (Test-Path -LiteralPath $Path)) {
        return [int64]0
    }

    $total = [int64]0
    $stack = New-Object System.Collections.Generic.Stack[string]
    $stack.Push($Path)

    while ($stack.Count -gt 0) {
        $current = $stack.Pop()
        try {
            $dirInfo = New-Object System.IO.DirectoryInfo($current)
            foreach ($file in $dirInfo.EnumerateFiles()) {
                try {
                    if ($SkipReparsePoints -and (Test-IsReparsePoint -Item $file)) {
                        continue
                    }
                    $total += [int64]$file.Length
                }
                catch {
                    Write-Verbose $_.Exception.Message
                }
            }

            foreach ($dir in $dirInfo.EnumerateDirectories()) {
                try {
                    if ($SkipReparsePoints -and (Test-IsReparsePoint -Item $dir)) {
                        continue
                    }
                    $stack.Push($dir.FullName)
                }
                catch {
                    Write-Verbose $_.Exception.Message
                }
            }
        }
        catch {
            Write-Verbose $_.Exception.Message
        }
    }

    return $total
}

function Get-ExcludedProfileNames {
    return @($script:ExcludedProfileNames)
}

function Test-IsSystemProfile {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Name
    )

    $excluded = Get-ExcludedProfileNames
    foreach ($item in $excluded) {
        if ($Name -eq $item) {
            return $true
        }
    }

    return $false
}

function Get-UserProfileDirectories {
    [CmdletBinding()]
    param(
        [string]$UsersRoot = $(Join-Path -Path $env:SystemDrive -ChildPath 'Users'),

        [string[]]$UserName = @()
    )

    if (-not (Test-Path -LiteralPath $UsersRoot)) {
        return @()
    }

    $dirs = @(Get-ChildItem -LiteralPath $UsersRoot -Directory -Force -ErrorAction SilentlyContinue |
        Where-Object { -not (Test-IsSystemProfile -Name $_.Name) })

    if ($UserName -and $UserName.Count -gt 0) {
        $wanted = @($UserName | ForEach-Object { $_.ToLowerInvariant() })
        $dirs = @($dirs | Where-Object { $wanted -contains $_.Name.ToLowerInvariant() })
    }

    return $dirs
}

function Get-ActiveUserProfileNames {
    [CmdletBinding()]
    param()

    $names = New-Object System.Collections.Generic.HashSet[string] ([StringComparer]::OrdinalIgnoreCase)

    try {
        $owners = Get-CimInstance -ClassName Win32_Process -ErrorAction Stop |
            ForEach-Object {
                try {
                    $owner = Invoke-CimMethod -InputObject $_ -MethodName GetOwner -ErrorAction Stop
                    if ($owner -and $owner.User) {
                        [string]$owner.User
                    }
                }
                catch {
                    Write-Verbose $_.Exception.Message
                }
            } |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_) }

        foreach ($ownerName in $owners) {
            [void]$names.Add($ownerName)
        }
    }
    catch {
        Write-Verbose ("CIM process owners unavailable: {0}" -f $_.Exception.Message)
    }

    try {
        $quserRaw = & quser.exe 2>&1
        if ($LASTEXITCODE -eq 0 -or $quserRaw) {
            foreach ($line in @($quserRaw)) {
                $text = [string]$line
                if ($text -match 'USERNAME|ИМЯ\s+ПОЛЬЗОВАТЕЛЯ' -or [string]::IsNullOrWhiteSpace($text)) {
                    continue
                }
                $trimmed = $text.Trim()
                if ($trimmed.StartsWith('>')) {
                    $trimmed = $trimmed.Substring(1).Trim()
                }
                $parts = $trimmed -split '\s+'
                if ($parts.Count -gt 0 -and -not [string]::IsNullOrWhiteSpace($parts[0])) {
                    [void]$names.Add($parts[0])
                }
            }
        }
    }
    catch {
        Write-Verbose ("quser unavailable: {0}" -f $_.Exception.Message)
    }

    return @($names)
}

function Get-PendingRebootStatus {
    [CmdletBinding()]
    param()

    $cbs = Test-Path -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending'
    $wu = Test-Path -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired'

    $pendingRename = $false
    try {
        $sm = Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager' -Name PendingFileRenameOperations -ErrorAction Stop
        if ($null -ne $sm.PendingFileRenameOperations) {
            $pendingRename = $true
        }
    }
    catch {
        Write-Verbose $_.Exception.Message
        $pendingRename = $false
    }

    $computerRename = $false
    try {
        if (Test-Path -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\ComputerName\ActiveComputerName') {
            $active = (Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\ComputerName\ActiveComputerName' -Name ComputerName -ErrorAction Stop).ComputerName
            $pending = (Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\ComputerName\ComputerName' -Name ComputerName -ErrorAction Stop).ComputerName
            if ($active -ne $pending) {
                $computerRename = $true
            }
        }
    }
    catch {
        Write-Verbose $_.Exception.Message
        $computerRename = $false
    }

    $sccm = $false
    try {
        $ccm = Get-CimInstance -Namespace 'ROOT\ccm\ClientSDK' -ClassName CCM_ClientUtilities -ErrorAction Stop
        if ($ccm) {
            $rebootResult = $ccm | Invoke-CimMethod -MethodName DetermineIfRebootPending -ErrorAction Stop
            if ($rebootResult -and ($rebootResult.RebootPending -eq $true -or $rebootResult.IsHardRebootPending -eq $true)) {
                $sccm = $true
            }
        }
    }
    catch {
        Write-Verbose $_.Exception.Message
        $sccm = $false
    }

    $isPending = ($cbs -or $wu -or $pendingRename -or $computerRename -or $sccm)

    return [PSCustomObject]@{
        ComponentBasedServicing     = [bool]$cbs
        WindowsUpdate               = [bool]$wu
        PendingFileRenameOperations = [bool]$pendingRename
        ComputerRename              = [bool]$computerRename
        SccmClient                  = [bool]$sccm
        IsPending                   = [bool]$isPending
    }
}

function Initialize-CleanupLogging {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$ScriptName,

        [hashtable]$Parameters = @{}
    )

    $root = Join-Path -Path $env:ProgramData -ChildPath 'ServerCleanup'
    $logs = Join-Path -Path $root -ChildPath 'Logs'
    $reports = Join-Path -Path $root -ChildPath 'Reports'

    if (-not (Test-Path -LiteralPath $logs)) {
        New-Item -Path $logs -ItemType Directory -Force | Out-Null
    }
    if (-not (Test-Path -LiteralPath $reports)) {
        New-Item -Path $reports -ItemType Directory -Force | Out-Null
    }

    $stamp = Get-Date -Format 'yyyy-MM-dd_HH-mm-ss'
    $logFile = Join-Path -Path $logs -ChildPath ('{0}_{1}.log' -f $ScriptName, $stamp)
    $script:CleanupLogPath = $logFile

    $os = $null
    try {
        $os = Get-CimInstance -ClassName Win32_OperatingSystem -ErrorAction Stop
    }
    catch {
        Write-Verbose $_.Exception.Message
        $os = $null
    }

    $header = @(
        ('StartTime: {0}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
        ('ComputerName: {0}' -f $env:COMPUTERNAME)
        ('UserName: {0}\{1}' -f $env:USERDOMAIN, $env:USERNAME)
        ('Windows: {0}' -f $(if ($os) { '{0} {1} build {2}' -f $os.Caption, $os.Version, $os.BuildNumber } else { 'Unknown' }))
        ('ScriptName: {0}' -f $ScriptName)
        ('LogPath: {0}' -f $logFile)
        'Parameters:'
    )

    foreach ($key in ($Parameters.Keys | Sort-Object)) {
        $header += ('  {0} = {1}' -f $key, ($Parameters[$key] | Out-String).Trim())
    }

    [System.IO.File]::WriteAllText($logFile, (($header -join [Environment]::NewLine) + [Environment]::NewLine), (New-Object System.Text.UTF8Encoding($true)))
    return $logFile
}

function Write-Log {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Message,

        [ValidateSet('INFO', 'OK', 'WARN', 'ERROR', 'VERBOSE')]
        [string]$Level = 'INFO'
    )

    $line = '{0} [{1}] {2}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Level, $Message

    if ($script:CleanupLogPath) {
        try {
            Add-Content -LiteralPath $script:CleanupLogPath -Value $line -Encoding UTF8
        }
        catch {
            Write-Verbose $_.Exception.Message
        }
    }

    switch ($Level) {
        'OK'      { Write-Output $line }
        'WARN'    { Write-Warning $Message }
        'ERROR'   { Write-Error -Message $Message -ErrorAction Continue }
        'VERBOSE' { Write-Verbose $Message }
        default   { Write-Output $line }
    }
}

function New-CleanupResult {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$ScriptName,

        [string]$LogPath = $script:CleanupLogPath
    )

    return [PSCustomObject]@{
        ScriptName         = $ScriptName
        StartTime          = Get-Date
        EndTime            = $null
        Duration           = $null
        DeletedFiles       = 0
        DeletedDirectories = 0
        SkippedItems       = 0
        FailedItems        = 0
        SizeBeforeBytes    = [int64]0
        SizeAfterBytes     = [int64]0
        FreedBytes         = [int64]0
        Status             = 'Running'
        ExitCode           = 0
        LogPath            = $LogPath
        Details            = @{}
    }
}

function Complete-CleanupResult {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [psobject]$Result,

        [ValidateSet('Success', 'Partial', 'Critical', 'AccessDenied', 'UnsupportedOs', 'CancelledActive', 'RebootPending', 'AlreadyRunning')]
        [string]$Status = 'Success',

        [Nullable[int]]$ExitCode
    )

    $Result.EndTime = Get-Date
    $Result.Duration = $Result.EndTime - $Result.StartTime
    $Result.FreedBytes = [math]::Max([int64]0, [int64]($Result.SizeBeforeBytes - $Result.SizeAfterBytes))
    $Result.Status = $Status

    if ($PSBoundParameters.ContainsKey('ExitCode') -and $null -ne $ExitCode) {
        $Result.ExitCode = [int]$ExitCode
    }
    else {
        $Result.ExitCode = Get-ServerCleanupExitCode -Name $Status
    }

    Write-Log ("Status: {0}; ExitCode: {1}; Freed: {2}; Duration: {3}" -f `
        $Result.Status, $Result.ExitCode, (Format-ByteSize -Bytes $Result.FreedBytes), $Result.Duration) -Level INFO

    return $Result
}

function Enter-ScriptMutex {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Name
    )

    $mutexName = 'Global\ServerCleanup_{0}' -f ($Name -replace '[^A-Za-z0-9_]', '_')
    $createdNew = $false
    $mutex = New-Object System.Threading.Mutex($false, $mutexName, [ref]$createdNew)

    $acquired = $false
    try {
        $acquired = $mutex.WaitOne(0)
    }
    catch [System.Threading.AbandonedMutexException] {
        $acquired = $true
    }

    if (-not $acquired) {
        $mutex.Dispose()
        return $false
    }

    $script:CleanupMutex = $mutex
    $script:CleanupMutexName = $mutexName
    return $true
}

function Exit-ScriptMutex {
    [CmdletBinding()]
    param()

    if ($null -ne $script:CleanupMutex) {
        try {
            $script:CleanupMutex.ReleaseMutex() | Out-Null
        }
        catch {
            Write-Verbose $_.Exception.Message
        }
        try {
            $script:CleanupMutex.Dispose()
        }
        catch {
            Write-Verbose $_.Exception.Message
        }
        $script:CleanupMutex = $null
        $script:CleanupMutexName = $null
    }
}

function Wait-ServiceStatusSafe {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Name,

        [Parameter(Mandatory = $true)]
        [ValidateSet('Running', 'Stopped')]
        [string]$Status,

        [int]$TimeoutSeconds = 60
    )

    $service = Get-Service -Name $Name -ErrorAction SilentlyContinue
    if (-not $service) {
        return $false
    }

    try {
        $service.WaitForStatus($Status, [TimeSpan]::FromSeconds($TimeoutSeconds))
        return $true
    }
    catch {
        Write-Log ("Service '{0}' did not reach '{1}' within {2}s: {3}" -f $Name, $Status, $TimeoutSeconds, $_.Exception.Message) -Level WARN
        return $false
    }
}

function Stop-TrackedService {
    [CmdletBinding(SupportsShouldProcess = $true)]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Name,

        [int]$TimeoutSeconds = 60
    )

    $service = Get-Service -Name $Name -ErrorAction SilentlyContinue
    if (-not $service) {
        Write-Log ("Service not found: {0}" -f $Name) -Level WARN
        return $null
    }

    $state = [PSCustomObject]@{
        Name          = $Name
        InitialStatus = [string]$service.Status
        Exists        = $true
        StopAttempted = $false
    }

    if ($service.Status -ne 'Stopped') {
        if ($PSCmdlet.ShouldProcess($Name, 'Stop-Service')) {
            $state.StopAttempted = $true
            Stop-Service -Name $Name -Force -ErrorAction Stop
            [void](Wait-ServiceStatusSafe -Name $Name -Status Stopped -TimeoutSeconds $TimeoutSeconds)
        }
    }

    return $state
}

function Restore-TrackedService {
    [CmdletBinding(SupportsShouldProcess = $true)]
    param(
        [Parameter(Mandatory = $true)]
        [AllowNull()]
        $State,

        [int]$TimeoutSeconds = 60
    )

    if ($null -eq $State -or -not $State.Exists) {
        return
    }

    if ($State.InitialStatus -eq 'Running') {
        $current = Get-Service -Name $State.Name -ErrorAction SilentlyContinue
        if ($current -and $current.Status -ne 'Running') {
            if ($PSCmdlet.ShouldProcess($State.Name, 'Start-Service')) {
                Start-Service -Name $State.Name -ErrorAction SilentlyContinue
                [void](Wait-ServiceStatusSafe -Name $State.Name -Status Running -TimeoutSeconds $TimeoutSeconds)
            }
        }
    }
}

function Test-IsOlderThan {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [datetime]$LastWriteTime,

        [Parameter(Mandatory = $true)]
        [int]$OlderThanDays
    )

    if ($OlderThanDays -le 0) {
        return $true
    }

    return ($LastWriteTime -lt (Get-Date).AddDays(-1 * $OlderThanDays))
}

function Clear-DirectoryContents {
    [CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [int]$OlderThanDays = 0,

        [string[]]$Extensions = @(),

        [string[]]$ExcludeNames = @(),

        [string[]]$ExcludePaths = @(),

        [switch]$SkipReparsePoints,

        [switch]$DeepFirst,

        [psobject]$Result
    )

    $stats = [PSCustomObject]@{
        DeletedFiles       = 0
        DeletedDirectories = 0
        SkippedItems       = 0
        FailedItems        = 0
        SizeBeforeBytes    = [int64]0
        SizeAfterBytes     = [int64]0
        FreedBytes         = [int64]0
    }

    if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
        Write-Log ("Directory missing, skip: {0}" -f $Path) -Level WARN
        $stats.SkippedItems++
        return $stats
    }

    $stats.SizeBeforeBytes = Get-DirectorySize -Path $Path -SkipReparsePoints:$SkipReparsePoints

    $excludeNameSet = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($n in $ExcludeNames) { [void]$excludeNameSet.Add($n) }

    $excludePathSet = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($p in $ExcludePaths) {
        if (-not [string]::IsNullOrWhiteSpace($p)) {
            [void]$excludePathSet.Add([System.IO.Path]::GetFullPath($p))
        }
    }

    $extensionSet = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($ext in $Extensions) {
        if ([string]::IsNullOrWhiteSpace($ext)) { continue }
        $normalized = if ($ext.StartsWith('.')) { $ext } else { '.' + $ext }
        [void]$extensionSet.Add($normalized)
    }

    $files = New-Object System.Collections.Generic.List[System.IO.FileInfo]
    $dirs = New-Object System.Collections.Generic.List[System.IO.DirectoryInfo]
    $stack = New-Object System.Collections.Generic.Stack[string]
    $stack.Push($Path)

    while ($stack.Count -gt 0) {
        $current = $stack.Pop()
        try {
            $dirInfo = New-Object System.IO.DirectoryInfo($current)
            foreach ($file in $dirInfo.EnumerateFiles()) {
                try {
                    if ($SkipReparsePoints -and (Test-IsReparsePoint -Item $file)) {
                        $stats.SkippedItems++
                        continue
                    }
                    if ($excludeNameSet.Contains($file.Name)) {
                        $stats.SkippedItems++
                        continue
                    }
                    $full = $file.FullName
                    if ($excludePathSet.Contains($full)) {
                        $stats.SkippedItems++
                        continue
                    }
                    if ($extensionSet.Count -gt 0 -and -not $extensionSet.Contains($file.Extension)) {
                        $stats.SkippedItems++
                        continue
                    }
                    if (-not (Test-IsOlderThan -LastWriteTime $file.LastWriteTime -OlderThanDays $OlderThanDays)) {
                        $stats.SkippedItems++
                        continue
                    }
                    $files.Add($file)
                }
                catch {
                    $stats.FailedItems++
                    Write-Log ("Enumerate file failed: {0} :: {1}" -f $current, $_.Exception.Message) -Level ERROR
                }
            }

            foreach ($dir in $dirInfo.EnumerateDirectories()) {
                try {
                    if ($SkipReparsePoints -and (Test-IsReparsePoint -Item $dir)) {
                        $stats.SkippedItems++
                        continue
                    }
                    if ($excludeNameSet.Contains($dir.Name)) {
                        $stats.SkippedItems++
                        continue
                    }
                    $full = $dir.FullName
                    if ($excludePathSet.Contains($full)) {
                        $stats.SkippedItems++
                        continue
                    }
                    $dirs.Add($dir)
                    $stack.Push($dir.FullName)
                }
                catch {
                    $stats.FailedItems++
                    Write-Log ("Enumerate dir failed: {0} :: {1}" -f $current, $_.Exception.Message) -Level ERROR
                }
            }
        }
        catch {
            $stats.FailedItems++
            Write-Log ("Enumerate path failed: {0} :: {1}" -f $current, $_.Exception.Message) -Level ERROR
        }
    }

    $orderedFiles = if ($DeepFirst) {
        @($files | Sort-Object { $_.FullName.Length } -Descending)
    }
    else {
        @($files)
    }

    foreach ($file in $orderedFiles) {
        $target = $file.FullName
        if (-not $PSCmdlet.ShouldProcess($target, 'Remove file')) {
            $stats.SkippedItems++
            continue
        }

        try {
            Remove-Item -LiteralPath $target -Force -ErrorAction Stop
            if (-not (Test-Path -LiteralPath $target)) {
                $stats.DeletedFiles++
            }
            else {
                $stats.FailedItems++
                Write-Log ("File still present after delete: {0}" -f $target) -Level ERROR
            }
        }
        catch {
            $stats.FailedItems++
            Write-Log ("Delete file failed: {0} :: {1}" -f $target, $_.Exception.Message) -Level ERROR
        }
    }

    $orderedDirs = @($dirs | Sort-Object { $_.FullName.Length } -Descending)
    foreach ($dir in $orderedDirs) {
        $target = $dir.FullName
        if ($target -eq $Path) {
            continue
        }

        try {
            $remaining = @(Get-ChildItem -LiteralPath $target -Force -ErrorAction SilentlyContinue)
            if ($remaining.Count -gt 0) {
                continue
            }
        }
        catch {
            Write-Verbose $_.Exception.Message
            continue
        }

        if (-not $PSCmdlet.ShouldProcess($target, 'Remove empty directory')) {
            $stats.SkippedItems++
            continue
        }

        try {
            Remove-Item -LiteralPath $target -Force -ErrorAction Stop
            if (-not (Test-Path -LiteralPath $target)) {
                $stats.DeletedDirectories++
            }
            else {
                $stats.FailedItems++
                Write-Log ("Directory still present after delete: {0}" -f $target) -Level ERROR
            }
        }
        catch {
            $stats.FailedItems++
            Write-Log ("Delete directory failed: {0} :: {1}" -f $target, $_.Exception.Message) -Level ERROR
        }
    }

    $stats.SizeAfterBytes = Get-DirectorySize -Path $Path -SkipReparsePoints:$SkipReparsePoints
    $stats.FreedBytes = [math]::Max([int64]0, [int64]($stats.SizeBeforeBytes - $stats.SizeAfterBytes))

    if ($Result) {
        $Result.DeletedFiles += $stats.DeletedFiles
        $Result.DeletedDirectories += $stats.DeletedDirectories
        $Result.SkippedItems += $stats.SkippedItems
        $Result.FailedItems += $stats.FailedItems
    }

    return $stats
}

function Get-BrowserProcessOwners {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string[]]$ProcessNames,

        [string[]]$AllowedPathPrefixes = @()
    )

    $owners = New-Object System.Collections.Generic.HashSet[string] ([StringComparer]::OrdinalIgnoreCase)
    $details = New-Object System.Collections.Generic.List[object]

    foreach ($procName in $ProcessNames) {
        $procs = @(Get-Process -Name $procName -ErrorAction SilentlyContinue)
        foreach ($proc in $procs) {
            try {
                $path = $null
                try { $path = $proc.Path } catch { Write-Verbose $_.Exception.Message; $path = $null }

                if ($AllowedPathPrefixes.Count -gt 0 -and $path) {
                    $allowed = $false
                    foreach ($prefix in $AllowedPathPrefixes) {
                        if ($path.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
                            $allowed = $true
                            break
                        }
                    }
                    if (-not $allowed) {
                        continue
                    }
                }

                $cim = Get-CimInstance -ClassName Win32_Process -Filter ("ProcessId = {0}" -f $proc.Id) -ErrorAction SilentlyContinue
                $ownerName = $null
                $domain = $null
                if ($cim) {
                    $owner = Invoke-CimMethod -InputObject $cim -MethodName GetOwner -ErrorAction SilentlyContinue
                    if ($owner) {
                        $ownerName = [string]$owner.User
                        $domain = [string]$owner.Domain
                    }
                }

                if ($ownerName) {
                    [void]$owners.Add($ownerName)
                }

                $details.Add([PSCustomObject]@{
                    ProcessName = $proc.ProcessName
                    Id          = $proc.Id
                    SessionId   = $proc.SessionId
                    Path        = $path
                    User        = $ownerName
                    Domain      = $domain
                })
            }
            catch {
                Write-Log ("Process inspect failed PID {0}: {1}" -f $proc.Id, $_.Exception.Message) -Level WARN
            }
        }
    }

    return [PSCustomObject]@{
        Owners  = @($owners)
        Details = @($details)
    }
}

function Stop-BrowserProcessesSafe {
    [CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
    param(
        [Parameter(Mandatory = $true)]
        [string[]]$ProcessNames,

        [string[]]$AllowedPathPrefixes = @(),

        [int]$WaitSeconds = 5
    )

    $info = Get-BrowserProcessOwners -ProcessNames $ProcessNames -AllowedPathPrefixes $AllowedPathPrefixes
    foreach ($item in $info.Details) {
        $desc = ("PID={0}; User={1}; SessionId={2}; Path={3}" -f $item.Id, $item.User, $item.SessionId, $item.Path)
        Write-Log ("Force-close candidate: {0}" -f $desc) -Level WARN
        if ($PSCmdlet.ShouldProcess($desc, 'Stop-Process')) {
            try {
                Stop-Process -Id $item.Id -Force -ErrorAction Stop
            }
            catch {
                Write-Log ("Stop-Process failed: {0} :: {1}" -f $desc, $_.Exception.Message) -Level ERROR
            }
        }
    }

    Start-Sleep -Seconds $WaitSeconds

    $remaining = @(Get-Process -Name $ProcessNames -ErrorAction SilentlyContinue)
    return [PSCustomObject]@{
        StoppedDetails = $info.Details
        RemainingCount = $remaining.Count
    }
}

function ConvertTo-JsonCompat {
    param(
        [Parameter(Mandatory = $true)]
        $InputObject,

        [int]$Depth = 6
    )

    return ($InputObject | ConvertTo-Json -Depth $Depth -Compress:$false)
}

Export-ModuleMember -Function @(
    'Get-ServerCleanupExitCode',
    'Test-IsAdministrator',
    'Format-ByteSize',
    'Get-LongPath',
    'Test-IsReparsePoint',
    'Get-DirectorySize',
    'Get-ExcludedProfileNames',
    'Test-IsSystemProfile',
    'Get-UserProfileDirectories',
    'Get-ActiveUserProfileNames',
    'Get-PendingRebootStatus',
    'Initialize-CleanupLogging',
    'Write-Log',
    'New-CleanupResult',
    'Complete-CleanupResult',
    'Enter-ScriptMutex',
    'Exit-ScriptMutex',
    'Wait-ServiceStatusSafe',
    'Stop-TrackedService',
    'Restore-TrackedService',
    'Test-IsOlderThan',
    'Clear-DirectoryContents',
    'Get-BrowserProcessOwners',
    'Stop-BrowserProcessesSafe',
    'ConvertTo-JsonCompat'
)
