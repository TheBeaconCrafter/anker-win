<#
Installs a published build for the current user, or removes it with -Uninstall. No admin rights needed.
    dotnet publish src/AnkerWin -c Release -r win-x64 -o artifacts/AnkerWin
    powershell -ExecutionPolicy Bypass -File tools/install.ps1
#>
param([switch]$Uninstall)
$ErrorActionPreference = 'Stop'

$target = Join-Path $env:LOCALAPPDATA 'Programs\AnkerWin'
$exe = Join-Path $target 'AnkerWin.exe'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'AnkerWin.lnk'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\AnkerWin'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

$source = Join-Path $PSScriptRoot '..\artifacts\AnkerWin'
if (-not $Uninstall -and -not (Test-Path (Join-Path $source 'AnkerWin.exe'))) {
    throw 'No published build found. Run dotnet publish first, see the top of this script.'
}

$running = Get-Process AnkerWin -ErrorAction SilentlyContinue
if ($running) {
    $running | Stop-Process -Force
    $running | Wait-Process -Timeout 10
}
# Windows can keep files locked for a moment after the app has closed.
for ($attempt = 1; Test-Path $target; $attempt++) {
    try { Remove-Item $target -Recurse -Force }
    catch {
        if ($attempt -ge 20) { throw }
        Start-Sleep -Milliseconds 500
    }
}

if ($Uninstall) {
    if (Test-Path $shortcut) { Remove-Item $shortcut }
    if (Test-Path $uninstallKey) { Remove-Item $uninstallKey }
    Remove-ItemProperty $runKey -Name AnkerWin -ErrorAction SilentlyContinue
    'AnkerWin was removed.'
    exit 0
}

Copy-Item $source $target -Recurse
Copy-Item $PSCommandPath (Join-Path $target 'install.ps1')

$link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
$link.TargetPath = $exe
$link.WorkingDirectory = $target
$link.Description = 'Control Soundcore headphones'
$link.Save()

New-Item $uninstallKey -Force | Out-Null
$sizeInKB = [int]((Get-ChildItem $target -Recurse -File | Measure-Object Length -Sum).Sum / 1KB)
@{
    DisplayName     = 'AnkerWin'
    DisplayVersion  = (Get-Item $exe).VersionInfo.FileVersion
    DisplayIcon     = $exe
    Publisher       = 'AnkerWin'
    InstallLocation = $target
    UninstallString = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$target\install.ps1`" -Uninstall"
}.GetEnumerator() | ForEach-Object { Set-ItemProperty $uninstallKey $_.Key $_.Value }
'EstimatedSize', 'NoModify', 'NoRepair' | ForEach-Object {
    Set-ItemProperty $uninstallKey $_ $(if ($_ -eq 'EstimatedSize') { $sizeInKB } else { 1 }) -Type DWord
}

Start-Process $exe
"AnkerWin is installed in $target"
