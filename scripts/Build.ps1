#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string] $Configuration = 'Release',
    [string] $EvidenceDirectory = (Join-Path $PSScriptRoot '../artifacts/validation')
)
. (Join-Path $PSScriptRoot 'Build-Common.ps1')
$EvidenceDirectory = [IO.Path]::GetFullPath($EvidenceDirectory)
$previousUiArtifacts = $env:LARRYPLAYER_TEST_ARTIFACTS
$env:LARRYPLAYER_TEST_ARTIFACTS = Join-Path $EvidenceDirectory 'ui'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    Write-BuildEnvironment -OutputDirectory $EvidenceDirectory
    Invoke-LoggedDotNet -LogPath "$EvidenceDirectory/restore.log" -Arguments @('restore', 'LarryPlayer.slnx')
    Invoke-LoggedDotNet -LogPath "$EvidenceDirectory/build.log" -Arguments @(
        'build', 'LarryPlayer.slnx', '-c', $Configuration, '--no-restore', '-maxcpucount:2'
    )
    Invoke-LoggedDotNet -LogPath "$EvidenceDirectory/test.log" -Arguments @(
        'test', 'LarryPlayer.slnx', '-c', $Configuration, '--no-build', '--no-restore',
        '--logger', 'trx', '--results-directory', "$EvidenceDirectory/test-results",
        '--blame-hang-timeout', '90s'
    )
} finally {
    Pop-Location
    $env:LARRYPLAYER_TEST_ARTIFACTS = $previousUiArtifacts
}
