# Builds Brightness and installs it for the current user (no admin needed):
#   %LOCALAPPDATA%\Programs\Brightness\Brightness.exe  +  Start menu shortcut "Brightness"
# Re-run any time to update; a taskbar pin keeps working because the path stays the same.
param([switch]$Desktop)

$ErrorActionPreference = 'Stop'
$installDir = Join-Path $env:LOCALAPPDATA 'Programs\Brightness'
$exe = Join-Path $installDir 'Brightness.exe'

Get-Process BrightnessChanger, Brightness -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -like "$installDir*" } | Stop-Process -Force

dotnet publish (Join-Path $PSScriptRoot 'BrightnessChanger.csproj') -c Release -r win-x64 --self-contained false `
    -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:AssemblyName=Brightness -p:DebugType=none -o $installDir -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

$shell = New-Object -ComObject WScript.Shell
function New-Shortcut($path) {
    $s = $shell.CreateShortcut($path)
    $s.TargetPath = $exe
    $s.WorkingDirectory = $installDir
    $s.IconLocation = "$exe,0"
    $s.Description = 'Adjust the brightness of every monitor'
    $s.Save()
}

New-Shortcut (Join-Path ([Environment]::GetFolderPath('Programs')) 'Brightness.lnk')
if ($Desktop) { New-Shortcut (Join-Path ([Environment]::GetFolderPath('Desktop')) 'Brightness.lnk') }

Write-Host "Installed to $exe"
Write-Host "Pin it: open Start, search 'Brightness', right-click > Pin to taskbar."
