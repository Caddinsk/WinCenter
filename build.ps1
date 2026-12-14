# Build WinCenter.exe — Zero-dependency native C# WPF compiler (built into Windows 10/11)
$ErrorActionPreference = 'Stop'

$root   = $PSScriptRoot
$csc    = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpfDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
$dist   = Join-Path $root "dist"
$outExe = Join-Path $dist "WinCenter.exe"

if (-not (Test-Path $csc)) {
  throw ".NET Framework 4.8 C# compiler not found at $csc"
}

# Regenerate icon if missing
if (-not (Test-Path (Join-Path $root "assets\icon.ico"))) {
  & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "scripts\generate-icon.ps1")
}

New-Item -ItemType Directory -Force -Path $dist | Out-Null

# Close running instance before overwriting EXE
Get-Process -Name "WinCenter" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 300

$args = @(
  "/nologo",
  "/target:winexe",
  "/platform:x64",
  "/optimize+",
  "/utf8output",
  "/win32icon:`"$root\assets\icon.ico`"",
  "/resource:`"$root\src\MainWindow.xaml`",WinCenter.MainWindow.xaml",
  "/resource:`"$root\assets\icon.ico`",WinCenter.icon.ico",
  "/resource:`"$root\assets\logo.png`",WinCenter.logo.png",
  "/out:`"$outExe`"",
  "/r:`"$wpfDir\PresentationFramework.dll`"",
  "/r:`"$wpfDir\PresentationCore.dll`"",
  "/r:`"$wpfDir\WindowsBase.dll`"",
  "/r:System.Xaml.dll",
  "/r:System.Drawing.dll",
  "/r:System.Windows.Forms.dll",
  "/r:System.Xml.dll",
  "`"$root\src\AssemblyInfo.cs`"",
  "`"$root\src\NativeWin32.cs`"",
  "`"$root\src\SystemServices.cs`"",
  "`"$root\src\HeavyAppsDialog.cs`"",
  "`"$root\src\MainWindow.cs`"",
  "`"$root\src\Program.cs`""
)

Write-Host "Compilando WinCenter.exe..." -ForegroundColor Cyan
$proc = Start-Process -FilePath $csc -ArgumentList ($args -join " ") -NoNewWindow -Wait -PassThru
if ($proc.ExitCode -ne 0) {
  throw "Compilacao falhou com codigo $($proc.ExitCode)"
}

$sizeKB = [math]::Round((Get-Item $outExe).Length / 1KB, 1)
Write-Host "Build concluido com sucesso: $outExe ($sizeKB KB)" -ForegroundColor Green
