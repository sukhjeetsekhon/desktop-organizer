param(
    [string]$ScreenshotDir = "$PSScriptRoot\..\artifacts"
)

$ErrorActionPreference = "Stop"
New-Item -ItemType Directory -Force -Path $ScreenshotDir | Out-Null

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$cfgPath = "$env:APPDATA\DeskOrganizer\config.json"
$backupPath = "$cfgPath.trans_test_bak"
$exe = Join-Path $PSScriptRoot "..\src\DeskOrganizer.Wpf\bin\Debug\net9.0-windows\DeskOrganizer.exe"

if (-not (Test-Path $exe)) { throw "Build DeskOrganizer first: $exe" }

Stop-Process -Name DeskOrganizer -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 400

if (Test-Path $cfgPath) {
    Copy-Item $cfgPath $backupPath -Force
}

$tempEmptyDir = Join-Path $env:TEMP ("DeskOrgEmpty_" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $tempEmptyDir | Out-Null
Set-Content -Path (Join-Path $tempEmptyDir "SampleNote.txt") -Value "hello"

$testConfig = @{
    runOnStartup = $false
    portableMode = $false
    doubleClickDesktopToToggle = $false
    magneticSnapping = $false
    snapThreshold = 10
    activePageIndex = 0
    panelsHidden = $false
    panels = @(
        @{
            panelId = "transtest"
            title = "TransparencyTest"
            x = 120
            y = 120
            width = 420
            height = 320
            pageIndex = 0
            isLocked = $false
            isRolledUp = $false
            rollUpOnHover = $false
            bringToFront = $true
            keepForwardHistoryAtRoot = $false
            showFilePreview = $false
            subfolderNavMode = "NavigateInTab"
            activeTabIndex = 0
            tabs = @(
                @{
                    tabId = "tab1"
                    title = "Empty"
                    tabType = "FolderPortal"
                    folderPath = $tempEmptyDir
                    items = @()
                }
            )
            style = @{
                backdropMode = "Transparent"
                infillColor = "#1E1E24"
                infillOpacity = 0.0
                headerColor = "#141418"
                headerOpacity = 0.3
                titleColor = "#FFFFFF"
                titleAlignment = "Left"
                iconArrangement = "TopLeft"
                tabStripColor = "#000000"
                tabStripOpacity = 0.0
                activeTabColor = "#FFFFFF"
                tabTextColor = "#FFFFFF"
                borderColor = "#FFFF0000"
                borderThickness = 2.0
                cornerRadius = 12.0
                shadowEnabled = $false
                textOutlineEnabled = $true
                textOutlineColor = "#000000"
                textOutlineThickness = 1.0
                iconSize = 48.0
                labelColor = "#FFFFFF"
                fontSize = 12.0
            }
        }
    )
    presets = @()
} | ConvertTo-Json -Depth 10

Set-Content -Path $cfgPath -Value $testConfig -Encoding UTF8

# Create a bright magenta background window to verify true per-pixel transparency
$bgForm = New-Object System.Windows.Forms.Form
$bgForm.FormBorderStyle = "None"
$bgForm.BackColor = [System.Drawing.Color]::FromArgb(255, 255, 0, 255)
$bgForm.StartPosition = "Manual"
$bgForm.Location = New-Object System.Drawing.Point(80, 80)
$bgForm.Size = New-Object System.Drawing.Size(520, 420)
$bgForm.TopMost = $true
$bgForm.Show()
[System.Windows.Forms.Application]::DoEvents()

$proc = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 3

# Ensure DeskOrganizer sits directly above the magenta window
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class ZOrderTest {
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
}
"@
Add-Type -AssemblyName UIAutomationClient
$root = [System.Windows.Automation.AutomationElement]::RootElement
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)
$wins = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
foreach ($w in $wins) {
    $r = $w.Current.BoundingRectangle
    if ($r.Width -gt 200 -and $r.Height -gt 200) {
        [ZOrderTest]::SetWindowPos([IntPtr]$w.Current.NativeWindowHandle, [IntPtr](-1), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0010) | Out-Null
    }
}
Start-Sleep -Milliseconds 500

try {
    if ($proc.HasExited) { throw "DeskOrganizer crashed on Transparent launch! ExitCode=$($proc.ExitCode)" }

    $bmp = New-Object System.Drawing.Bitmap 600, 500
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen(80, 80, 0, 0, (New-Object System.Drawing.Size(520, 420)))
    $g.Dispose()

    $shotPath = Join-Path $ScreenshotDir "transparency_pixel_test.png"
    $bmp.Save($shotPath, [System.Drawing.Imaging.ImageFormat]::Png)

    # Sample the center of the panel body (x=210, y=200 inside screenshot => screen 290, 280)
    $px = $bmp.GetPixel(250, 220)
    $bmp.Dispose()

    Write-Host "Saved screenshot: $shotPath"
    Write-Host "Sampled panel center pixel: R=$($px.R), G=$($px.G), B=$($px.B)"

    if ($px.R -gt 200 -and $px.B -gt 200 -and $px.G -lt 60) {
        Write-Host "[PASS] True transparency verified! Magenta background shows straight through the panel."
    } else {
        Write-Warning "[FAIL] Expected magenta (R>200, G<60, B>200), got R=$($px.R), G=$($px.G), B=$($px.B)"
        exit 1
    }
}
finally {
    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
    $bgForm.Close()
    $bgForm.Dispose()
    Start-Sleep -Milliseconds 300
    if (Test-Path $backupPath) {
        Move-Item $backupPath $cfgPath -Force
    }
    if (Test-Path $tempEmptyDir) {
        Remove-Item $tempEmptyDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
