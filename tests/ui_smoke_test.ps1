param(
    [string]$ScreenshotDir = "$PSScriptRoot\..\artifacts"
)

$ErrorActionPreference = "Stop"
New-Item -ItemType Directory -Force -Path $ScreenshotDir | Out-Null

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

Add-Type @"
using System;
using System.Runtime.InteropServices;

public static class Win32TestDriver {
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int X, int Y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, UIntPtr dwExtraInfo);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);

    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP   = 0x0004;

    public static void PressPeekHotkey() {
        // Ctrl+Alt+Space (VK_CONTROL=0x11, VK_MENU=0x12, VK_SPACE=0x20)
        keybd_event(0x11, 0, 0, UIntPtr.Zero);
        keybd_event(0x12, 0, 0, UIntPtr.Zero);
        keybd_event(0x20, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(40);
        keybd_event(0x20, 0, 2, UIntPtr.Zero);
        keybd_event(0x12, 0, 2, UIntPtr.Zero);
        keybd_event(0x11, 0, 2, UIntPtr.Zero);
    }

    [DllImport("user32.dll")] public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    public static void ClickAt(int x, int y) {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(80);
        mouse_event(MOUSEEVENTF_LEFTDOWN, x, y, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(40);
        mouse_event(MOUSEEVENTF_LEFTUP, x, y, 0, UIntPtr.Zero);
    }
}
"@

function Save-Screenshot([string]$Name) {
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
    $g.Dispose()
    $path = Join-Path $ScreenshotDir "$Name.png"
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Host "Saved screenshot: $path"
}

$exe = Join-Path $PSScriptRoot "..\src\DeskOrganizer\bin\x64\Debug\net9.0-windows10.0.22621.0\win-x64\DeskOrganizer.exe"
if (-not (Test-Path $exe)) {
    throw "DeskOrganizer.exe not found at $exe. Build first."
}

Stop-Process -Name DeskOrganizer -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 400

$proc = Start-Process -FilePath $exe -PassThru
Write-Host "Launched DeskOrganizer PID=$($proc.Id)"
Start-Sleep -Seconds 3

try {
    if ($proc.HasExited) {
        throw "DeskOrganizer exited prematurely with code $($proc.ExitCode)"
    }

    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)
    $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
    Write-Host "Found $($windows.Count) top-level window(s) for DeskOrganizer."

    if ($windows.Count -eq 0) {
        throw "No DeskOrganizer windows found via UI Automation."
    }

    $panelWin = $windows[0]
    $rect = $panelWin.Current.BoundingRectangle
    Write-Host "Panel bounds: X=$($rect.X), Y=$($rect.Y), W=$($rect.Width), H=$($rect.Height)"

    # Toggle Peek (Ctrl+Alt+Space) so panels come above other windows for visual + cursor testing
    [Win32TestDriver]::PressPeekHotkey()
    Start-Sleep -Milliseconds 500
    Save-Screenshot "01_initial_panel"

    # Find Customize Panel (gear) button by Name
    $gearCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, "Customize Panel")
    $gearBtn = $panelWin.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $gearCond)
    if ($null -ne $gearBtn) {
        $gr = $gearBtn.Current.BoundingRectangle
        $gx = [int]($gr.X + $gr.Width / 2)
        $gy = [int]($gr.Y + $gr.Height / 2)
        Write-Host "Clicking Customize Panel gear at ($gx, $gy)..."
        [Win32TestDriver]::ClickAt($gx, $gy)
        Start-Sleep -Milliseconds 800
        if ($proc.HasExited) { throw "Crashed after clicking gear icon!" }
        Save-Screenshot "02_gear_flyout_open"
        [System.Windows.Forms.SendKeys]::SendWait("{ESC}")
        Start-Sleep -Milliseconds 300
    } else {
        Write-Warning "Could not locate 'Customize Panel' button via UIA."
    }

    # Find Collapse / Expand button
    $collapseCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, "Collapse / Expand")
    $collapseBtn = $panelWin.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $collapseCond)
    if ($null -ne $collapseBtn) {
        $cr = $collapseBtn.Current.BoundingRectangle
        $cx = [int]($cr.X + $cr.Width / 2)
        $cy = [int]($cr.Y + $cr.Height / 2)
        Write-Host "Clicking Collapse / Expand at ($cx, $cy)..."
        [Win32TestDriver]::ClickAt($cx, $cy)
        Start-Sleep -Milliseconds 500
        $collapsedRect = $panelWin.Current.BoundingRectangle
        Write-Host "Collapsed height: $($collapsedRect.Height)"
        Save-Screenshot "03_collapsed_panel"

        # Click again to expand
        [Win32TestDriver]::ClickAt($cx, $cy)
        Start-Sleep -Milliseconds 500
        $expandedRect = $panelWin.Current.BoundingRectangle
        Write-Host "Re-expanded height: $($expandedRect.Height)"
        Save-Screenshot "04_reexpanded_panel"
    }

    Write-Host "UI Smoke Test PASSED!"
}
finally {
    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
}
