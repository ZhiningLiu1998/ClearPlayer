param(
    [ValidateSet('NoPlayer', 'NoZip')][string]$Application = 'NoPlayer',
    [string]$OutputDirectory = (Join-Path $env:TEMP ('NoUpdateTests-' + [Guid]::NewGuid().ToString('N'))),
    [ValidateSet('success', 'tampered', 'unconfirmed', 'locked-file', 'folder-collision', 'cancel-ready')]
    [string[]]$Scenarios = @('success', 'tampered', 'unconfirmed', 'locked-file', 'folder-collision', 'cancel-ready')
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($OutputDirectory)
$helperSource = Join-Path (Split-Path $PSScriptRoot -Parent) "src\$Application.Core\Updates\ApplyUpdate.ps1"
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$checks = 0
$results = New-Object Collections.Generic.List[object]
[IO.Directory]::CreateDirectory($root) | Out-Null

function Assert([bool]$Condition, [string]$Message) {
    if (!$Condition) { throw $Message }
    $script:checks++
}
function Wait-For([scriptblock]$Condition, [string]$Message) {
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    while (!( & $Condition )) {
        if ([DateTime]::UtcNow -gt $deadline) { throw $Message }
        Start-Sleep -Milliseconds 50
    }
}
function Write-Json([string]$Path, $Value) {
    [IO.File]::WriteAllText($Path, ($Value | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
}
function Make-Package([string]$Directory, [string]$Version, [string]$Executable) {
    [IO.Directory]::CreateDirectory($Directory) | Out-Null
    Copy-Item -LiteralPath $Executable -Destination (Join-Path $Directory "$Application.exe")
    $files = @("$Application.exe")
    foreach ($name in @("$Application.dll", "$Application.Core.dll", "$Application.deps.json",
        "$Application.runtimeconfig.json", 'coreclr.dll', 'hostfxr.dll', 'hostpolicy.dll', 'data.bin')) {
        [IO.File]::WriteAllText((Join-Path $Directory $name), "$name $Version")
        $files += $name
    }
    if ($Version -eq '1.0.0') {
        [IO.File]::WriteAllText((Join-Path $Directory 'obsolete.txt'), 'owned by the old package')
        $files += 'obsolete.txt'
    }
    $manifest = @{
        schema = 1; application = $Application; version = $Version; runtime = 'win-x64'
        files = @($files | ForEach-Object {
            $path = Join-Path $Directory $_
            @{path = $_; bytes = (Get-Item -LiteralPath $path).Length
              sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()}
        })
    }
    Write-Json (Join-Path $Directory 'no-update.json') $manifest
}

foreach ($version in @('1.0.0', '1.1.0')) {
    $directory = Join-Path $root $version
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    $source = Join-Path $directory 'Fixture.cs'
    @"
using System;
using System.IO;
using System.Threading;
static class Fixture {
    static void Main(string[] args) {
        File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "started.txt"), "$version");
        if (args.Length == 1) {
            while (!File.Exists(args[0])) Thread.Sleep(30);
        }
    }
}
"@ | Set-Content -LiteralPath $source -Encoding UTF8
    & $compiler /nologo /target:winexe "/out:$directory\$Application.exe" $source
    if ($LASTEXITCODE -ne 0) { throw 'Could not compile the isolated app fixture.' }
}

foreach ($scenario in $Scenarios) {
    $case = Join-Path $root $scenario
    $target = Join-Path $case 'installed'
    $stage = Join-Path $case ([Guid]::NewGuid().ToString('N'))
    $package = Join-Path $stage 'package'
    $receipt = Join-Path $case 'result.json'
    $releaseParent = Join-Path $case 'exit-parent'
    $parent = $null
    $helper = $null
    $locked = $null
    $timing = [ordered]@{ started = [DateTime]::UtcNow.ToString('o') }
    try {
        Make-Package $target '1.0.0' (Join-Path $root "1.0.0\$Application.exe")
        Make-Package $package '1.1.0' (Join-Path $root "1.1.0\$Application.exe")
        [IO.File]::WriteAllText((Join-Path $target 'personal-note.txt'), 'keep user files')
        $oldHash = (Get-FileHash -LiteralPath (Join-Path $target "$Application.exe")).Hash
        $helperPath = Join-Path $stage 'ApplyUpdate.ps1'
        Copy-Item -LiteralPath $helperSource -Destination $helperPath
        $parent = Start-Process -FilePath (Join-Path $target "$Application.exe") `
            -ArgumentList ('"' + $releaseParent + '"') -PassThru
        Wait-For { Test-Path -LiteralPath (Join-Path $target 'started.txt') } 'The app fixture did not start.'
        Write-Json (Join-Path $stage 'plan.json') @{
            application = $Application; target = $target; package = $package; version = '1.1.0'
            parentId = $parent.Id; parentStartTicks = $parent.StartTime.ToUniversalTime().Ticks; receipt = $receipt
        }
        if ($scenario -eq 'tampered') {
            [IO.File]::WriteAllText((Join-Path $package 'data.bin'), 'changed after verification')
        }
        if ($scenario -eq 'locked-file') {
            $locked = [IO.File]::Open((Join-Path $target 'data.bin'), 'Open', 'ReadWrite', 'None')
        }
        if ($scenario -eq 'folder-collision') {
            Remove-Item -LiteralPath (Join-Path $target 'data.bin')
            [IO.Directory]::CreateDirectory((Join-Path $target 'data.bin')) | Out-Null
        }
        $helper = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -PassThru `
            -ArgumentList @('-NoLogo', '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass',
                '-File', ('"' + $helperPath + '"'), '-Plan', ('"' + (Join-Path $stage 'plan.json') + '"')) `
            -RedirectStandardOutput (Join-Path $case 'helper.stdout') `
            -RedirectStandardError (Join-Path $case 'helper.stderr')
        # Windows PowerShell 5.1 needs a retained handle to report redirected process exit codes.
        $null = $helper.Handle
        $timing.helperStarted = [DateTime]::UtcNow.ToString('o')
        if ($scenario -eq 'tampered') {
            Assert ($helper.WaitForExit(60000)) 'A corrupt package was not rejected.'
            Assert (!(Test-Path -LiteralPath (Join-Path $stage 'ready'))) 'Corrupt package became ready.'
            Assert (!$parent.HasExited) 'Rejecting a corrupt package must keep the app running.'
        } else {
            Wait-For { (Test-Path -LiteralPath (Join-Path $stage 'ready')) -or $helper.HasExited } 'The helper did not become ready.'
            $timing.ready = [DateTime]::UtcNow.ToString('o')
            Assert (!$helper.HasExited) 'The helper exited before becoming ready.'
            Assert ((Get-FileHash -LiteralPath (Join-Path $target "$Application.exe")).Hash -eq $oldHash) `
                'Readiness must not modify the running app.'
            if ($scenario -eq 'cancel-ready') {
                $helper.Kill()
                Assert ($helper.WaitForExit(60000)) 'The task-owned helper did not stop.'
                Assert (!$parent.HasExited) 'Canceling readiness must keep the app running.'
            } else {
                Remove-Item -LiteralPath (Join-Path $target 'started.txt')
                if ($scenario -ne 'unconfirmed') {
                    [IO.File]::WriteAllText((Join-Path $stage 'commit'), 'confirmed')
                }
                [IO.File]::WriteAllText($releaseParent, 'exit')
                Assert ($parent.WaitForExit(60000)) 'The app fixture did not exit normally.'
                Assert ($helper.WaitForExit(60000)) 'The installer did not finish.'
            }
        }
        if ($locked) { $locked.Dispose() }
        $locked = $null
        if ($scenario -eq 'success') {
            Assert ($helper.ExitCode -eq 0) 'The update failed.'
            Wait-For { (Test-Path -LiteralPath (Join-Path $target 'started.txt')) -and
                [IO.File]::ReadAllText((Join-Path $target 'started.txt')) -eq '1.1.0' } 'The new app did not restart.'
            Assert (!(Test-Path -LiteralPath (Join-Path $target 'obsolete.txt'))) 'Obsolete package-owned file was retained.'
            Assert ([IO.File]::ReadAllText((Join-Path $target 'data.bin')) -eq 'data.bin 1.1.0') 'The new payload was not installed.'
            Assert ((Get-Content -LiteralPath $receipt -Raw | ConvertFrom-Json).success) 'The success receipt is missing.'
        } else {
            Assert ((Get-FileHash -LiteralPath (Join-Path $target "$Application.exe")).Hash -eq $oldHash) `
                'Failure changed the installed app instead of restoring it.'
            Assert (Test-Path -LiteralPath (Join-Path $target 'obsolete.txt')) 'Failure removed an old package-owned file.'
            if ($scenario -notin @('cancel-ready', 'tampered')) {
                Wait-For { (Test-Path -LiteralPath (Join-Path $target 'started.txt')) -and
                    [IO.File]::ReadAllText((Join-Path $target 'started.txt')) -eq '1.0.0' } 'The old app did not restart.'
            }
            if ($scenario -ne 'cancel-ready') {
                Assert ($helper.ExitCode -ne 0) 'A rejected update reported success.'
                Assert (!(Get-Content -LiteralPath $receipt -Raw | ConvertFrom-Json).success) 'Failure receipt reported success.'
            }
        }
        Assert ([IO.File]::ReadAllText((Join-Path $target 'personal-note.txt')) -eq 'keep user files') 'The updater changed a user file.'
        Assert (@(Get-ChildItem -LiteralPath $target -Filter '.no-update-*' -Force).Count -eq 0) 'A completed transaction left a backup directory.'
        $results.Add(@{scenario = $scenario; passed = $true; timing = $timing; helperExit = $helper.ExitCode})
    } catch {
        $results.Add(@{scenario = $scenario; passed = $false; error = $_.Exception.Message; timing = $timing})
        Write-Host "$scenario failed: $($_.Exception.Message)"
    } finally {
        $timing.finished = [DateTime]::UtcNow.ToString('o')
        if ($locked) { $locked.Dispose() }
        if ($parent -and !$parent.HasExited) {
            [IO.File]::WriteAllText($releaseParent, 'exit')
            if (!$parent.WaitForExit(60000)) { $parent.Kill(); $parent.WaitForExit() }
        }
        if ($helper -and !$helper.HasExited) { $helper.Kill(); $helper.WaitForExit() }
        if ($parent) { $parent.Dispose() }
        if ($helper) { $helper.Dispose() }
    }
}
Write-Json (Join-Path $root 'results.json') @{application = $Application; checks = $checks; cases = @($results.ToArray())}
$failed = @($results | Where-Object { !$_.passed }).Count
Write-Host "$checks checks; $failed failed scenarios."
if ($failed) { exit 1 }
