<#
Tests the installer without administrator rights (test mode). The registry keys go below
HKCU\Software\SolidWorksGitSetupTest, so the real registration of the add-in stays as it is.
Usage: InstallerTest.ps1 -Setup build\SolidWorksGit-Setup-1.4.0.exe -Work <folder>
#>
param([Parameter(Mandatory)][string]$Setup, [Parameter(Mandatory)][string]$Work)
$ErrorActionPreference = 'Stop'
$failures = 0
function Check([bool]$ok, [string]$what) {
    if ($ok) { "ok    $what" } else { "FAIL  $what"; $script:failures++ }
}
$guid = '{48FA153D-FB2C-476A-9898-96FD32B377BA}'
$root = 'HKCU:\Software\SolidWorksGitSetupTest'
$dir = Join-Path $Work ('installer-' + (Get-Date -Format 'HHmmss'))
$realClass = "Registry::HKEY_LOCAL_MACHINE\SOFTWARE\Classes\CLSID\$guid\InprocServer32"
$realBefore = (Get-ItemProperty $realClass -ErrorAction SilentlyContinue).CodeBase

$p = Start-Process $Setup -ArgumentList '/test', '/S', "/D=$dir" -Wait -PassThru
Check ($p.ExitCode -eq 0) "silent install in test mode: exit code $($p.ExitCode)"
foreach ($f in 'SolidWorksGit.dll', 'icons\toolbar_20.png', 'icons\main_128.png', 'Uninstall.exe', 'README.md', 'LICENSE') {
    Check (Test-Path (Join-Path $dir $f)) "file $f"
}
$cls = Get-ItemProperty "$root\Machine\SOFTWARE\Classes\CLSID\$guid\InprocServer32" -ErrorAction SilentlyContinue
Check ($cls -and $cls.CodeBase -eq ('file:///' + (Join-Path $dir 'SolidWorksGit.dll').Replace('\', '/'))) "COM CodeBase: $($cls.CodeBase)"
Check ($cls -and $cls.'(default)' -eq 'mscoree.dll' -and $cls.Class -eq 'SolidWorksGit.Addin') 'COM class values'
$add = Get-ItemProperty "$root\Machine\SOFTWARE\SolidWorks\Addins\$guid" -ErrorAction SilentlyContinue
Check ($add -and $add.Title -eq 'Git for SOLIDWORKS' -and $add.'(default)' -eq 1) 'SOLIDWORKS add-in key (load at start)'
$start = Get-ItemProperty "$root\User\Software\SolidWorks\AddInsStartup\$guid" -ErrorAction SilentlyContinue
Check ($start -and $start.'(default)' -eq 1) 'AddInsStartup for the user'
$un = Get-ItemProperty "$root\Machine\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\SolidWorksGit" -ErrorAction SilentlyContinue
Check ($un -and $un.DisplayName -eq 'Git for SOLIDWORKS' -and $un.InstallLocation -eq $dir -and $un.UninstallString -match 'Uninstall\.exe') 'Apps and Features entry'
Check (-not (Test-Path "HKCU:\Software\Classes\CLSID\$guid")) 'no COM class below HKCU (the real add-in is not changed)'
$realAfter = (Get-ItemProperty $realClass -ErrorAction SilentlyContinue).CodeBase
Check ($realAfter -eq $realBefore) "the real registration is the same: $realAfter"

# A second install over the first (an update) must also work.
$p = Start-Process $Setup -ArgumentList '/test', '/S', "/D=$dir", '/nostartup' -Wait -PassThru
Check ($p.ExitCode -eq 0) 'install again (update), without load at start'
Check ((Get-ItemProperty "$root\User\Software\SolidWorks\AddInsStartup\$guid").'(default)' -eq 0) 'the update writes /nostartup'

$p = Start-Process (Join-Path $dir 'Uninstall.exe') -ArgumentList '/uninstall', '/test', '/S' -Wait -PassThru
Check ($p.ExitCode -eq 0) "silent uninstall: exit code $($p.ExitCode)"
Start-Sleep -Seconds 4
Check (-not (Test-Path (Join-Path $dir 'SolidWorksGit.dll'))) 'the files are removed'
Check (-not (Test-Path $dir)) 'the folder is removed (Uninstall.exe deletes itself)'
Check (-not (Test-Path $root)) 'the test registry keys are removed'

$shot = Join-Path $Work 'setup-window.png'
$p = Start-Process $Setup -ArgumentList "/screenshot=$shot" -Wait -PassThru
Check ($p.ExitCode -eq 0 -and (Test-Path $shot)) "screenshot of the setup window: $shot"
Check (-not (Test-Path $root)) 'the setup window makes no test registry keys'
if ($failures -eq 0) { 'ALL PASSED' } else { "$failures FAILED" }
exit $failures
