#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string] $Configuration = 'Release',
    [string] $EvidenceDirectory = (Join-Path $PSScriptRoot '../artifacts/validation')
)
. (Join-Path $PSScriptRoot 'Build-Common.ps1')
$EvidenceDirectory = [IO.Path]::GetFullPath($EvidenceDirectory)
$previousUiArtifacts = $env:CLEARPLAYER_TEST_ARTIFACTS
$env:CLEARPLAYER_TEST_ARTIFACTS = Join-Path $EvidenceDirectory 'ui'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    Write-BuildEnvironment -OutputDirectory $EvidenceDirectory
    Invoke-LoggedDotNet -LogPath "$EvidenceDirectory/restore.log" -Arguments @('restore', 'ClearPlayer.slnx')
    Invoke-LoggedDotNet -LogPath "$EvidenceDirectory/build.log" -Arguments @(
        'build', 'ClearPlayer.slnx', '-c', $Configuration, '--no-restore', '-maxcpucount:2'
    )
    Invoke-LoggedDotNet -LogPath "$EvidenceDirectory/test.log" -Arguments @(
        'test', 'ClearPlayer.slnx', '-c', $Configuration, '--no-build', '--no-restore',
        '--logger', 'trx', '--results-directory', "$EvidenceDirectory/test-results",
        '--blame-hang-timeout', '90s'
    )
} finally {
    Pop-Location
    $env:CLEARPLAYER_TEST_ARTIFACTS = $previousUiArtifacts
}
