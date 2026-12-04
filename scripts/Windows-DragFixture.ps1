#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Send', 'Receive')][string] $Mode,
    [Parameter(Mandatory)][string] $EvidenceDirectory,
    [string] $MediaPath,
    [int] $Left = 20,
    [int] $Top = 20
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not $IsWindows -or [Threading.Thread]::CurrentThread.GetApartmentState() -ne 'STA') {
    throw 'Run this Windows OLE drag fixture with pwsh -STA.'
}
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
[Windows.Forms.Application]::SetUnhandledExceptionMode([Windows.Forms.UnhandledExceptionMode]::ThrowException)
$EvidenceDirectory = [IO.Path]::GetFullPath($EvidenceDirectory)
New-Item -ItemType Directory -Force $EvidenceDirectory | Out-Null
if ($Mode -eq 'Send') { $MediaPath = (Resolve-Path -LiteralPath $MediaPath).Path }
$result = [ordered]@{
    mode = $Mode
    startedUtc = [DateTimeOffset]::UtcNow.ToString('o')
    processId = $PID
    nativeDragStarted = $false
    dragEnterCount = 0
    dragOverCount = 0
    dropCount = 0
    effect = 'None'
    paths = @()
    error = $null
}

function Write-DragEvidence {
    param([string] $Name, [object] $Value)
    $path = Join-Path $EvidenceDirectory $Name
    [IO.File]::WriteAllText("$path.tmp", ($Value | ConvertTo-Json -Depth 5))
    [IO.File]::Move("$path.tmp", $path, $true)
}

$form = [Windows.Forms.Form]::new()
$form.Text = "NoPlayer OLE drag $Mode"
$form.StartPosition = [Windows.Forms.FormStartPosition]::Manual
$form.Location = [Drawing.Point]::new($Left, $Top)
$form.ClientSize = [Drawing.Size]::new(300, 120)
$form.FormBorderStyle = [Windows.Forms.FormBorderStyle]::FixedToolWindow
$form.TopMost = $true
$form.ShowInTaskbar = $false
$surface = [Windows.Forms.Label]::new()
$surface.Dock = [Windows.Forms.DockStyle]::Fill
$surface.TextAlign = [Drawing.ContentAlignment]::MiddleCenter
$surface.Text = if ($Mode -eq 'Send') { "Drag $([IO.Path]::GetFileName($MediaPath))" } else { 'Drop the generated test file here' }
$form.Controls.Add($surface)
$form.add_Shown({
    $point = $surface.PointToScreen([Drawing.Point]::new(
        [int]($surface.ClientSize.Width / 2), [int]($surface.ClientSize.Height / 2)
    ))
    Write-DragEvidence 'ready.json' ([ordered]@{
        mode = $Mode
        processId = $PID
        windowHandle = $form.Handle.ToInt64()
        centerX = $point.X
        centerY = $point.Y
        windowTitle = $form.Text
    })
    Write-DragEvidence 'events.json' $result
})

if ($Mode -eq 'Send') {
    $surface.add_MouseDown({
        param($sender, $event)
        if ($event.Button -ne [Windows.Forms.MouseButtons]::Left -or $result.nativeDragStarted) { return }
        try {
            $data = [Windows.Forms.DataObject]::new()
            $data.SetData([Windows.Forms.DataFormats]::FileDrop, [string[]]@($MediaPath))
            $result.nativeDragStarted = $true
            $result.paths = @($MediaPath)
            Write-DragEvidence 'events.json' $result
            [IO.File]::WriteAllText((Join-Path $EvidenceDirectory 'drag-started'), '')
            $result.effect = $surface.DoDragDrop($data, [Windows.Forms.DragDropEffects]::Copy).ToString()
        } catch {
            $result.error = $_.ToString()
        } finally {
            Write-DragEvidence 'result.json' $result
            $form.Close()
        }
    })
} else {
    $surface.AllowDrop = $true
    $surface.add_DragEnter({
        param($sender, $event)
        try {
            $result.dragEnterCount++
            $event.Effect = if ($event.Data.GetDataPresent([Windows.Forms.DataFormats]::FileDrop)) {
                [Windows.Forms.DragDropEffects]::Copy
            } else { [Windows.Forms.DragDropEffects]::None }
            Write-DragEvidence 'events.json' $result
        } catch {
            $result.error = $_.ToString()
            Write-DragEvidence 'result.json' $result
        }
    })
    $surface.add_DragOver({
        param($sender, $event)
        $result.dragOverCount++
        $event.Effect = [Windows.Forms.DragDropEffects]::Copy
        Write-DragEvidence 'events.json' $result
    })
    $surface.add_DragDrop({
        param($sender, $event)
        try {
            $result.paths = @($event.Data.GetData([Windows.Forms.DataFormats]::FileDrop))
            $result.dropCount++
            $event.Effect = [Windows.Forms.DragDropEffects]::Copy
            $result.effect = $event.Effect.ToString()
            $surface.Text = "Received: $([IO.Path]::GetFileName($result.paths[0]))"
        } catch {
            $result.error = $_.ToString()
        } finally {
            Write-DragEvidence 'result.json' $result
        }
    })
}

try {
    [Windows.Forms.Application]::Run($form)
} catch {
    $result.error = $_.ToString()
} finally {
    $result.finishedUtc = [DateTimeOffset]::UtcNow.ToString('o')
    Write-DragEvidence 'result.json' $result
    $form.Dispose()
    [IO.File]::WriteAllText((Join-Path $EvidenceDirectory 'finished'), '')
}
if ($result.effect -ne 'Copy' -or $null -ne $result.error) { exit 1 }
