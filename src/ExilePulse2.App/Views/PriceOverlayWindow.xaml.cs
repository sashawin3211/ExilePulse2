using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ExilePulse2.App.Interop;
using ExilePulse2.App.ViewModels;
using ExilePulse2.Core.Models;
using ExilePulse2.Core.Parsing;

namespace ExilePulse2.App.Views;

public partial class PriceOverlayWindow : Window
{
    public OverlayViewModel ViewModel { get; }
    public Func<bool>? ShouldHoldOpenWhileCtrl { get; set; }

    private readonly DispatcherTimer _autoCloseTimer;
    private NativeOverlayHooks.POINT _triggerCursorPx;
    private bool _cursorLeftInitialZone;
    private DateTime _shownAtUtc;

    public PriceOverlayWindow(OverlayViewModel vm)
    {
        ViewModel = vm;
        DataContext = vm;
        InitializeComponent();

        _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _autoCloseTimer.Tick += AutoCloseTimer_Tick;

        SourceInitialized += (_, _) =>
        {
            NativeOverlayHooks.ApplyToolWindowStyle(this, noActivate: !ViewModel.IsPinned);
        };
    }

    public async Task ShowItemNearCursorAsync(ParsedPoe2Item item, bool forcePinned, NativeOverlayHooks.POINT cursorPx)
    {
        _triggerCursorPx = cursorPx;
        _cursorLeftInitialZone = false;
        _shownAtUtc = DateTime.UtcNow;

        if (!IsVisible)
        {
            // Dock at fixed top position (Exiled Exchange 2 style) BEFORE showing so there is zero frame flicker
            PositionDockedAtTop(cursorPx);
            Show();
        }
        else
        {
            PositionDockedAtTop(cursorPx);
        }

        NativeOverlayHooks.ApplyToolWindowStyle(this, noActivate: !forcePinned);
        if (forcePinned)
            Activate();

        _autoCloseTimer.Start();
        await ViewModel.LoadItemAsync(item, forcePinned);
        UpdateLayout();
        ClampIntoScreenDips();
    }

    public Task ShowRuneshapeNearCursorAsync(RuneshapeScanResult scan, bool forcePinned, NativeOverlayHooks.POINT cursorPx)
    {
        _triggerCursorPx = cursorPx;
        _cursorLeftInitialZone = false;
        _shownAtUtc = DateTime.UtcNow;

        if (!IsVisible)
        {
            PositionDockedAtTop(cursorPx);
            Show();
        }
        else
        {
            PositionDockedAtTop(cursorPx);
        }

        NativeOverlayHooks.ApplyToolWindowStyle(this, noActivate: !forcePinned);
        if (forcePinned)
            Activate();

        _autoCloseTimer.Start();
        ViewModel.LoadRuneshapeScan(scan, forcePinned);
        UpdateLayout();
        ClampIntoScreenDips();
        return Task.CompletedTask;
    }

    public void DismissOverlay()
    {
        _autoCloseTimer.Stop();
        ViewModel.CancelPendingWork();
        Hide();
    }

