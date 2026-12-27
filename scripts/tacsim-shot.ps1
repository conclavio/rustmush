#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Launches the Windows TacSim 3D screenshot & panel-state collector (tools/tacsim-shot).
.EXAMPLE
    .\scripts\tacsim-shot.ps1
    .\scripts\tacsim-shot.ps1 --session tutorial-review --hotkey F4
    .\scripts\tacsim-shot.ps1 --once
    .\scripts\tacsim-shot.ps1 --inspect $HOME\Pictures\tacsim_shots\tutorial-review\001_port-watch-arrivals_welcome-tour.png --chunk tacsim.panels
#>
param(
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ForwardArgs
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $repoRoot 'tools\tacsim-shot\TacSimShot.csproj'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "dotnet SDK not found in PATH. Install .NET 10 SDK to build/run tacsim-shot."
}

$exe = Join-Path $repoRoot 'tools\tacsim-shot\bin\Release\net10.0-windows10.0.19041.0\tacsim-shot.exe'

# Build if executable is missing or any source file is newer than the compiled binary
$needsBuild = -not (Test-Path $exe)
if (-not $needsBuild) {
    $exeTime = (Get-Item $exe).LastWriteTimeUtc
    $newer = Get-ChildItem (Join-Path $repoRoot 'tools\tacsim-shot') -Recurse -File -Include *.cs,*.csproj |
        Where-Object { $_.FullName -notmatch '\\(bin|obj|tests)\\' -and $_.LastWriteTimeUtc -gt $exeTime } |
        Select-Object -First 1
    if ($newer) { $needsBuild = $true }
}

if ($needsBuild) {
    Write-Host "[tacsim-shot] Building Release binary..."
    dotnet build $proj -c Release --nologo -v minimal
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

& $exe @ForwardArgs
exit $LASTEXITCODE
