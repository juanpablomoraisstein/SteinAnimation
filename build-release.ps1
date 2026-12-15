<#
.SYNOPSIS
    Builds the release deliverables: a self-contained publish folder, a portable .zip, a per-user MSI
    and the single-file installer (SteinAnimation-Setup.exe).

.EXAMPLE
    .\build-release.ps1                       # win-x64
    .\build-release.ps1 -Runtime win-arm64    # ARM64 (cross-compiled; MSI included)

.NOTES
    Output goes to -OutputRoot (default: %TEMP%\stein-release). A short path is used on purpose:
    Windows Installer APIs do not support paths longer than MAX_PATH.
#>
[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',
    [string]$Version = '1.3.1',
    [string]$OutputRoot = (Join-Path $env:TEMP 'stein-release'),
    [switch]$SkipMsi
)

$ErrorActionPreference = 'Stop'
$repo = $PSScriptRoot
$platform = $Runtime.Substring(4)            # x64 | arm64
$publishDir = Join-Path $OutputRoot "publish\$Runtime"
$artifacts = Join-Path $OutputRoot 'artifacts'
$dist = Join-Path $OutputRoot 'dist'

if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $dist | Out-Null

Write-Host "==> Publishing $Runtime (self-contained, ReadyToRun)"
& dotnet publish (Join-Path $repo 'src\SteinAnimation.App') -c Release -r $Runtime -o $publishDir `
    "-p:ArtifactsPath=$artifacts" "-p:Version=$Version"
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

$zip = Join-Path $dist "SteinAnimation-$Version-$Runtime-portable.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $zip
Write-Host "    $zip"

if (-not $SkipMsi) {
    Write-Host "==> Building MSI ($platform)"
    $wixObj = Join-Path $OutputRoot "wix\obj\$platform\"
    $wixBin = Join-Path $OutputRoot "wix\bin\$platform\"
    & dotnet build (Join-Path $repo 'installer\SteinAnimation.Installer.wixproj') -c Release `
        "-p:Platform=$platform" "-p:ProductVersion=$Version" "-p:PublishDir=$publishDir\" `
        "-p:IntermediateOutputPath=$wixObj" "-p:OutputPath=$wixBin" "-p:BaseIntermediateOutputPath=$(Join-Path $OutputRoot 'wix\restore\')"
    if ($LASTEXITCODE -ne 0) { throw "MSI build failed ($LASTEXITCODE)" }
    Get-ChildItem $wixBin -Filter *.msi | Copy-Item -Destination $dist -Force

    Write-Host "==> Building setup ($platform)"
    $msi = Join-Path $dist "SteinAnimation-$Version-$platform.msi"
    $setupBin = Join-Path $OutputRoot "wix-setup\bin\$platform\"
    & dotnet build (Join-Path $repo 'installer\setup\SteinAnimation.Setup.wixproj') -c Release `
        "-p:Platform=$platform" "-p:ProductVersion=$Version" "-p:MsiPath=$msi" `
        "-p:IntermediateOutputPath=$(Join-Path $OutputRoot "wix-setup\obj\$platform\")" "-p:OutputPath=$setupBin" `
        "-p:BaseIntermediateOutputPath=$(Join-Path $OutputRoot 'wix-setup\restore\')"
    if ($LASTEXITCODE -ne 0) { throw "Setup build failed ($LASTEXITCODE)" }
    Get-ChildItem $setupBin -Filter *.exe | Copy-Item -Destination $dist -Force
}

Write-Host "==> SHA-256"
$setupName = if ($platform -eq 'x64') { 'SteinAnimation-Setup.exe' } else { "SteinAnimation-Setup-$platform.exe" }
$files = @(Get-ChildItem $dist -File | Where-Object {
    $_.Name -notlike 'SHA256SUMS*' -and ($_.Name -like "*$Version-$platform.msi" -or $_.Name -like "*$Version-$Runtime-*" -or $_.Name -eq $setupName)
})
$lines = foreach ($file in $files) {
    $hash = (Get-FileHash $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $($file.Name)"
}
$lines | Set-Content -Path (Join-Path $dist "SHA256SUMS-$Runtime.txt") -Encoding ascii
$lines
