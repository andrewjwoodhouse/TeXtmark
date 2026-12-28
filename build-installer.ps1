<#
.SYNOPSIS
    Publishes TeXtmark as a self-contained single-file Windows x64 executable and builds the WiX v5 MSI installer.
#>
[CmdletBinding()]
param(
    [string]$Version = "1.0.0",
    [string]$Configuration = "Release"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = $PSScriptRoot
$publishDir = Join-Path $repoRoot "bin\$Configuration\net10.0-windows\publish\win-x64\"
$artifactsDir = Join-Path $repoRoot "artifacts\release"

Write-Host "==> 1/2 Publishing self-contained single-file TeXtmark.exe ($Version)..." -ForegroundColor Cyan
dotnet publish (Join-Path $repoRoot "ModE.csproj") `
    -c $Configuration `
    -p:PublishProfile=SingleFile-win-x64 `
    -p:Version=$Version `
    -p:FileVersion="$Version.0" `
    -p:AssemblyVersion="$Version.0"

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

$exePath = Join-Path $publishDir "TeXtmark.exe"
if (-not (Test-Path $exePath)) {
    throw "Expected published executable not found at $exePath"
}

Write-Host "==> 2/2 Building WiX v5 MSI installer..." -ForegroundColor Cyan
dotnet build (Join-Path $repoRoot "Installer\ModE.Installer.wixproj") `
    -c $Configuration `
    -p:PublishDir="$publishDir" `
    -p:AppVersion="$Version.0" `
    -p:OutputName="TeXtmark-$Version-win-x64"

if ($LASTEXITCODE -ne 0) {
    throw "WiX installer build failed with exit code $LASTEXITCODE"
}

$msiSource = Join-Path $repoRoot "Installer\bin\$Configuration\TeXtmark-$Version-win-x64.msi"
if (-not (Test-Path $msiSource)) {
    $msiSource = Get-ChildItem (Join-Path $repoRoot "Installer\bin") -Recurse -Filter "TeXtmark-$Version-win-x64.msi" |
        Select-Object -First 1 -ExpandProperty FullName
}

if (-not $msiSource -or -not (Test-Path $msiSource)) {
    throw "Built MSI installer was not found under Installer\bin"
}

New-Item -ItemType Directory -Force -Path $artifactsDir | Out-Null
$exeOut = Join-Path $artifactsDir "TeXtmark.exe"
$msiOut = Join-Path $artifactsDir "TeXtmark-$Version-win-x64.msi"

Copy-Item -Force $exePath $exeOut
Copy-Item -Force $msiSource $msiOut

$exeHash = (Get-FileHash $exeOut -Algorithm SHA256).Hash.ToLowerInvariant()
$msiHash = (Get-FileHash $msiOut -Algorithm SHA256).Hash.ToLowerInvariant()
$sumsPath = Join-Path $artifactsDir "SHA256SUMS.txt"
$sumsContent = "$exeHash  TeXtmark.exe`n$msiHash  TeXtmark-$Version-win-x64.msi`n"
[System.IO.File]::WriteAllText($sumsPath, $sumsContent, (New-Object System.Text.UTF8Encoding($false)))

$exeMb = [Math]::Round((Get-Item $exeOut).Length / 1MB, 2)
$msiMb = [Math]::Round((Get-Item $msiOut).Length / 1MB, 2)

Write-Host ""
Write-Host "Build complete!" -ForegroundColor Green
Write-Host "  Single EXE : $exeOut ($exeMb MB)"
Write-Host "  MSI Setup  : $msiOut ($msiMb MB)"
Write-Host "  Checksums  : $sumsPath"
