<#
  Builds MacStyle and its installer.

    .\build.ps1                    # version from MacStyle.csproj
    .\build.ps1 -Version 1.2.0

  Output: dist\MacStyle-Setup-<version>.exe
  Requires: .NET 11 SDK, Inno Setup 6 (winget install JRSoftware.InnoSetup)
#>
param([string]$Version)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

if (-not $Version) {
    $Version = ([xml](Get-Content MacStyle\MacStyle.csproj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}
Write-Host "Building MacStyle $Version" -ForegroundColor Cyan

# Self-contained: users don't need to install the .NET runtime
Remove-Item publish -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish MacStyle\MacStyle.csproj -c Release -r win-x64 --self-contained true `
    -p:Version=$Version -p:DebugType=none -p:DebugSymbols=false -o publish
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

$iscc = @(
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source,
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 not found. Install it with: winget install JRSoftware.InnoSetup' }

& $iscc /Q "/DAppVersion=$Version" installer\MacStyle.iss
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed' }

Get-Item "dist\MacStyle-Setup-$Version.exe" | ForEach-Object {
    Write-Host ("Done: {0} ({1:N1} MB)" -f $_.FullName, ($_.Length / 1MB)) -ForegroundColor Green
}
