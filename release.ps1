<#
Makes a release: builds everything, runs the offline and installer tests, and puts the files for the GitHub release into dist\:
  SolidWorksGit-Setup-<version>.exe     the installer
  GitForSolidWorks-<version>.zip        the add-in files (for a registration with tools\dev-register.ps1)
  SHA256SUMS.txt
Usage: release.ps1 [-SkipTests]
#>
param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$version = '1.4.0'
& (Join-Path $here 'build.ps1')
if (-not $?) { throw 'build failed' }
$build = Join-Path $here 'build'
if (-not $SkipTests) {
    $work = Join-Path $env:TEMP ('gfs-release-' + (Get-Date -Format 'yyyyMMddHHmmss'))
    New-Item -ItemType Directory -Force $work | Out-Null
    & (Join-Path $build 'tests\OfflineTests.exe') $work
    if ($LASTEXITCODE -ne 0) { throw "OfflineTests: $LASTEXITCODE failures" }
    & (Join-Path $here 'tests\InstallerTest.ps1') -Setup (Join-Path $build "SolidWorksGit-Setup-$version.exe") -Work $work
    if ($LASTEXITCODE -ne 0) { throw "InstallerTest: $LASTEXITCODE failures" }
}
$dist = Join-Path $here 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
Copy-Item (Join-Path $build "SolidWorksGit-Setup-$version.exe") $dist -Force
$zip = Join-Path $dist "GitForSolidWorks-$version.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $build 'addin'), $zip)
$sums = Get-ChildItem $dist -File | Where-Object { $_.Name -ne 'SHA256SUMS.txt' -and $_.Name -like "*-$version.*" } | ForEach-Object {
    (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $_.Name
}
Set-Content -Path (Join-Path $dist 'SHA256SUMS.txt') -Value $sums -Encoding ascii
Get-ChildItem $dist | Select-Object Name, Length