    private void PositionDockedAtTop(NativeOverlayHooks.POINT cursorPx)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(cursorPx.X, cursorPx.Y));
        var work = screen.WorkingArea;
        var workDips = new Rect(
            work.Left / scaleX,
            work.Top / scaleY,
            work.Width / scaleX,
            work.Height / scaleY);

        var viewportDips = workDips;
        if (NativeOverlayHooks.IsPoe2Foreground() &&
            NativeOverlayHooks.TryGetForegroundWindowBounds(out var fgPx) &&
            fgPx.Width >= 640 &&
            fgPx.Height >= 480)
        {
            var fgDips = new Rect(
                fgPx.Left / scaleX,
                fgPx.Top / scaleY,
                fgPx.Width / scaleX,
                fgPx.Height / scaleY);
            fgDips.Intersect(workDips);
            if (!fgDips.IsEmpty && fgDips.Width >= 400 && fgDips.Height >= 360)
                viewportDips = fgDips;
        }

        var cursorDipX = cursorPx.X / scaleX;
        var placement = OverlayPositionCalculator.ComputeDockedTopPosition(
            viewportDips,
            workDips,
            cursorDipX,
            ViewModel.UiScale);

        MaxHeight = placement.MaxWindowHeightDips;
        Left = placement.WindowLeftDips;
        Top = placement.WindowTopDips;
    }

    private void ClampIntoScreenDips()
    {
        if (!IsVisible)
            return;

        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        var centerPx = new System.Drawing.Point(
            (int)((Left + Math.Max(100, ActualWidth) * 0.5) * scaleX),
            (int)((Top + 40) * scaleY));
        var work = System.Windows.Forms.Screen.FromPoint(centerPx).WorkingArea;

        var workLeft = work.Left / scaleX;
        var workTop = work.Top / scaleY;
        var workRight = work.Right / scaleX;
        var workBottom = work.Bottom / scaleY;

        var clampedTop = Math.Clamp(Top, workTop, Math.Max(workTop, workBottom - 420.0));
        Top = clampedTop;
        MaxHeight = Math.Max(420.0, workBottom - Top - 4.0);

        var scale = Math.Clamp(ViewModel.UiScale, 1.0, 2.5);
        var shadowPadX = OverlayPositionCalculator.ShadowMarginXUnscaled * scale;
        if (ActualWidth > 80)
        {
            var visibleRight = Left + ActualWidth - shadowPadX;
            if (visibleRight > workRight - 6)
                Left = Math.Max(workLeft - shadowPadX + 6, workRight - ActualWidth + shadowPadX - 6);
        }
    }

    private void AutoCloseTimer_Tick(object? sender, EventArgs e)
    {
        if (!IsVisible || ViewModel.IsPinned)
            return;

        if (ShouldHoldOpenWhileCtrl?.Invoke() == true)
            return;

        if ((DateTime.UtcNow - _shownAtUtc).TotalMilliseconds < 320)
            return;

        var dpi = VisualTreeHelper.GetDpi(this);
        var sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        var scale = Math.Clamp(ViewModel.UiScale, 1.0, 2.5);

        var cur = NativeOverlayHooks.GetCursorScreenPosition();
        var dxTrig = cur.X - _triggerCursorPx.X;
        var dyTrig = cur.Y - _triggerCursorPx.Y;
        var distFromTrigger = Math.Sqrt(dxTrig * dxTrig + dyTrig * dyTrig);
        var closeThresholdPx = 42.0 * scale * sx;
        if (distFromTrigger > closeThresholdPx)
            _cursorLeftInitialZone = true;

        if (!_cursorLeftInitialZone)
            return;

        var winLeftPx = Left * sx;
        var winTopPx = Top * sy;
        var winRightPx = (Left + ActualWidth) * sx;
        var winBottomPx = (Top + ActualHeight) * sy;

        var marginPx = 75.0 * scale * sx;
        var insideWithMargin = cur.X >= winLeftPx - marginPx &&
                               cur.X <= winRightPx + marginPx &&
                               cur.Y >= winTopPx - marginPx &&
                               cur.Y <= winBottomPx + marginPx;

        if (!insideWithMargin)
            DismissOverlay();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            ViewModel.IsPinned = true;
            NativeOverlayHooks.ApplyToolWindowStyle(this, noActivate: false);
            Activate();
            DragMove();
        }
    }

    private void FilterInput_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        ViewModel.IsPinned = true;
        NativeOverlayHooks.ApplyToolWindowStyle(this, noActivate: false);
        Activate();
    }

    private void FilterInput_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBox tb && tb.DataContext is ModFilterItemVm vm)
        {
            vm.ClearInput(Equals(tb.Tag, "Min"));
            e.Handled = true;
        }
    }

    private void FilterInput_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBox tb && tb.DataContext is ModFilterItemVm vm)
        {
            var isMin = Equals(tb.Tag, "Min");
            var step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 5.0 : 1.0;
            var delta = e.Delta > 0 ? step : -step;
            vm.BumpBound(isMin, delta);
            e.Handled = true;
        }
    }

    private void FilterChipInput_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        ViewModel.IsPinned = true;
        NativeOverlayHooks.ApplyToolWindowStyle(this, noActivate: false);
        Activate();
    }

    private void FilterChipInput_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBox tb && tb.DataContext is EditableFilterChipVm chip)
        {
            chip.ClearInput(Equals(tb.Tag, "Min"));
            e.Handled = true;
        }
    }

    private void FilterChipInput_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBox tb && tb.DataContext is EditableFilterChipVm chip)
        {
            var isMin = Equals(tb.Tag, "Min");
            var step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 5.0 : 1.0;
            var delta = e.Delta > 0 ? step : -step;
            chip.BumpValue(isMin, delta);
            e.Handled = true;
        }
    }

    private void ListingCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is System.Windows.FrameworkElement el && el.DataContext is TradeListingRowVm row)
        {
            var msg = $"@{row.SellerAccount} Hi, I would like to buy your item listed for {row.PriceDisplay}";
            try
            {
                System.Windows.Clipboard.SetText(msg);
                ViewModel.TimingStatusText = $"📋 Скопирован виспер: {row.SellerAccount}";
            }
            catch { }
        }
    }

    private void PopupStatusOption_Click(object sender, RoutedEventArgs e)
    {
        if (StatusPopupBtn != null)
            StatusPopupBtn.IsChecked = false;
    }

    private void PopupCurrencyOption_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.FrameworkElement el && el.DataContext is CurrencyOptionVm opt)
            ViewModel.SelectedCurrencyFilterOption = opt;
        if (CurrencyPopupBtn != null)
            CurrencyPopupBtn.IsChecked = false;
    }

    private void AffixSelectionRegion_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!ViewModel.HasPendingSearch || AffixSelectionRegion == null || !AffixSelectionRegion.IsVisible)
            return;

        // Guard against transient MouseLeave when a ToolTip opens or a child control captures focus inside the bounds
        var pt = e.GetPosition(AffixSelectionRegion);
        if (pt.X >= 0 && pt.Y >= 0 &&
            pt.X <= AffixSelectionRegion.ActualWidth &&
            pt.Y <= AffixSelectionRegion.ActualHeight)
        {
            return;
        }

        _ = ViewModel.FlushPendingSearchAsync();
    }
}
