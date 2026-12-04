param([Parameter(Mandatory = $true)][string]$Plan)
$ErrorActionPreference = 'Stop'
$success = $false
$parentExited = $false
$rollbackFailed = $false
$restarted = $false
$message = ''
$changed = New-Object 'Collections.Generic.List[string]'
$backupNames = New-Object 'Collections.Generic.List[string]'
$transaction = $null
$stage = [IO.Path]::GetFullPath($PSScriptRoot)
$configuration = $null

function Assert-RelativePath([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path) -or $Path.Contains('\') -or $Path.Length -gt 32000) {
        throw 'The package contains an unsafe path.'
    }
    foreach ($part in $Path.Split('/')) {
        if (!$part -or $part -eq '.' -or $part -eq '..' -or $part -match '[<>:"|?*\x00-\x1f]' -or
            $part.EndsWith('.') -or $part.EndsWith(' ') -or
            $part -match '^(CON|PRN|AUX|NUL|COM[1-9\u00b9\u00b2\u00b3]|LPT[1-9\u00b9\u00b2\u00b3]|CONIN\$|CONOUT\$|CLOCK\$)(\.|$)' -or
            $part.StartsWith('.no-update-', [StringComparison]::OrdinalIgnoreCase)) {
            throw 'The package contains an unsafe path.'
        }
    }
}
function Assert-NoLinks([string]$Path) {
    for ($current = [IO.Path]::GetFullPath($Path); $current; $current = [IO.Path]::GetDirectoryName($current)) {
        if ((Test-Path -LiteralPath $current) -and
            ((Get-Item -LiteralPath $current -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Updating through a symbolic link is not supported.'
        }
    }
}
function Ensure-Parent([string]$Path) {
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path)) | Out-Null
}

