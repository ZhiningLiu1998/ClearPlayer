#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string] $Configuration = 'Release',
    [string] $OutputDirectory = (Join-Path $PSScriptRoot '../artifacts'),
    [string] $Version = ''
)
. (Join-Path $PSScriptRoot 'Build-Common.ps1')
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (!$Version) {
    [xml] $properties = Get-Content (Join-Path $repository 'Directory.Build.props') -Raw
    $Version = [string]$properties.Project.PropertyGroup.Version
}
if ($Version -notmatch '^\d+\.\d+\.\d+([-.][A-Za-z0-9.]+)?$') {
    throw 'Version must be a semantic version such as 0.1.0 or 0.1.0-preview.1.'
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$packageName = "LarryPlayer-$Version-win-x64"
$publishDirectory = Join-Path $OutputDirectory $packageName
$evidence = Join-Path $OutputDirectory 'validation/publish'
Push-Location $repository
try {
    Write-BuildEnvironment -OutputDirectory $evidence
    foreach ($required in @('LICENSE', 'README.md', 'THIRD_PARTY_NOTICES.md', 'licenses', 'docs/DESIGN.md')) {
        if (-not (Test-Path (Join-Path $repository $required))) {
            throw "The repository is missing a required package document: $required."
        }
    }
    if (Test-Path $publishDirectory) {
        throw "Output already exists: $publishDirectory. Choose an empty output directory to avoid stale package files."
    }
    Invoke-LoggedDotNet -LogPath "$evidence/publish.log" -Arguments @(
        'publish', 'src/LarryPlayer.App/LarryPlayer.App.csproj', '-c', $Configuration,
        '-r', 'win-x64', '--self-contained', 'true', '-p:PublishSingleFile=false',
        '-p:PublishTrimmed=false', '-p:VlcWindowsX64Enabled=true',
        '-p:VlcWindowsX86Enabled=false', '-p:VlcWindowsArm64Enabled=false',
        "-p:Version=$Version", '-maxcpucount:2', '-o', $publishDirectory
    )
    $runtimeConfigs = @(Get-ChildItem $publishDirectory -Filter '*.runtimeconfig.json')
    if ($runtimeConfigs.Count -ne 1) {
        throw 'The portable folder must contain exactly one application runtime configuration.'
    }
    $assemblyName = $runtimeConfigs[0].Name -replace '\.runtimeconfig\.json$', ''
    foreach ($required in @("$assemblyName.exe", 'coreclr.dll', 'hostfxr.dll', 'hostpolicy.dll')) {
        if (-not (Test-Path (Join-Path $publishDirectory $required))) {
            throw "Self-contained package is missing $required."
        }
    }

    $nativeDirectory = Join-Path $publishDirectory 'libvlc/win-x64'
    $assets = Get-Content 'src/LarryPlayer.App/obj/project.assets.json' -Raw | ConvertFrom-Json -AsHashtable
    $vlcLibrary = @($assets.libraries.Keys | Where-Object { $_ -like 'VideoLAN.LibVLC.Windows/*' })
    if ($vlcLibrary.Count -ne 1) {
        throw 'Could not identify the pinned VideoLAN.LibVLC.Windows package.'
    }
    $sourcePackage = $null
    foreach ($folder in $assets.packageFolders.Keys) {
        $candidate = Join-Path $folder $assets.libraries[$vlcLibrary[0]].path
        if (Test-Path $candidate) { $sourcePackage = $candidate; break }
    }
    if (-not $sourcePackage) { throw 'The restored VLC package is not available for verification.' }
    $sourceDll = @(Get-ChildItem $sourcePackage -Recurse -File -Filter 'libvlc.dll' |
        Where-Object { $_.FullName -match '[\\/](win-x64|x64)[\\/]' })
    if ($sourceDll.Count -ne 1) { throw 'Could not find the x64 native payload in the VLC package.' }
    $sourceRoot = $sourceDll[0].Directory.FullName
    New-Item -ItemType Directory -Force $nativeDirectory | Out-Null
    Copy-Item (Join-Path $sourceRoot '*') $nativeDirectory -Recurse -Force
    foreach ($required in @('libvlc.dll', 'libvlccore.dll', 'plugins')) {
        if (-not (Test-Path (Join-Path $nativeDirectory $required))) {
            throw "The package is missing libvlc/win-x64/$required."
        }
    }
    $nativeManifest = foreach ($source in Get-ChildItem $sourceRoot -Recurse -File) {
        $relative = [IO.Path]::GetRelativePath($sourceRoot, $source.FullName)
        $destination = Join-Path $nativeDirectory $relative
        if (-not (Test-Path $destination) -or (Get-Item $destination).Length -ne $source.Length) {
            throw "VLC payload missing or truncated: $relative"
        }
        [ordered]@{ path = $relative.Replace('\', '/'); bytes = $source.Length }
    }
    $nativeManifest | ConvertTo-Json -Depth 4 | Set-Content "$evidence/native-vlc-manifest.json"

    foreach ($name in @('LICENSE', 'README.md', 'THIRD_PARTY_NOTICES.md')) {
        Copy-Item (Join-Path $repository $name) (Join-Path $publishDirectory $name)
    }
    $designDirectory = Join-Path $publishDirectory 'docs'
    New-Item -ItemType Directory -Force $designDirectory | Out-Null
    Copy-Item (Join-Path $repository 'docs/DESIGN.md') $designDirectory
    Copy-Item (Join-Path $repository 'licenses') (Join-Path $publishDirectory 'licenses') -Recurse
    $runtimeConfig = Get-Content $runtimeConfigs[0].FullName -Raw | ConvertFrom-Json
    $runtimeVersion = @($runtimeConfig.runtimeOptions.includedFrameworks |
        Where-Object name -EQ 'Microsoft.NETCore.App')[0].version
    $runtimePackage = $null
    foreach ($folder in $assets.packageFolders.Keys) {
        $candidate = Join-Path $folder "microsoft.netcore.app.runtime.win-x64/$runtimeVersion"
        if (Test-Path $candidate) { $runtimePackage = $candidate; break }
    }
    if (-not $runtimePackage) { throw "Could not find the published .NET runtime package ($runtimeVersion)." }
    $runtimeLicenseDirectory = Join-Path $publishDirectory 'licenses/dotnet-runtime'
    New-Item -ItemType Directory -Force $runtimeLicenseDirectory | Out-Null
    foreach ($pattern in @('^LICENSE(\..+)?$', '^THIRD-PARTY-NOTICES(\..+)?$')) {
        $notices = @(Get-ChildItem $runtimePackage -File | Where-Object { $_.Name -match $pattern })
        if ($notices.Count -eq 0) { throw "The .NET runtime package is missing its $pattern document." }
        $notices | Copy-Item -Destination $runtimeLicenseDirectory
    }
    $vlcNotices = @(Get-ChildItem $sourcePackage -File |
        Where-Object { $_.Name -match '^(COPYING|LICENSE|NOTICE|THIRD[-_]PARTY[-_]NOTICES)(\..+)?$' })
    if ($vlcNotices.Count -gt 0) {
        $vlcLicenseDirectory = Join-Path $publishDirectory 'licenses/vlc-package'
        New-Item -ItemType Directory -Force $vlcLicenseDirectory | Out-Null
        $vlcNotices | Copy-Item -Destination $vlcLicenseDirectory
    }
    $applicationVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo(
        (Join-Path $publishDirectory "$assemblyName.dll")
    )
    $launcherVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo(
        (Join-Path $publishDirectory "$assemblyName.exe")
    )
    $productVersion = $applicationVersion.ProductVersion
    $sourceCommit = if ($productVersion -match '\+([0-9a-f]{40})(?:\.|$)') { $Matches[1] } else { $null }
    if ($env:GITHUB_SHA -and $sourceCommit -cne $env:GITHUB_SHA) {
        throw "The application does not embed the checked-out workflow commit: $productVersion."
    }
    $archive = Join-Path $OutputDirectory "$packageName.zip"
    if (Test-Path $archive) { throw "Archive already exists: $archive" }
    [IO.Compression.ZipFile]::CreateFromDirectory(
        $publishDirectory, $archive, [IO.Compression.CompressionLevel]::Optimal, $true
    )
    $sha = (Get-FileHash $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    "$sha  $packageName.zip" | Set-Content "$archive.sha256"
    [ordered]@{
        version = $Version
        runtime = 'win-x64'
        selfContained = $true
        executable = "$assemblyName.exe"
        dotnetRuntimeVersion = $runtimeVersion
        nativeVlcPackage = $vlcLibrary[0]
        applicationProductVersion = $productVersion
        applicationProductName = $applicationVersion.ProductName
        applicationFileVersion = $applicationVersion.FileVersion
        launcherProductName = $launcherVersion.ProductName
        launcherDescription = $launcherVersion.FileDescription
        launcherFileVersion = $launcherVersion.FileVersion
        sourceCommit = $sourceCommit
        buildRunId = $env:GITHUB_RUN_ID
        nativeFileCount = @($nativeManifest).Count
        archive = "$packageName.zip"
        archiveBytes = (Get-Item $archive).Length
        sha256 = $sha
    } | ConvertTo-Json | Set-Content "$evidence/package.json"
    Write-Host "Created $archive with $(@($nativeManifest).Count) verified native VLC files."
} finally {
    Pop-Location
}
