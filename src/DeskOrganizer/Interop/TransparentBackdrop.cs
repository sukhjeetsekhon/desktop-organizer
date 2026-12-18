using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace DeskOrganizer.Interop;

/// <summary>
/// True per-pixel transparent SystemBackdrop for WinUI 3.
/// Logs diagnostic HRESULTs to %AppData%\DeskOrganizer\transparency_diag.log.
/// </summary>
public sealed class TrueTransparentBackdrop : SystemBackdrop
{
    private Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController? _controller;

    public static void LogDiag(string message)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "DeskOrganizer");
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "transparency_diag.log"),
                $"[{DateTime.Now:HH:mm:ss.fff}] {message}\n");
        }
        catch { }
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        try
        {
            var config = GetDefaultSystemBackdropConfiguration(connectedTarget, xamlRoot)
                         ?? new Microsoft.UI.Composition.SystemBackdrops.SystemBackdropConfiguration();
            config.IsInputActive = true;
            config.Theme = Microsoft.UI.Composition.SystemBackdrops.SystemBackdropTheme.Dark;

            _controller = new Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController
            {
                Kind = Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicKind.Thin,
                TintColor = Microsoft.UI.Colors.Transparent,
                TintOpacity = 0f,
                LuminosityOpacity = 0f,
                FallbackColor = Microsoft.UI.Colors.Transparent
            };
            _controller.SetSystemBackdropConfiguration(config);
            _controller.AddSystemBackdropTarget(connectedTarget);
            LogDiag($"TrueTransparentBackdrop(ThinAcrylic) OnTargetConnected OK | IsSupported={Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController.IsSupported()}");
        }
        catch (Exception ex)
        {
            LogDiag($"TrueTransparentBackdrop.OnTargetConnected FAILED: {ex.GetType().Name}: {ex.Message}");
            throw;
        }
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        LogDiag("TrueTransparentBackdrop.OnTargetDisconnected");
        _controller?.Dispose();
        _controller = null;
    }
}
