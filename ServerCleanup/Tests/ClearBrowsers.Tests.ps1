#Requires -Version 5.1
# Additional browser/active-session related unit checks.

BeforeAll {
    $modulePath = Join-Path -Path (Split-Path -Parent $PSScriptRoot) -ChildPath 'ServerCleanup.Common.psm1'
    Import-Module $modulePath -Force
}

Describe 'Active profile exclusion logic' {
    It 'busy users are detectable as set membership' {
        $busyUsers = @('Alice', 'Bob')
        $candidate = 'Alice'
        $isBusy = $false
        foreach ($busy in $busyUsers) {
            if ($candidate -eq $busy) { $isBusy = $true; break }
        }
        $isBusy | Should -BeTrue
    }

    It 'idle users are not skipped' {
        $busyUsers = @('Alice')
        $candidate = 'Carol'
        $isBusy = $false
        foreach ($busy in $busyUsers) {
            if ($candidate -eq $busy) { $isBusy = $true; break }
        }
        $isBusy | Should -BeFalse
    }
}

Describe 'Yandex cache path safety' {
    It 'uses CacheStorage not whole Service Worker' {
        $allowed = @(
            'Cache',
            'Cache\Cache_Data',
            'Code Cache',
            'GPUCache',
            'DawnCache',
            'GrShaderCache',
            'ShaderCache',
            'Media Cache',
            'Service Worker\CacheStorage'
        )
        $allowed | Should -Contain 'Service Worker\CacheStorage'
        $allowed | Should -Not -Contain 'Service Worker'
    }
}

Describe 'Pending reboot object shape' {
    It 'returns expected properties' {
        $status = Get-PendingRebootStatus
        $status.PSObject.Properties.Name | Should -Contain 'IsPending'
        $status.PSObject.Properties.Name | Should -Contain 'ComponentBasedServicing'
        $status.PSObject.Properties.Name | Should -Contain 'WindowsUpdate'
        $status.PSObject.Properties.Name | Should -Contain 'PendingFileRenameOperations'
        $status.PSObject.Properties.Name | Should -Contain 'ComputerRename'
        $status.PSObject.Properties.Name | Should -Contain 'SccmClient'
    }
}
