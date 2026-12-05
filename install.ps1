# Installs GradientFix for the current user:
#  - copies the app to %APPDATA%\GradientFix
#  - makes it start automatically when you sign in to Windows
#  - starts it now
# No administrator rights needed. Nothing is downloaded.

$ErrorActionPreference = 'Stop'
$src  = Split-Path -Parent $MyInvocation.MyCommand.Path
$dest = Join-Path $env:APPDATA 'GradientFix'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

# Stop a running copy so its files can be replaced.
Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" |
    Where-Object { $_.CommandLine -like '*GradientFix.ps1*' } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -ErrorAction SilentlyContinue }

New-Item -ItemType Directory -Force $dest | Out-Null
foreach ($f in 'GradientFix.cs', 'GradientFix.ps1', 'Start GradientFix.cmd') {
    Copy-Item (Join-Path $src $f) $dest -Force
    Unblock-File (Join-Path $dest $f) -ErrorAction SilentlyContinue
}

$launcher = Join-Path $dest 'GradientFix.ps1'
$cmd = "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$launcher`""
Set-ItemProperty $runKey -Name GradientFix -Value $cmd

Start-Process powershell.exe -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-WindowStyle', 'Hidden', '-File', "`"$launcher`""

Write-Host ""
Write-Host "GradientFix is installed and running." -ForegroundColor Green
Write-Host "Look for its icon in the tray near the clock (you may need to click the ^ arrow)."
Write-Host "It will start automatically each time you sign in. Ctrl+Alt+G turns it on/off."
