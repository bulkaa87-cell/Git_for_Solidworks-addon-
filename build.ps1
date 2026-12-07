<#
Builds SOLIDWORKS Git with the C# 5 compiler of .NET Framework 4 (csc.exe, part of Windows).

  build.ps1                      the add-in, the icons, the tests and the installer
  build.ps1 -Core                only the parts without SOLIDWORKS: the core library test (for CI)
  build.ps1 -SolidWorksApi <dir> the folder with SolidWorks.Interop.sldworks.dll
                                 (default: $env:SOLIDWORKS_API, then the SOLIDWORKS installation in the registry)

Output (build\):
  addin\      SolidWorksGit.dll, icons\, README.md, LICENSE, CHANGELOG.md  (the files that the installer copies)
  tests\      OfflineTests.exe, LiveTest.exe
  tools\      MakeIcons.exe
  SolidWorksGit-Setup-<version>.exe
The SOLIDWORKS interop types go into the DLL (/link), so the add-in needs no interop DLL at run time.
#>
param(
    [switch]$Core,
    [string]$SolidWorksApi = $env:SOLIDWORKS_API,
    [string]$Out = (Join-Path $PSScriptRoot 'build')
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$version = '1.4.4'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }

function Find-SolidWorksApi {
    foreach ($root in 'HKLM:\SOFTWARE\SolidWorks', 'HKLM:\SOFTWARE\WOW6432Node\SolidWorks') {
        if (-not (Test-Path $root)) { continue }
        $keys = Get-ChildItem $root -ErrorAction SilentlyContinue | Where-Object { $_.PSChildName -match '^SOLIDWORKS \d{4}$' } | Sort-Object PSChildName -Descending
        foreach ($k in $keys) {
            $setup = Join-Path $k.PSPath 'Setup'
            $folder = (Get-ItemProperty $setup -ErrorAction SilentlyContinue).'SolidWorks Folder'
            if ($folder) {
                $api = Join-Path $folder 'api\redist'
                if (Test-Path (Join-Path $api 'SolidWorks.Interop.sldworks.dll')) { return $api }
            }
        }
    }
    return $null
}

function Invoke-Csc([string[]]$arguments, [string]$what) {
    & $csc /nologo /optimize+ /warn:4 @arguments
    if ($LASTEXITCODE) { throw "compile failed: $what" }
}

$addin = Join-Path $Out 'addin'
$tests = Join-Path $Out 'tests'
$tools = Join-Path $Out 'tools'
New-Item -ItemType Directory -Force $addin, $tests, $tools | Out-Null

$coreSrc = @(Get-ChildItem (Join-Path $here 'src\Core\*.cs'), (Join-Path $here 'src\Ui\*.cs') | ForEach-Object { $_.FullName })
$swSrc = @(Get-ChildItem (Join-Path $here 'src\SolidWorks\*.cs') | ForEach-Object { $_.FullName })
$refs = @('/r:System.Windows.Forms.dll', '/r:System.Drawing.dll')

# Icons
Invoke-Csc @("/out:$tools\MakeIcons.exe", '/r:System.Drawing.dll', (Join-Path $here 'tools\MakeIcons.cs')) 'MakeIcons.exe'
& "$tools\MakeIcons.exe" (Join-Path $addin 'icons') (Join-Path $tools 'app.ico') | Out-Null

# Tests without SOLIDWORKS
Invoke-Csc (@('/platform:x64', "/out:$tests\OfflineTests.exe") + $refs + $coreSrc + (Join-Path $here 'tests\OfflineTests.cs')) 'OfflineTests.exe'

if ($Core) {
    "built (core): $tests\OfflineTests.exe"
    return
}

if (-not $SolidWorksApi) { $SolidWorksApi = Find-SolidWorksApi }
if (-not $SolidWorksApi -or -not (Test-Path (Join-Path $SolidWorksApi 'SolidWorks.Interop.sldworks.dll'))) {
    throw 'The SOLIDWORKS API is not found. Use -SolidWorksApi <folder with SolidWorks.Interop.sldworks.dll>, or build.ps1 -Core.'
}
$links = @('sldworks', 'swconst', 'swpublished') | ForEach-Object { "/link:" + (Join-Path $SolidWorksApi "SolidWorks.Interop.$_.dll") }

$dll = Join-Path $addin 'SolidWorksGit.dll'
if (Test-Path $dll) {
    try { [IO.File]::Open($dll, 'Open', 'ReadWrite', 'None').Close() }
    catch { throw "$dll is in use (SOLIDWORKS has loaded it). Close SOLIDWORKS, then build again." }
}
Invoke-Csc (@('/target:library', "/out:$dll") + $links + $refs + $coreSrc + $swSrc) 'SolidWorksGit.dll'
Invoke-Csc (@('/platform:x64', "/out:$tests\LiveTest.exe") + $links + $refs + $coreSrc + $swSrc + (Join-Path $here 'tests\LiveTest.cs')) 'LiveTest.exe'
Invoke-Csc (@('/platform:x64', "/out:$tests\DocsDemo.exe") + $links + $refs + $coreSrc + $swSrc + (Join-Path $here 'tests\DocsDemo.cs')) 'DocsDemo.exe'
foreach ($f in 'README.md', 'LICENSE', 'CHANGELOG.md') {
    if (Test-Path (Join-Path $here $f)) { Copy-Item (Join-Path $here $f) $addin -Force }
}

# Installer: one exe with the add-in files inside.
$installerSrc = Join-Path $here 'installer\Setup.cs'
if (Test-Path $installerSrc) {
    $payload = Join-Path $Out 'payload.zip'
    if (Test-Path $payload) { Remove-Item $payload -Force }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($addin, $payload)
    $setup = Join-Path $Out "SolidWorksGit-Setup-$version.exe"
    $manifest = Join-Path $here 'installer\setup.manifest'
    $icon = Join-Path $tools 'app.ico'
    $setupArgs = @('/target:winexe', "/out:$setup", "/resource:$payload,payload.zip", "/win32manifest:$manifest",
                   '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll',
                   $installerSrc)
    if (Test-Path $icon) { $setupArgs = @("/win32icon:$icon") + $setupArgs }
    Invoke-Csc $setupArgs 'Setup.exe'
    Remove-Item $payload -Force
    "built: $setup"
}
"built: $dll, icons, tests (API: $SolidWorksApi)"
