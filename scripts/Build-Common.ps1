Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

function Invoke-LoggedDotNet {
    param(
        [Parameter(Mandatory)][string] $LogPath,
        [Parameter(Mandatory)][string[]] $Arguments
    )
    $PSNativeCommandUseErrorActionPreference = $false
    $started = [DateTimeOffset]::UtcNow
    New-Item -ItemType Directory -Force (Split-Path $LogPath) | Out-Null
    & dotnet @Arguments 2>&1 | Tee-Object -FilePath $LogPath | Out-Host
    $code = $LASTEXITCODE
    [ordered]@{
        command = 'dotnet'
        arguments = $Arguments
        startedUtc = $started.ToString('o')
        finishedUtc = [DateTimeOffset]::UtcNow.ToString('o')
        exitCode = $code
    } | ConvertTo-Json -Depth 4 | Set-Content "$LogPath.json"
    if ($code -ne 0) {
        throw "dotnet $($Arguments[0]) failed with exit code $code. See $LogPath."
    }
}

function Write-BuildEnvironment {
    param(
        [Parameter(Mandatory)][string] $OutputDirectory,
        [switch] $RequireWindows,
        [switch] $RuntimeOnly
    )
    if ($RequireWindows -and -not $IsWindows) {
        throw 'This check requires Windows x64.'
    }
    if ([Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') {
        throw 'The Windows portable package must be verified from an x64 process.'
    }
    New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
    $sdk = $null
    if (!$RuntimeOnly) {
        $sdk = & dotnet --version
        if ($LASTEXITCODE -ne 0 -or $sdk -notmatch '^10\.') {
            throw "The repository requires a .NET 10 SDK. Found: $sdk"
        }
    }
    $freeMemory = $null
    if ($IsWindows) {
        $freeMemory = (Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory * 1KB
    } elseif (Test-Path '/proc/meminfo') {
        $line = Get-Content '/proc/meminfo' | Where-Object { $_ -match '^MemAvailable:' }
        $freeMemory = [long](($line -split '\s+')[1]) * 1KB
    }
    $freeDisk = [IO.DriveInfo]::new([IO.Path]::GetPathRoot((Resolve-Path $OutputDirectory).Path)).AvailableFreeSpace
    [ordered]@{
        capturedUtc = [DateTimeOffset]::UtcNow.ToString('o')
        os = [Runtime.InteropServices.RuntimeInformation]::OSDescription
        architecture = [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString()
        sdk = $sdk
        availableMemoryBytes = $freeMemory
        availableDiskBytes = $freeDisk
        estimatedAdditionalDiskBytes = 3GB
        estimatedPeakMemoryBytes = 2GB
    } | ConvertTo-Json | Tee-Object -FilePath (Join-Path $OutputDirectory 'environment.json') | Out-Host
    if ($freeDisk -lt 3GB) {
        throw 'Build and portable packaging need approximately 3 GiB of free disk space.'
    }
    while ($null -ne $freeMemory -and $freeMemory -lt 2GB) {
        Write-Host 'Waiting for 2 GiB of available memory before building.'
        Start-Sleep -Seconds 30
        if ($IsWindows) {
            $freeMemory = (Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory * 1KB
        } else {
            $line = Get-Content '/proc/meminfo' | Where-Object { $_ -match '^MemAvailable:' }
            $freeMemory = [long](($line -split '\s+')[1]) * 1KB
        }
    }
    if (!$RuntimeOnly) {
        Invoke-LoggedDotNet -LogPath (Join-Path $OutputDirectory 'dotnet-info.log') -Arguments @('--info')
    }
}
