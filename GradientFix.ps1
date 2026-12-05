# Runs GradientFix from its source code (no .exe needed).
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Add-Type -TypeDefinition (Get-Content -Raw (Join-Path $here 'GradientFix.cs')) `
    -ReferencedAssemblies System.Windows.Forms, System.Drawing, System.Management
[GradientFix.App]::StartupCommand = "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$here\GradientFix.ps1`""
[GradientFix.App]::Main()
