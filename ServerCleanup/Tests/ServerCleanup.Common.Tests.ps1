#Requires -Version 5.1
# Pester 5+ tests for ServerCleanup.Common.psm1
# No real system cleanup — only temp dirs and mocks.

BeforeAll {
    Remove-Module Pester -Force -ErrorAction SilentlyContinue
    Import-Module Pester -MinimumVersion 5.0 -Force
    $modulePath = Join-Path -Path (Split-Path -Parent $PSScriptRoot) -ChildPath 'ServerCleanup.Common.psm1'
    Import-Module $modulePath -Force
}

Describe 'Format-ByteSize' {
    It 'formats bytes' {
        Format-ByteSize -Bytes 500 | Should -Be '500 bytes'
    }
    It 'formats KB' {
        Format-ByteSize -Bytes 2048 | Should -Match '2[,.]00 KB'
    }
    It 'formats MB' {
        Format-ByteSize -Bytes 5MB | Should -Match '5[,.]00 MB'
    }
    It 'formats GB' {
        Format-ByteSize -Bytes 2GB | Should -Match '2[,.]00 GB'
    }
    It 'handles null as zero' {
        Format-ByteSize -Bytes $null | Should -Be '0 bytes'
    }
}

Describe 'Get-DirectorySize' {
    BeforeEach {
        $script:tempRoot = Join-Path -Path $env:TEMP -ChildPath ("SC_Size_" + [guid]::NewGuid().ToString('N'))
        New-Item -Path $script:tempRoot -ItemType Directory -Force | Out-Null
        [System.IO.File]::WriteAllBytes((Join-Path $script:tempRoot 'a.txt'), (New-Object byte[] 1000))
        $sub = Join-Path $script:tempRoot 'sub'
        New-Item -Path $sub -ItemType Directory -Force | Out-Null
        [System.IO.File]::WriteAllBytes((Join-Path $sub 'b.txt'), (New-Object byte[] 2000))
    }
    AfterEach {
        Remove-Item -LiteralPath $script:tempRoot -Recurse -Force -ErrorAction SilentlyContinue
    }

    It 'sums nested files' {
        $size = Get-DirectorySize -Path $script:tempRoot
        $size | Should -Be 3000
    }

    It 'returns 0 for missing path' {
        Get-DirectorySize -Path (Join-Path $script:tempRoot 'missing') | Should -Be 0
    }
}

Describe 'Test-IsOlderThan' {
    It 'OlderThanDays 0 always true' {
        Test-IsOlderThan -LastWriteTime (Get-Date) -OlderThanDays 0 | Should -BeTrue
    }
    It 'rejects recent files when OlderThanDays=7' {
        Test-IsOlderThan -LastWriteTime (Get-Date) -OlderThanDays 7 | Should -BeFalse
    }
    It 'accepts old files when OlderThanDays=7' {
        Test-IsOlderThan -LastWriteTime ((Get-Date).AddDays(-10)) -OlderThanDays 7 | Should -BeTrue
    }
}

Describe 'System profile filtering' {
    It 'excludes Default/Public/etc' {
        Test-IsSystemProfile -Name 'Default' | Should -BeTrue
        Test-IsSystemProfile -Name 'Public' | Should -BeTrue
        Test-IsSystemProfile -Name 'defaultuser0' | Should -BeTrue
        Test-IsSystemProfile -Name 'WDAGUtilityAccount' | Should -BeTrue
        Test-IsSystemProfile -Name 'All Users' | Should -BeTrue
        Test-IsSystemProfile -Name 'Default User' | Should -BeTrue
    }
    It 'keeps normal users' {
        Test-IsSystemProfile -Name 'Ivanov' | Should -BeFalse
    }
}

Describe 'Exit codes' {
    It 'maps known statuses' {
        Get-ServerCleanupExitCode -Name Success | Should -Be 0
        Get-ServerCleanupExitCode -Name Partial | Should -Be 1
        Get-ServerCleanupExitCode -Name Critical | Should -Be 2
        Get-ServerCleanupExitCode -Name AccessDenied | Should -Be 3
        Get-ServerCleanupExitCode -Name UnsupportedOs | Should -Be 4
        Get-ServerCleanupExitCode -Name CancelledActive | Should -Be 5
        Get-ServerCleanupExitCode -Name RebootPending | Should -Be 6
        Get-ServerCleanupExitCode -Name AlreadyRunning | Should -Be 7
    }
}

Describe 'Mutex' {
    It 'acquires and releases mutex' {
        $name = 'PesterMutex_' + [guid]::NewGuid().ToString('N')
        Enter-ScriptMutex -Name $name | Should -BeTrue
        Exit-ScriptMutex
    }

    It 'blocks second acquire from another runspace' {
        $name = 'PesterMutex2_' + [guid]::NewGuid().ToString('N')
        Enter-ScriptMutex -Name $name | Should -BeTrue
        try {
            $mutexName = 'Global\ServerCleanup_{0}' -f ($name -replace '[^A-Za-z0-9_]', '_')
            $runspace = [System.Management.Automation.Runspaces.RunspaceFactory]::CreateRunspace()
            $runspace.Open()
            $ps = [System.Management.Automation.PowerShell]::Create()
            $ps.Runspace = $runspace
            [void]$ps.AddScript({
                param($MutexName)
                $createdNew = $false
                $m = New-Object System.Threading.Mutex($false, $MutexName, [ref]$createdNew)
                try {
                    return [bool]$m.WaitOne(0)
                }
                catch [System.Threading.AbandonedMutexException] {
                    return $true
                }
                finally {
                    try { $m.Dispose() } catch { Write-Verbose $_.Exception.Message }
                }
            }).AddArgument($mutexName)
            $second = [bool]($ps.Invoke()[0])
            $ps.Dispose()
            $runspace.Dispose()
            $second | Should -BeFalse
        }
        finally {
            Exit-ScriptMutex
        }
    }
}

