# Build SingBoxGUI.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
# Usage: powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = "Stop"
$src = $PSScriptRoot
$out = Join-Path (Split-Path $src -Parent) "SingBoxGUI.exe"
$fx  = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$ico = Join-Path (Split-Path $src -Parent) "icons\app.ico"
$png = Join-Path (Split-Path $src -Parent) "icons\app.png"

$cscArgs = @(
    "/nologo", "/target:winexe", "/optimize+", "/codepage:65001", "/platform:anycpu",
    "/out:$out",
    "/lib:$fx\WPF",
    "/r:PresentationFramework.dll", "/r:PresentationCore.dll", "/r:WindowsBase.dll", "/r:System.Xaml.dll",
    "/r:System.dll", "/r:System.Core.dll", "/r:System.Net.Http.dll", "/r:System.Web.Extensions.dll",
    "/r:System.Windows.Forms.dll", "/r:System.Drawing.dll",
    "/resource:$src\MainWindow.xaml,MainWindow.xaml"
)
if (Test-Path $png) { $cscArgs += "/resource:$png,app.png" }
if (Test-Path $ico) { $cscArgs += "/win32icon:$ico" }
$cscArgs += "$src\Program.cs"

& "$fx\csc.exe" @cscArgs
if ($LASTEXITCODE -ne 0) { throw "build failed" }
Write-Host "OK -> $out"
