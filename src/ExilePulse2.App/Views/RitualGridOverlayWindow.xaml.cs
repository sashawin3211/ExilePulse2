using System.Collections.ObjectModel;
using System.Drawing;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ExilePulse2.App.Interop;
using ExilePulse2.App.Services;
using ExilePulse2.App.ViewModels;
using WpfBrush = System.Windows.Media.Brush;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;

namespace ExilePulse2.App.Views;

public sealed class RitualSlotBadgeVm : ObservableBase
{
    private static readonly SolidColorBrush TopFrameBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(245, 48, 209, 88)));
    private static readonly SolidColorBrush TopTintBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(30, 48, 209, 88)));
    private static readonly SolidColorBrush TopPillBg = Freeze(new SolidColorBrush(WpfColor.FromArgb(238, 16, 36, 23)));
    private static readonly SolidColorBrush TopPillBorder = Freeze(new SolidColorBrush(WpfColor.FromArgb(250, 48, 209, 88)));
    private static readonly SolidColorBrush TopPillFg = Freeze(new SolidColorBrush(WpfColor.FromRgb(102, 247, 138)));

    private static readonly SolidColorBrush DivFrameBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(245, 255, 159, 10)));
    private static readonly SolidColorBrush DivTintBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(28, 255, 159, 10)));
    private static readonly SolidColorBrush DivPillBg = Freeze(new SolidColorBrush(WpfColor.FromArgb(238, 38, 24, 10)));
    private static readonly SolidColorBrush DivPillBorder = Freeze(new SolidColorBrush(WpfColor.FromArgb(245, 255, 179, 64)));
    private static readonly SolidColorBrush DivPillFg = Freeze(new SolidColorBrush(WpfColor.FromRgb(255, 214, 102)));

    private static readonly SolidColorBrush MidFrameBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(200, 10, 132, 255)));
    private static readonly SolidColorBrush MidTintBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(16, 10, 132, 255)));
    private static readonly SolidColorBrush MidPillBg = Freeze(new SolidColorBrush(WpfColor.FromArgb(232, 18, 24, 38)));
    private static readonly SolidColorBrush MidPillBorder = Freeze(new SolidColorBrush(WpfColor.FromArgb(210, 64, 156, 255)));
    private static readonly SolidColorBrush MidPillFg = Freeze(new SolidColorBrush(WpfColor.FromRgb(235, 245, 255)));

    private static readonly SolidColorBrush LowFrameBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(70, 255, 255, 255)));
    private static readonly SolidColorBrush LowPillBg = Freeze(new SolidColorBrush(WpfColor.FromArgb(218, 18, 19, 24)));
    private static readonly SolidColorBrush LowPillBorder = Freeze(new SolidColorBrush(WpfColor.FromArgb(95, 255, 255, 255)));
    private static readonly SolidColorBrush LowPillFg = Freeze(new SolidColorBrush(WpfColor.FromArgb(205, 215, 215, 224)));

    private static SolidColorBrush Freeze(SolidColorBrush b)
    {
        b.Freeze();
        return b;
    }

    public int Col { get; }
    public int Row { get; }

    private int _widthCols;
    public int WidthCols
    {
        get => _widthCols;
        set
        {
            if (SetProperty(ref _widthCols, value))
                OnPropertyChanged(nameof(CanvasWidth));
        }
    }

    private int _heightRows;
    public int HeightRows
    {
        get => _heightRows;
        set
        {
            if (SetProperty(ref _heightRows, value))
                OnPropertyChanged(nameof(CanvasHeight));
        }
    }

    public string ItemTitle { get; }
    public double CanvasLeft => Col * 100.0;
    public double CanvasTop => Row * 100.0;
    public double CanvasWidth => WidthCols * 100.0;
    public double CanvasHeight => HeightRows * 100.0;

    private double _exaltedValue;
    public double ExaltedValue { get => _exaltedValue; private set => SetProperty(ref _exaltedValue, value); }

    private double _divineValue;
    public double DivineValue { get => _divineValue; private set => SetProperty(ref _divineValue, value); }

    private string _priceLabel = "···";
    public string PriceLabel { get => _priceLabel; private set => SetProperty(ref _priceLabel, value); }

    private bool _isPending;
    public bool IsPending { get => _isPending; private set => SetProperty(ref _isPending, value); }

    private bool _isTopPick;
    public bool IsTopPick
    {
        get => _isTopPick;
        set
        {
            if (SetProperty(ref _isTopPick, value))
                RefreshVisuals();
        }
    }

    public WpfBrush FrameBrush { get; private set; } = LowFrameBrush;
    public Thickness FrameThickness { get; private set; } = new(1.2);
    public WpfBrush TintBrush { get; private set; } = WpfBrushes.Transparent;
    public WpfBrush PillBgBrush { get; private set; } = LowPillBg;
    public WpfBrush PillBorderBrush { get; private set; } = LowPillBorder;
    public WpfBrush PillFgBrush { get; private set; } = LowPillFg;

    public RitualSlotBadgeVm(int col, int row, int widthCols, int heightRows, string itemTitle)
    {
        Col = col;
        Row = row;
        _widthCols = widthCols;
        _heightRows = heightRows;
        ItemTitle = itemTitle;
        RefreshVisuals();
    }

    public void SetPending()
    {
        IsPending = true;
        PriceLabel = "···";
        RefreshVisuals();
    }

    public void SetPrice(double exaltedValue, double divineValue, string? customLabel = null)
    {
        IsPending = false;
        ExaltedValue = exaltedValue;
        DivineValue = divineValue;

        if (!string.IsNullOrWhiteSpace(customLabel))
        {
            PriceLabel = customLabel;
        }
        else if (divineValue >= 0.90)
        {
            PriceLabel = divineValue >= 10 ? $"{divineValue:0.#} div" : $"{divineValue:0.##} div";
        }
        else if (exaltedValue > 0)
        {
            PriceLabel = exaltedValue >= 10 ? $"{exaltedValue:0.#} ex" : $"{exaltedValue:0.##} ex";
        }
        else
        {
            PriceLabel = "< 1 ex";
        }

        RefreshVisuals();
    }

    private void RefreshVisuals()
    {
        if (IsTopPick && ExaltedValue >= 15.0)
        {
            FrameBrush = TopFrameBrush;
            FrameThickness = new Thickness(3.0);
            TintBrush = TopTintBrush;
            PillBgBrush = TopPillBg;
            PillBorderBrush = TopPillBorder;
            PillFgBrush = TopPillFg;
        }
        else if (DivineValue >= 0.90)
        {
            FrameBrush = DivFrameBrush;
            FrameThickness = new Thickness(2.6);
            TintBrush = DivTintBrush;
            PillBgBrush = DivPillBg;
            PillBorderBrush = DivPillBorder;
            PillFgBrush = DivPillFg;
        }
        else if (ExaltedValue >= 15.0)
        {
            FrameBrush = MidFrameBrush;
            FrameThickness = new Thickness(2.0);
            TintBrush = MidTintBrush;
            PillBgBrush = MidPillBg;
            PillBorderBrush = MidPillBorder;
            PillFgBrush = MidPillFg;
        }
        else
        {
            FrameBrush = LowFrameBrush;
            FrameThickness = new Thickness(1.0);
            TintBrush = WpfBrushes.Transparent;
            PillBgBrush = LowPillBg;
            PillBorderBrush = LowPillBorder;
            PillFgBrush = LowPillFg;
        }

        OnPropertyChanged(nameof(FrameBrush));
        OnPropertyChanged(nameof(FrameThickness));
        OnPropertyChanged(nameof(TintBrush));
        OnPropertyChanged(nameof(PillBgBrush));
        OnPropertyChanged(nameof(PillBorderBrush));
        OnPropertyChanged(nameof(PillFgBrush));
    }
}

