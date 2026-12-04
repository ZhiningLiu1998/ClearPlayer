param(
    [Parameter(Mandatory = $true)][string]$Directory,
    [Parameter(Mandatory = $true)][ValidateSet('NoPlayer','NoZip')][string]$Application,
    [Parameter(Mandatory = $true)][string]$Version
)
$ErrorActionPreference = 'Stop'
# Preview builds are downloadable, but the updater offers stable releases only.
if ($Version -notmatch '^\d+\.\d+\.\d+([-.][A-Za-z0-9.]+)?$') { throw 'Invalid package version.' }
$Directory = [IO.Path]::GetFullPath($Directory)
$manifest = Join-Path $Directory 'no-update.json'
$files = @(Get-ChildItem -LiteralPath $Directory -Recurse -File |
    Where-Object FullName -NE $manifest | Sort-Object FullName | ForEach-Object {
        [ordered]@{
            path = [IO.Path]::GetRelativePath($Directory, $_.FullName).Replace('\','/')
            bytes = $_.Length
            sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    })
foreach ($name in @("$Application.exe","$Application.dll","$Application.Core.dll",
    "$Application.deps.json","$Application.runtimeconfig.json",'coreclr.dll','hostfxr.dll','hostpolicy.dll')) {
    if ($name -notin $files.path) { throw "The update package is missing $name." }
}
[ordered]@{
    schema = 1
    application = $Application
    version = $Version
    runtime = 'win-x64'
    files = $files
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $manifest -Encoding utf8NoBOM
