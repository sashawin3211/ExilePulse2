using System.Windows;

namespace ExilePulse2.App.Views;

public readonly record struct OverlayDockedPlacement(
    double WindowLeftDips,
    double WindowTopDips,
    double VisibleCardLeftDips,
    double VisibleCardTopDips,
    double MaxWindowHeightDips,
    bool IsInventorySide);

public static class OverlayPositionCalculator
{
    /// <summary>
    /// Exact PoE 2 side-panel (Stash / Inventory) width-to-height ratio used by Exiled Exchange 2 (986px at 1600px height).
    /// </summary>
    public const double PoeSidePanelHeightRatio = 986.0 / 1600.0;

    public const double CardWidthUnscaled = 496.0;
    public const double ShadowMarginXUnscaled = 16.0;
    public const double ShadowMarginTopUnscaled = 6.0;
    public const double ShadowMarginBottomUnscaled = 18.0;

    public static OverlayDockedPlacement ComputeDockedTopPosition(
        Rect viewportDips,
        Rect workAreaDips,
        double cursorDipX,
        double uiScale)
    {
        var scale = Math.Clamp(uiScale, 1.0, 2.5);
        var cardWidthDips = CardWidthUnscaled * scale;
        var shadowLeftDips = ShadowMarginXUnscaled * scale;
        var shadowTopDips = ShadowMarginTopUnscaled * scale;

        var poePanelWidth = viewportDips.Height * PoeSidePanelHeightRatio;
        var isInventorySide = cursorDipX > (viewportDips.Left + viewportDips.Width * 0.5);

        // Exiled Exchange 2 rule:
        // - Cursor on left half (Stash / Vendor / Expedition): dock flush to the right of the left Stash panel.
        // - Cursor on right half (Inventory): dock flush to the left of the right Inventory panel.
        var desiredVisibleLeft = isInventorySide
            ? (viewportDips.Right - poePanelWidth) - cardWidthDips
            : viewportDips.Left + poePanelWidth;

        var minVisibleLeft = workAreaDips.Left + 6.0;
        var maxVisibleLeft = Math.Max(minVisibleLeft, workAreaDips.Right - cardWidthDips - 6.0);
        var visibleCardLeft = Math.Clamp(desiredVisibleLeft, minVisibleLeft, maxVisibleLeft);

        var windowLeft = visibleCardLeft - shadowLeftDips;
        var windowTop = Math.Clamp(
            viewportDips.Top,
            workAreaDips.Top,
            Math.Max(workAreaDips.Top, workAreaDips.Bottom - 420.0));

        var visibleCardTop = windowTop + shadowTopDips;
        var maxWindowHeight = Math.Max(420.0, workAreaDips.Bottom - windowTop - 4.0);

        return new OverlayDockedPlacement(
            WindowLeftDips: windowLeft,
            WindowTopDips: windowTop,
            VisibleCardLeftDips: visibleCardLeft,
            VisibleCardTopDips: visibleCardTop,
            MaxWindowHeightDips: maxWindowHeight,
            IsInventorySide: isInventorySide);
    }
}
