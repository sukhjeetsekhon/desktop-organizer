@echo off
setlocal
cd /d "%~dp0"

echo Building latest DeskOrganizer (WPF)...
dotnet build src\DeskOrganizer.Wpf\DeskOrganizer.Wpf.csproj -c Debug
if errorlevel 1 (
    echo Build failed.
    pause
    exit /b 1
)

echo Creating/updating Desktop shortcut...
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$exe = Join-Path (Get-Location) 'src\DeskOrganizer.Wpf\bin\Debug\net9.0-windows\DeskOrganizer.exe';" ^
  "$ico = Join-Path (Get-Location) 'src\DeskOrganizer.Wpf\bin\Debug\net9.0-windows\app.ico';" ^
  "$desktop = [Environment]::GetFolderPath('Desktop');" ^
  "$lnk = Join-Path $desktop 'DeskOrganizer.lnk';" ^
  "$ws = New-Object -ComObject WScript.Shell;" ^
  "$sc = $ws.CreateShortcut($lnk);" ^
  "$sc.TargetPath = $exe;" ^
  "$sc.WorkingDirectory = Split-Path $exe;" ^
  "if (Test-Path $ico) { $sc.IconLocation = $ico };" ^
  "$sc.Description = 'Launch DeskOrganizer (WPF)';" ^
  "$sc.Save();" ^
  "Write-Host ('Updated shortcut: ' + $lnk + ' -> ' + $exe)"

echo Done!
pause
