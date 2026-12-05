# Removes GradientFix for the current user: stops it, removes it from startup,
# and deletes %APPDATA%\GradientFix (the app and its settings).

$dest = Join-Path $env:APPDATA 'GradientFix'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" |
    Where-Object { $_.CommandLine -like '*GradientFix.ps1*' } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -ErrorAction SilentlyContinue }

Remove-ItemProperty $runKey -Name GradientFix -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500
if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }

Write-Host ""
Write-Host "GradientFix has been removed." -ForegroundColor Green