public sealed class RitualOverlayVm : ObservableBase
{
    public ObservableCollection<RitualSlotBadgeVm> Slots { get; } = new();

    private string _summaryText = string.Empty;
    public string SummaryText { get => _summaryText; set => SetProperty(ref _summaryText, value); }

    private bool _showSummaryBadge = true;
    public bool ShowSummaryBadge { get => _showSummaryBadge; set => SetProperty(ref _showSummaryBadge, value); }

    public void RecomputeTopPickAndSummary()
    {
        RitualSlotBadgeVm? best = null;
        foreach (var s in Slots)
        {
            if (!s.IsPending && s.ExaltedValue > (best?.ExaltedValue ?? 0))
                best = s;
        }

        foreach (var s in Slots)
            s.IsTopPick = best != null && ReferenceEquals(s, best) && best.ExaltedValue >= 15.0;

        var pending = Slots.Count(s => s.IsPending);
        if (best != null && best.ExaltedValue > 0)
        {
            var pendSuffix = pending > 0 ? $" · проверка {pending}..." : string.Empty;
            SummaryText = $"Ритуал ({Slots.Count}) · ★ {best.ItemTitle}: {best.PriceLabel}{pendSuffix}";
        }
        else if (pending > 0)
        {
            SummaryText = $"Ритуал ({Slots.Count}) · проверка уников ({pending})...";
        }
        else
        {
            SummaryText = $"Ритуал: проверено {Slots.Count} шт";
        }
    }
}

