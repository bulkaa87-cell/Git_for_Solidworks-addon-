<#
For developers: registers a build of the add-in without the installer (users run Setup.exe instead).

  dev-register.ps1 -DllPath <file>   Register this SolidWorksGit.dll for all users. Windows asks for
                                     administrator rights one time (UAC). Default: ..\build\addin\SolidWorksGit.dll.
                                     SOLIDWORKS then shows "Git for SOLIDWORKS" in Tools > Add-Ins and loads it at start.
  dev-register.ps1 -Uninstall        Remove the registration (also asks for administrator rights).
  dev-register.ps1 -Scope User       Register only the COM class for this user, without administrator rights.
                                     SOLIDWORKS does NOT load such an add-in (it reads only HKEY_LOCAL_MACHINE).
SOLIDWORKS locks the DLL while it runs: copy a new build over the registered file only when SOLIDWORKS is closed.
#>
param(
    [ValidateSet('Machine', 'User')][string]$Scope = 'Machine',
    [switch]$Uninstall,
    [string]$DllPath = (Join-Path $PSScriptRoot '..\build\addin\SolidWorksGit.dll'),
    [switch]$Elevated
)
$ErrorActionPreference = 'Stop'
$Guid = '{48FA153D-FB2C-476A-9898-96FD32B377BA}'
$ProgId = 'SolidWorksGit.Addin'
$Title = 'Git for SOLIDWORKS'
$Description = 'Save versions of SOLIDWORKS files in Git with one click, and open any old version from a tree with pictures.'

if (-not [Environment]::Is64BitProcess) {
    # SOLIDWORKS is 64-bit. Run the 64-bit PowerShell so that the registry keys go to the 64-bit view.
    $ps = Join-Path $env:SystemRoot 'Sysnative\WindowsPowerShell\v1.0\powershell.exe'
    & $ps -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath @PSBoundParameters
    exit $LASTEXITCODE
}

function Test-Admin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    return ([Security.Principal.WindowsPrincipal]$id).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Set-Value([string]$key, [string]$name, $value, [string]$kind = 'String') {
    [Microsoft.Win32.Registry]::SetValue($key, $name, $value, [Microsoft.Win32.RegistryValueKind]$kind)
}

function Remove-Key([Microsoft.Win32.RegistryKey]$root, [string]$sub) {
    try { $root.DeleteSubKeyTree($sub, $false) } catch { }
}

function Register-Com([string]$classesRoot, [string]$dll) {
    $asmName = [Reflection.AssemblyName]::GetAssemblyName($dll)
    $codeBase = 'file:///' + $dll.Replace('\', '/')
    $clsid = "$classesRoot\CLSID\$Guid"
    Set-Value "$classesRoot\$ProgId" '' $ProgId
    Set-Value "$classesRoot\$ProgId\CLSID" '' $Guid
    Set-Value $clsid '' $ProgId
    Set-Value "$clsid\ProgId" '' $ProgId
    Set-Value "$clsid\Implemented Categories\{62C8FE65-4EBB-45E7-B440-6E39B2CDBF29}" '' ''
    foreach ($k in "$clsid\InprocServer32", "$clsid\InprocServer32\$($asmName.Version)") {
        if ($k -eq "$clsid\InprocServer32") {
            Set-Value $k '' 'mscoree.dll'
            Set-Value $k 'ThreadingModel' 'Both'
        }
        Set-Value $k 'Class' 'SolidWorksGit.Addin'
        Set-Value $k 'Assembly' $asmName.FullName
        Set-Value $k 'RuntimeVersion' 'v4.0.30319'
        Set-Value $k 'CodeBase' $codeBase
    }
}

$hklm = [Microsoft.Win32.Registry]::LocalMachine
$hkcu = [Microsoft.Win32.Registry]::CurrentUser

if ($Uninstall) {
    # The keys in HKCU need no administrator rights.
    Remove-Key $hkcu "Software\Classes\CLSID\$Guid"
    Remove-Key $hkcu "Software\Classes\$ProgId"
    Remove-Key $hkcu "Software\SolidWorks\AddInsStartup\$Guid"
    $machineKeys = $hklm.OpenSubKey("SOFTWARE\SolidWorks\Addins\$Guid") -or $hklm.OpenSubKey("SOFTWARE\Classes\CLSID\$Guid")
    if ($machineKeys) {
        if (-not (Test-Admin)) {
            Start-Process powershell.exe -Verb RunAs -Wait -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Uninstall -Elevated"
        }
        else {
            Remove-Key $hklm "SOFTWARE\SolidWorks\Addins\$Guid"
            Remove-Key $hklm "SOFTWARE\Classes\CLSID\$Guid"
            Remove-Key $hklm "SOFTWARE\Classes\$ProgId"
        }
    }
    if (-not $Elevated) { 'Git for SOLIDWORKS is removed. Restart SOLIDWORKS.' }
    exit 0
}

$dll = (Resolve-Path $DllPath).Path
if (-not (Test-Path (Join-Path (Split-Path $dll) 'icons\toolbar_20.png'))) {
    Write-Warning 'The icons folder is missing next to the DLL. Run build.ps1 first. The buttons will have no icons.'
}

if ($Scope -eq 'User') {
    Register-Com 'HKEY_CURRENT_USER\Software\Classes' $dll
    "Registered for this user (tests only): $dll"
    exit 0
}

if (-not $Elevated) {
    # Load the add-in at each start of SOLIDWORKS. This key is per user, so write it before the elevation.
    Set-Value "HKEY_CURRENT_USER\Software\SolidWorks\AddInsStartup\$Guid" '' 1 'DWord'
}
if (-not (Test-Admin)) {
    'Windows now asks for administrator rights. SOLIDWORKS reads its add-in list only from HKEY_LOCAL_MACHINE.'
    $p = Start-Process powershell.exe -Verb RunAs -Wait -PassThru -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -DllPath `"$dll`" -Elevated"
    if ($p.ExitCode -ne 0) { throw "The registration as administrator failed (exit code $($p.ExitCode))." }
}
else {
    Register-Com 'HKEY_LOCAL_MACHINE\SOFTWARE\Classes' $dll
    $addin = "HKEY_LOCAL_MACHINE\SOFTWARE\SolidWorks\Addins\$Guid"
    Set-Value $addin '' 0 'DWord'
    Set-Value $addin 'Title' $Title
    Set-Value $addin 'Description' $Description
}
if (-not $Elevated) {
    "Git for SOLIDWORKS is installed: $dll"
    'Restart SOLIDWORKS. Then open a part, an assembly or a drawing: the Git tab is in the CommandManager.'
}
