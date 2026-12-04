Set-StrictMode -Version Latest

function Invoke-BackdropStateProbe {
    param(
        [string] $ApplicationDirectory,
        [string] $ApplicationName,
        [string] $EvidenceDirectory,
        [string] $ExpectedPackageCommit = '',
        $OriginalWindowEnvironment = $null,
        [switch] $ExpectOpaque
    )
    New-Item -ItemType Directory -Force -Path $EvidenceDirectory | Out-Null
    $probeDirectory = Join-Path ([IO.Path]::GetTempPath()) ("ClearBackdrop-state-" + [Guid]::NewGuid().ToString('N'))
    $process = $null
    $output = $null
    $errors = $null
    try {
        New-Item -ItemType Directory -Path $probeDirectory | Out-Null
        Copy-Item (Join-Path $ApplicationDirectory '*') $probeDirectory -Recurse
        $sdkLine = @(dotnet --list-sdks | Where-Object { $_ -match '^10\.' })[-1]
        if ($sdkLine -notmatch '^(\S+)\s+\[(.+)\]$') { throw 'The native state probe needs the .NET 10 SDK.' }
        $sdkDirectory = Join-Path $Matches[2] $Matches[1]
        $dotnetRoot = Split-Path (Split-Path $sdkDirectory -Parent) -Parent
        $referencePack = Get-ChildItem (Join-Path $dotnetRoot 'packs/Microsoft.NETCore.App.Ref') -Directory |
            Where-Object Name -Match '^10\.' | Sort-Object { [version]$_.Name } | Select-Object -Last 1
        if (!$referencePack) { throw 'The .NET 10 reference assemblies are missing.' }
        $assemblyPath = Join-Path $probeDirectory 'BackdropStateProbe.dll'
        $arguments = @('-nologo', '-target:exe', '-nullable:enable',
            "-out:`"$assemblyPath`"", "`"$(Join-Path $PSScriptRoot 'Backdrop-StateProbe.cs')`"")
        foreach ($assembly in Get-ChildItem (Join-Path $referencePack.FullName 'ref/net10.0/*.dll')) {
            $arguments += "-reference:`"$($assembly.FullName)`""
        }
        foreach ($assembly in Get-ChildItem (Join-Path $probeDirectory 'Avalonia*.dll')) {
            $arguments += "-reference:`"$($assembly.FullName)`""
        }
        $responseFile = Join-Path $probeDirectory 'compile.rsp'
        [IO.File]::WriteAllLines($responseFile, $arguments, [Text.UTF8Encoding]::new($false))
        $compileLog = & dotnet (Join-Path $sdkDirectory 'Roslyn/bincore/csc.dll') "@$responseFile" 2>&1
        $compileExit = $LASTEXITCODE
        $compileLog | Set-Content (Join-Path $EvidenceDirectory 'compile.log')
        if ($compileExit -ne 0) { throw "Native state probe compilation failed: $compileLog" }
        foreach ($extension in @('deps.json', 'runtimeconfig.json')) {
            Copy-Item (Join-Path $probeDirectory "$ApplicationName.$extension") `
                (Join-Path $probeDirectory "BackdropStateProbe.$extension")
        }

        $reportPath = Join-Path $EvidenceDirectory 'state.json'
        $start = New-Object Diagnostics.ProcessStartInfo
        $start.FileName = (Get-Command dotnet).Source
        $start.Arguments = "`"$assemblyPath`" `"$(Join-Path $probeDirectory "$ApplicationName.dll")`" `"$reportPath`""
        if ($OriginalWindowEnvironment) {
            $start.Arguments += " $($OriginalWindowEnvironment.x) $($OriginalWindowEnvironment.y)"
        }
        $start.WorkingDirectory = $probeDirectory
        $start.UseShellExecute = $false
        $start.CreateNoWindow = $true
        $start.RedirectStandardOutput = $true
        $start.RedirectStandardError = $true
        $probeTimer = [Diagnostics.Stopwatch]::StartNew()
        $process = [Diagnostics.Process]::Start($start)
        $output = $process.StandardOutput.ReadToEndAsync()
        $errors = $process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit(120000)) { throw 'The native state probe did not start, report and close within 120 seconds.' }
        if ($process.ExitCode -ne 0) { throw "The native state probe exited with code $($process.ExitCode)." }
        $state = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
        $state | Add-Member -NotePropertyName processExitCode -NotePropertyValue $process.ExitCode
        $state | Add-Member -NotePropertyName processSeconds -NotePropertyValue $probeTimer.Elapsed.TotalSeconds
        $state | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath $reportPath -Encoding utf8
        if ($ExpectedPackageCommit -and $state.applicationVersion -notlike "*$ExpectedPackageCommit*") {
            throw 'The native state probe loaded a different candidate commit.'
        }
        if (-not $state.windowVisible) { throw 'The production window was not visible during the native state check.' }
        if ($OriginalWindowEnvironment -and (
            $state.environment.machineName -ne $OriginalWindowEnvironment.machineName -or
            $state.environment.sessionId -ne $OriginalWindowEnvironment.sessionId -or
            $state.environment.monitorHandle -ne $OriginalWindowEnvironment.monitorHandle)) {
            throw 'The probe did not use the original exe machine, desktop session and monitor.'
        }
        if ($ExpectOpaque -and ($state.availability -ne 'Unsupported' -or $state.isActive -or
            $state.glassClass -or $state.requestsBlur -or $state.backgroundAlpha -ne 255 -or
            -not $state.strengthVisible -or $state.strengthEnabled)) {
            throw 'The production window still requests or advertises blur on an unsupported renderer.'
        }
        if ($state.strengthValue -ne $state.intensity -or $state.preferred -ne ($state.intensity -gt 0)) {
            throw 'The glass controls disagree with the saved preference.'
        }
        return $state
    } finally {
        if ($process) {
            if (!$process.HasExited) {
                $process.CloseMainWindow() | Out-Null
                if (!$process.WaitForExit(5000)) { $process.Kill(); $process.WaitForExit() }
            }
            if ($output) { $output.GetAwaiter().GetResult() | Set-Content (Join-Path $EvidenceDirectory 'stdout.log') }
            if ($errors) { $errors.GetAwaiter().GetResult() | Set-Content (Join-Path $EvidenceDirectory 'stderr.log') }
            $process.Dispose()
        }
        if (Test-Path -LiteralPath $probeDirectory) { Remove-Item -LiteralPath $probeDirectory -Recurse -Force }
    }
}