Describe 'Clear-DirectoryContents and freed bytes' {
    BeforeEach {
        $script:tempRoot = Join-Path -Path $env:TEMP -ChildPath ("SC_Clear_" + [guid]::NewGuid().ToString('N'))
        New-Item -Path $script:tempRoot -ItemType Directory -Force | Out-Null
        $oldFile = Join-Path $script:tempRoot 'old.txt'
        $newFile = Join-Path $script:tempRoot 'new.txt'
        Set-Content -LiteralPath $oldFile -Value ('o' * 4000) -Encoding ASCII
        Set-Content -LiteralPath $newFile -Value ('n' * 1000) -Encoding ASCII
        (Get-Item -LiteralPath $oldFile).LastWriteTime = (Get-Date).AddDays(-30)
        (Get-Item -LiteralPath $newFile).LastWriteTime = Get-Date
    }
    AfterEach {
        Remove-Item -LiteralPath $script:tempRoot -Recurse -Force -ErrorAction SilentlyContinue
    }

    It 'deletes only old files and calculates real freed size' {
        $before = Get-DirectorySize -Path $script:tempRoot
        $stats = Clear-DirectoryContents -Path $script:tempRoot -OlderThanDays 7 -Confirm:$false
        $after = Get-DirectorySize -Path $script:tempRoot

        Test-Path -LiteralPath (Join-Path $script:tempRoot 'old.txt') | Should -BeFalse
        Test-Path -LiteralPath (Join-Path $script:tempRoot 'new.txt') | Should -BeTrue
        $stats.FreedBytes | Should -Be ($before - $after)
        $stats.SizeBeforeBytes | Should -Be $before
        $stats.SizeAfterBytes | Should -Be $after
    }

    It 'WhatIf does not delete' {
        $stats = Clear-DirectoryContents -Path $script:tempRoot -OlderThanDays 0 -WhatIf
        Test-Path -LiteralPath (Join-Path $script:tempRoot 'old.txt') | Should -BeTrue
        Test-Path -LiteralPath (Join-Path $script:tempRoot 'new.txt') | Should -BeTrue
        $stats.DeletedFiles | Should -Be 0
    }

    It 'handles missing directory' {
        $missing = Join-Path $script:tempRoot 'nope'
        $stats = Clear-DirectoryContents -Path $missing -Confirm:$false
        $stats.SkippedItems | Should -BeGreaterThan 0
    }
}

Describe 'Complete-CleanupResult' {
    It 'computes freed bytes and exit code' {
        $r = New-CleanupResult -ScriptName 'unit'
        $r.SizeBeforeBytes = 1000
        $r.SizeAfterBytes = 400
        $r.FailedItems = 0
        $done = Complete-CleanupResult -Result $r -Status Success
        $done.FreedBytes | Should -Be 600
        $done.ExitCode | Should -Be 0
        $done.Status | Should -Be 'Success'
    }

    It 'Partial maps to exit 1' {
        $r = New-CleanupResult -ScriptName 'unit'
        $done = Complete-CleanupResult -Result $r -Status Partial
        $done.ExitCode | Should -Be 1
    }
}

Describe 'Restore-TrackedService behavior' {
    It 'is no-op for null state' {
        { Restore-TrackedService -State $null -Confirm:$false } | Should -Not -Throw
    }

    It 'is no-op when Exists is false' {
        $state = [PSCustomObject]@{
            Name          = 'FakeSvc'
            InitialStatus = 'Running'
            Exists        = $false
            StopAttempted = $true
        }
        { Restore-TrackedService -State $state -Confirm:$false } | Should -Not -Throw
    }

    It 'does not attempt start when InitialStatus is Stopped' {
        # Missing service + InitialStatus Stopped => no start attempt / no throw
        $state = [PSCustomObject]@{
            Name          = ('NoSuchSvc_' + [guid]::NewGuid().ToString('N'))
            InitialStatus = 'Stopped'
            Exists        = $true
            StopAttempted = $false
        }
        { Restore-TrackedService -State $state -Confirm:$false } | Should -Not -Throw
    }
}

Describe 'Get-UserProfileDirectories excludes system profiles' {
    BeforeAll {
        $script:usersRoot = Join-Path -Path $env:TEMP -ChildPath ("SC_Users_" + [guid]::NewGuid().ToString('N'))
        New-Item -Path $script:usersRoot -ItemType Directory -Force | Out-Null
        foreach ($n in @('Default', 'Public', 'All Users', 'defaultuser0', 'WDAGUtilityAccount', 'Alice', 'Bob')) {
            New-Item -Path (Join-Path $script:usersRoot $n) -ItemType Directory -Force | Out-Null
        }
    }
    AfterAll {
        Remove-Item -LiteralPath $script:usersRoot -Recurse -Force -ErrorAction SilentlyContinue
    }

    It 'returns only normal profiles' {
        $dirs = @(Get-UserProfileDirectories -UsersRoot $script:usersRoot)
        $names = @($dirs | ForEach-Object { $_.Name })
        $names | Should -Contain 'Alice'
        $names | Should -Contain 'Bob'
        $names | Should -Not -Contain 'Default'
        $names | Should -Not -Contain 'Public'
        $names | Should -Not -Contain 'defaultuser0'
    }

    It 'filters by UserName' {
        $dirs = @(Get-UserProfileDirectories -UsersRoot $script:usersRoot -UserName @('Alice'))
        $dirs.Count | Should -Be 1
        $dirs[0].Name | Should -Be 'Alice'
    }
}
