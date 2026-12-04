#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string] $Configuration = 'Release',
    [string] $EvidenceDirectory = (Join-Path $PSScriptRoot '../artifacts/validation')
)
. (Join-Path $PSScriptRoot 'Build-Common.ps1')
$EvidenceDirectory = [IO.Path]::GetFullPath($EvidenceDirectory)
$previousUiArtifacts = $env:NOPLAYER_TEST_ARTIFACTS
$env:NOPLAYER_TEST_ARTIFACTS = Join-Path $EvidenceDirectory 'ui'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    Write-BuildEnvironment -OutputDirectory $EvidenceDirectory
    Invoke-LoggedDotNet -LogPath "$EvidenceDirectory/restore.log" -Arguments @('restore', 'NoPlayer.slnx')
    Invoke-LoggedDotNet -LogPath "$EvidenceDirectory/build.log" -Arguments @(
        'build', 'NoPlayer.slnx', '-c', $Configuration, '--no-restore', '-maxcpucount:2'
    )
    Invoke-LoggedDotNet -LogPath "$EvidenceDirectory/test.log" -Arguments @(
        'test', 'NoPlayer.slnx', '-c', $Configuration, '--no-build', '--no-restore',
        '--logger', 'trx', '--results-directory', "$EvidenceDirectory/test-results",
        '--blame-hang-timeout', '90s'
    )
    if ($IsWindows) {
        & "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive `
            -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot '../tests/UpdateInstaller.Tests.ps1') `
            -OutputDirectory "$EvidenceDirectory/update-installer" 2>&1 |
            Tee-Object -FilePath "$EvidenceDirectory/update-installer.log" | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'The native update installer checks failed.' }
    }
} finally {
    Pop-Location
    $env:NOPLAYER_TEST_ARTIFACTS = $previousUiArtifacts
}
