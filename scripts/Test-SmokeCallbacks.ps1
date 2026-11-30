#Requires -Version 7.0
[CmdletBinding()]
param([string] $EvidenceDirectory = (Join-Path $PSScriptRoot '../artifacts/validation/smoke-callbacks'))
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
New-Item -ItemType Directory -Force $EvidenceDirectory | Out-Null

function Read-FunctionAst {
    param([string] $File, [string] $Name)
    $tokens = $null
    $errors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile($File, [ref] $tokens, [ref] $errors)
    if (@($errors).Count -gt 0) { throw "$File has syntax errors: $($errors | Out-String)" }
    $definition = $ast.Find({
        param($node)
        $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $Name
    }, $true)
    if ($null -eq $definition) { throw "Missing function $Name in $File." }
    return $definition
}

$wait = Read-FunctionAst (Join-Path $PSScriptRoot 'Test-WindowsSmoke.ps1') 'Wait-For'
. ([scriptblock]::Create($wait.Extent.Text))
$picker = Read-FunctionAst (Join-Path $PSScriptRoot 'Windows-SmokePicker.ps1') 'Open-NativeMediaPicker'
$initializer = $picker.Body.Find({
    param($node)
    $node -is [Management.Automation.Language.AssignmentStatementAst] -and
        $node.Right.Extent.Text -like '*[[]Windows.Automation.AndCondition]*'
}, $true)
$lookup = $picker.Body.Find({
    param($node)
    $node -is [Management.Automation.Language.CommandAst] -and $node.GetCommandName() -eq 'Wait-For'
}, $true)
if ($null -eq $initializer -or $null -eq $lookup) { throw 'The picker lookup callback could not be located.' }

if ($IsWindows) {
    Add-Type -AssemblyName UIAutomationTypes
} else {
    # Only the enum is needed to execute the unchanged callback on Linux.
    Add-Type 'namespace Windows.Automation { public enum TreeScope { Descendants = 4 } }'
}
$process = [pscustomobject]@{ HasExited = $false }
$window = [pscustomobject]@{
    Calls = 0
    DelayFirstMatch = $false
    Expected = [Version]'1.2.3.4'
    Match = [pscustomobject]@{ Current = [pscustomobject]@{ NativeWindowHandle = 123 } }
}
# A typed stand-in rejects a ScriptBlock where the lookup expects its selector.
# No native dialog or Windows input is simulated by this language-scope check.
$window | Add-Member -MemberType ScriptMethod -Name FindFirst -Value {
    param([object] $Scope, [Version] $Selector)
    if ($Selector -ne $this.Expected) { throw 'The callback received the wrong selector.' }
    $this.Calls++
    if ($this.DelayFirstMatch -and $this.Calls -eq 1) { return $null }
    return $this.Match
}
$report = [ordered]@{
    selectorVariable = $initializer.Left.VariablePath.UserPath
    callback = $lookup.Extent.Text
    cases = [Collections.Generic.List[object]]::new()
    passed = $false
    error = $null
}
try {
    foreach ($delayed in @($false, $true)) {
        $window.Calls = 0
        $window.DelayFirstMatch = $delayed
        Set-Variable -Name $report.selectorVariable -Value $window.Expected
        & ([scriptblock]::Create($lookup.Extent.Text))
        $expectedCalls = if ($delayed) { 2 } else { 1 }
        if ($window.Calls -ne $expectedCalls) { throw 'The callback did not poll the expected number of times.' }
        $report.cases.Add(@{ delayedMatch = $delayed; lookupCalls = $window.Calls; passed = $true })
    }
    $report.passed = $true
} catch {
    $report.error = $_.ToString()
    throw
} finally {
    $report | ConvertTo-Json -Depth 4 | Tee-Object -FilePath "$EvidenceDirectory/callback-scope.json" | Out-Host
}