try {
    if ([IO.Path]::GetFullPath($Plan) -ne (Join-Path $stage 'plan.json') -or
        (Split-Path -Leaf $stage) -notmatch '^[a-f0-9]{32}$') { throw 'Invalid update staging folder.' }
    $configuration = [IO.File]::ReadAllText($Plan) | ConvertFrom-Json
    if ($configuration.application -notin @('NoPlayer','NoZip') -or
        $configuration.version -notmatch '^\d+\.\d+\.\d+$' -or
        [IO.Path]::GetFullPath($configuration.package) -ne (Join-Path $stage 'package')) {
        throw 'Invalid update plan.'
    }
    $target = [IO.Path]::GetFullPath($configuration.target).TrimEnd('\')
    Assert-NoLinks $target
    $parent = Get-Process -Id $configuration.parentId -ErrorAction Stop
    if ($parent.StartTime.ToUniversalTime().Ticks -ne $configuration.parentStartTicks -or
        $parent.Path -ne (Join-Path $target ($configuration.application + '.exe'))) {
        throw 'The application process changed. Retry the update.'
    }
    $manifestPath = Join-Path $configuration.package 'no-update.json'
    $manifest = [IO.File]::ReadAllText($manifestPath) | ConvertFrom-Json
    if ($manifest.schema -ne 1 -or $manifest.application -ne $configuration.application -or
        $manifest.version -ne $configuration.version -or $manifest.runtime -ne 'win-x64' -or
        !$manifest.files -or $manifest.files.Count -gt 100000) { throw 'Invalid update manifest.' }
    $names = New-Object 'Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($file in $manifest.files) {
        Assert-RelativePath $file.path
        if (!$names.Add($file.path)) { throw 'Duplicate update file.' }
        $source = Join-Path $configuration.package $file.path
        Assert-NoLinks $source
        if (!(Test-Path -LiteralPath $source -PathType Leaf) -or
            (Get-Item -LiteralPath $source).Length -ne $file.bytes -or
            (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ine $file.sha256) {
            throw "The prepared update changed: $($file.path)"
        }
    }
    foreach ($required in @('.exe','.dll','.Core.dll','.deps.json','.runtimeconfig.json')) {
        if (!$names.Contains($configuration.application + $required)) { throw 'The app runtime is incomplete.' }
    }
    foreach ($required in @('coreclr.dll','hostfxr.dll','hostpolicy.dll')) {
        if (!$names.Contains($required)) { throw 'The .NET runtime is incomplete.' }
    }
    [IO.File]::WriteAllText((Join-Path $stage 'ready'), [string]$PID)
    if (!$parent.WaitForExit(60000)) { throw 'The app did not exit. Retry the update when it is idle.' }
    $parentExited = $true
    if (!(Test-Path -LiteralPath (Join-Path $stage 'commit') -PathType Leaf)) {
        throw 'The app did not confirm this update. Its installed files were kept.'
    }
    # Replace only package-owned files. Other files in a portable app folder are retained.
    $transaction = Join-Path $target ('.no-update-' + [Guid]::NewGuid().ToString('N'))
    $next = Join-Path $transaction 'next'
    $backup = Join-Path $transaction 'backup'
    [IO.Directory]::CreateDirectory($next) | Out-Null
    [IO.Directory]::CreateDirectory($backup) | Out-Null
    foreach ($file in $manifest.files) {
        $destination = Join-Path $next $file.path
        Ensure-Parent $destination
        [IO.File]::Copy((Join-Path $configuration.package $file.path), $destination)
    }
    [IO.File]::Copy($manifestPath, (Join-Path $next 'no-update.json'))
    $names.Add('no-update.json') | Out-Null
    $oldManifestPath = Join-Path $target 'no-update.json'
    if (Test-Path -LiteralPath $oldManifestPath -PathType Leaf) {
        $oldManifest = [IO.File]::ReadAllText($oldManifestPath) | ConvertFrom-Json
        if ($oldManifest.schema -ne 1 -or $oldManifest.application -ne $configuration.application) {
            throw 'The installed file manifest does not belong to this app.'
        }
        foreach ($file in $oldManifest.files) {
            Assert-RelativePath $file.path
            $names.Add($file.path) | Out-Null
        }
    }
    foreach ($name in $names) {
        $destination = Join-Path $target $name
        Assert-NoLinks $destination
        if (Test-Path -LiteralPath $destination -PathType Container) {
            throw "A folder is using an app file name: $name"
        }
    }
    foreach ($name in $names) {
        $destination = Join-Path $target $name
        $saved = Join-Path $backup $name
        if (Test-Path -LiteralPath $destination -PathType Leaf) {
            Ensure-Parent $saved
            [IO.File]::Move($destination, $saved)
            $backupNames.Add($name)
        }
        $replacement = Join-Path $next $name
        if (Test-Path -LiteralPath $replacement -PathType Leaf) {
            Ensure-Parent $destination
            [IO.File]::Move($replacement, $destination)
            $changed.Add($name)
        }
    }
    Start-Process -FilePath (Join-Path $target ($configuration.application + '.exe')) -WorkingDirectory $target
    $restarted = $true
    $success = $true
    $message = 'Updated to ' + $configuration.version + '.'
} catch {
    $message = $_.Exception.Message
    if ($transaction) {
        foreach ($name in $changed) {
            try { [IO.File]::Delete((Join-Path $target $name)) }
            catch { $rollbackFailed = $true }
        }
        foreach ($name in $backupNames) {
            try {
                $destination = Join-Path $target $name
                Ensure-Parent $destination
                [IO.File]::Move((Join-Path $backup $name), $destination)
            } catch { $rollbackFailed = $true }
        }
    }
    if ($rollbackFailed) { $message += ' Original files were retained in ' + $backup + '.' }
} finally {
    if ($configuration) {
        try {
            Ensure-Parent $configuration.receipt
            $temporary = $configuration.receipt + '.tmp'
            $receipt = @{ success = $success; message = $message } | ConvertTo-Json -Compress
            [IO.File]::WriteAllText($temporary, $receipt, (New-Object Text.UTF8Encoding($false)))
            Move-Item -LiteralPath $temporary -Destination $configuration.receipt -Force
        } finally {
            if ($parentExited -and !$rollbackFailed) {
                try {
                    if (!$restarted) {
                        Start-Process -FilePath (Join-Path $target ($configuration.application + '.exe')) -WorkingDirectory $target
                    }
                } finally {
                    if ($transaction -and (Test-Path -LiteralPath $transaction)) {
                        Remove-Item -LiteralPath $transaction -Recurse -Force
                    }
                    Set-Location $target
                    Remove-Item -LiteralPath $stage -Recurse -Force
                }
            }
        }
    }
}
if (!$success) { exit 1 }
