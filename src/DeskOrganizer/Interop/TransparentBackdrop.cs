using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace DeskOrganizer.Interop;

/// <summary>
/// Ultra-clear thin glass SystemBackdrop with zero tint/luminosity opacity,
/// used for translucent Transparent mode when InfillOpacity > 0.
/// </summary>
public sealed class ThinClearBackdrop : SystemBackdrop
{
    private DesktopAcrylicController? _controller;
    private SystemBackdropConfiguration? _config;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        _config = GetDefaultSystemBackdropConfiguration(connectedTarget, xamlRoot)
                  ?? new SystemBackdropConfiguration { IsInputActive = true };
        _config.IsInputActive = true;

        _controller = new DesktopAcrylicController
        {
            Kind = DesktopAcrylicKind.Thin,
            TintColor = Colors.Transparent,
            TintOpacity = 0f,
            LuminosityOpacity = 0f,
            FallbackColor = Colors.Transparent
        };
        _controller.SetSystemBackdropConfiguration(_config);
        _controller.AddSystemBackdropTarget(connectedTarget);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        _controller?.Dispose();
        _controller = null;
        _config = null;
    }
}