public partial class RitualGridOverlayWindow : Window
{
    public RitualOverlayVm ViewModel { get; } = new();

    private readonly DispatcherTimer _presenceTimer;
    private Rectangle _gridScreenPx;
    private Rectangle _rerollScreenPx;
    private int _missingGridFrames;

    public RitualGridOverlayWindow()
    {
        DataContext = ViewModel;
        InitializeComponent();

        _presenceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(420) };
        _presenceTimer.Tick += PresenceTimer_Tick;

        SourceInitialized += (_, _) =>
        {
            NativeOverlayHooks.ApplyClickThroughCaptureExcludedStyle(this);
        };
    }

    public void ShowOverGrid(
        Rectangle clientScreenBoundsPx,
        RitualGridDetection detection,
        IReadOnlyList<RitualSlotBadgeVm> slots)
    {
        _gridScreenPx = new Rectangle(
            clientScreenBoundsPx.Left + detection.GridBoundsPx.Left,
            clientScreenBoundsPx.Top + detection.GridBoundsPx.Top,
            detection.GridBoundsPx.Width,
            detection.GridBoundsPx.Height);

        _rerollScreenPx = new Rectangle(
            clientScreenBoundsPx.Left + detection.RerollButtonBoundsPx.Left,
            clientScreenBoundsPx.Top + detection.RerollButtonBoundsPx.Top,
            detection.RerollButtonBoundsPx.Width,
            detection.RerollButtonBoundsPx.Height);

        _missingGridFrames = 0;

        // Only show top-right summary pill when Row 0, Cols 7..11 are unoccupied so we never cover an item!
        var topRightFree = true;
        for (var c = 7; c < RitualGridDetection.Columns; c++)
        {
            if (detection.Occupied[0, c])
            {
                topRightFree = false;
                break;
            }
        }
        ViewModel.ShowSummaryBadge = topRightFree;

        ViewModel.Slots.Clear();
        foreach (var s in slots)
            ViewModel.Slots.Add(s);
        ViewModel.RecomputeTopPickAndSummary();

        if (!IsVisible)
            Show();

        NativeOverlayHooks.ApplyClickThroughCaptureExcludedStyle(this);
        NativeOverlayHooks.MoveWindowPhysicalPixels(
            this,
            _gridScreenPx.Left,
            _gridScreenPx.Top,
            _gridScreenPx.Width,
            _gridScreenPx.Height);

        var dpi = VisualTreeHelper.GetDpi(this);
        var sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        Left = _gridScreenPx.Left / sx;
        Top = _gridScreenPx.Top / sy;
        Width = _gridScreenPx.Width / sx;
        Height = _gridScreenPx.Height / sy;
        NativeOverlayHooks.MoveWindowPhysicalPixels(
            this,
            _gridScreenPx.Left,
            _gridScreenPx.Top,
            _gridScreenPx.Width,
            _gridScreenPx.Height);

        _presenceTimer.Start();
    }

    public void HandleInGameLeftClick(NativeOverlayHooks.POINT pt)
    {
        if (!IsVisible)
            return;

        // Clicking the Reroll dice button immediately clears stale prices from the previous page!
        if (_rerollScreenPx.Contains(pt.X, pt.Y))
            DismissHud();
    }

    public void DismissHud()
    {
        _presenceTimer.Stop();
        _missingGridFrames = 0;
        if (IsVisible)
            Hide();
    }

    private void PresenceTimer_Tick(object? sender, EventArgs e)
    {
        if (!IsVisible)
        {
            _presenceTimer.Stop();
            return;
        }

        if (!NativeOverlayHooks.IsPoe2Foreground() ||
            !NativeOverlayHooks.TryGetForegroundWindowBounds(out var bounds) ||
            bounds.Width < 640 ||
            bounds.Height < 360)
        {
            DismissHud();
            return;
        }

        // Because WDA_EXCLUDEFROMCAPTURE is set on this window, CopyFromScreen sees straight through to PoE 2!
        try
        {
            using var bmp = new Bitmap(bounds.Width, bounds.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, new System.Drawing.Size(bounds.Width, bounds.Height), CopyPixelOperation.SourceCopy);
            }

            var check = RitualGridDetector.Detect(bmp);
            if (!check.IsPresent)
            {
                _missingGridFrames++;
                // Allow 2 consecutive misses in case a giant item tooltip temporarily covers half the grid lines
                if (_missingGridFrames >= 2)
                    DismissHud();
            }
            else
            {
                _missingGridFrames = 0;
            }
        }
        catch
        {
            // Ignore transient DWM capture errors
        }
    }
}
