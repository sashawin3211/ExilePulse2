using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows;
using ExilePulse2.App.Interop;
using ExilePulse2.App.Services;
using ExilePulse2.App.Themes;
using ExilePulse2.App.ViewModels;
using ExilePulse2.App.Views;
using ExilePulse2.Core.Models;
using ExilePulse2.Core.Parsing;
using ExilePulse2.Core.Services;

namespace ExilePulse2.App;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private System.Windows.Forms.NotifyIcon? _trayIcon;
    private NativeOverlayHooks? _hooks;

    private AppConfig _config = new();
    private string _configPath = string.Empty;
    private TradeMetadataService _metadata = null!;
    private PoeNinjaExchangeService _ninja = null!;
    private Poe2TradeApiClient _tradeClient = null!;
    private ScreenRuneshapeOcrService _runeshapeOcr = null!;
    private RitualGridOverlayWindow _ritualHudWindow = null!;
    private RitualScannerService _ritualScanner = null!;
    private GitHubUpdateService _updateService = null!;

    private OverlayViewModel _overlayVm = null!;
    private PriceOverlayWindow _overlayWindow = null!;
    private DashboardViewModel _dashboardVm = null!;
    private DashboardWindow _dashboardWindow = null!;
    private System.Windows.Threading.DispatcherTimer? _ninjaRefreshTimer;
    private bool _copyInFlight;
    private volatile bool _isOverlayVisible;
    private volatile bool _isRitualHudVisible;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, "ExilePulse2_PoE2PriceChecker_Singleton", out var createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        var baseDir = AppDomain.CurrentDomain.BaseDirectory;
        var rootDataDir = Path.Combine(baseDir, "data");
        _configPath = Path.Combine(rootDataDir, "settings.json");
        var cacheDir = Path.Combine(rootDataDir, "cache");

        _config = AppConfig.Load(_configPath);
        AppleThemeManager.ApplyTheme(string.Equals(_config.AppleTheme, "light", StringComparison.OrdinalIgnoreCase));
        _metadata = new TradeMetadataService(cacheDir);
        _ninja = new PoeNinjaExchangeService(cacheDir);
        _tradeClient = new Poe2TradeApiClient(_metadata, _ninja);
        _runeshapeOcr = new ScreenRuneshapeOcrService();
        _updateService = new GitHubUpdateService();

        _dashboardVm = new DashboardViewModel(
            _config,
            _configPath,
            _metadata,
            _ninja,
            OnTestItemInOverlay,
            _updateService,
            () => Dispatcher.BeginInvoke(ExitApplication));

        _overlayVm = new OverlayViewModel(
            _config,
            _metadata,
            _ninja,
            _tradeClient,
            entry => Dispatcher.BeginInvoke(() => _dashboardVm.AddHistory(entry)),
            () => _overlayWindow.DismissOverlay());

        _dashboardWindow = new DashboardWindow(_dashboardVm);
        _overlayVm.OpenSettingsRequested += () => Dispatcher.BeginInvoke(() => _dashboardWindow.OpenSettingsTab());
        _overlayVm.ToggleAppleThemeRequested += ToggleAppleTheme;
        _overlayVm.ListingStatusChanged += () =>
        {
            _config.SaveBackgroundDebounced(_configPath);
            Dispatcher.BeginInvoke(() => _dashboardVm.SyncListingStatusFromConfig());
        };
        _dashboardVm.ToggleAppleThemeRequested += ToggleAppleTheme;

        _overlayWindow = new PriceOverlayWindow(_overlayVm);
        _overlayWindow.IsVisibleChanged += (_, _) => _isOverlayVisible = _overlayWindow.IsVisible;
        _overlayWindow.ShouldHoldOpenWhileCtrl = () => _config.KeepOverlayWhileCtrlHeld && (_hooks?.IsCtrlPhysicallyHeld() ?? false);
        _ritualHudWindow = new RitualGridOverlayWindow();
        _ritualHudWindow.IsVisibleChanged += (_, _) => _isRitualHudVisible = _ritualHudWindow.IsVisible;

        SetupTrayIcon();
        SetupGlobalHooks();
        _ritualScanner = new RitualScannerService(
            _config,
            _metadata,
            _ninja,
            _hooks!,
            _ritualHudWindow,
            _runeshapeOcr);
        SetupNinjaAutoRefresh();

        if (_config.AutoOpenDashboardOnFirstRun)
            _dashboardWindow.Show();

        try
        {
            await Task.WhenAll(
                _metadata.InitializeAsync(),
                _ninja.RefreshAsync(_config.League));

            // Auto-upgrade pre-v1.2.1 cache files that didn't include the 820+ Unique items database yet
            if (!_ninja.Snapshot.AllQuotes.Any(q => q.Category.StartsWith("Unique", StringComparison.OrdinalIgnoreCase)))
                await _ninja.RefreshAsync(_config.League, forceRefresh: true);

            _dashboardVm.SyncFromLoadedServices();
        }
        catch (Exception ex)
        {
            _dashboardVm.MetadataStatus = $"Ошибка загрузки метаданных: {ex.Message}";
        }

        if (_config.AutoCheckUpdatesOnStartup)
            _ = CheckUpdatesOnStartupAsync();
    }

    private async Task CheckUpdatesOnStartupAsync()
    {
        try
        {
            var res = await _dashboardVm.CheckForUpdatesAsync(manual: false);
            if (res.IsUpdateAvailable)
            {
                if (_config.AutoInstallUpdatesOnStartup)
                {
                    await _dashboardVm.DownloadAndInstallUpdateAsync();
                }
                else
                {
                    _trayIcon?.ShowBalloonTip(
                        4000,
                        "ExilePulse 2 — Доступно обновление",
                        $"Вышла новая версия {res.LatestTag}. Нажми «Обновить» в окне настроек.",
                        System.Windows.Forms.ToolTipIcon.Info);
                }
            }
        }
        catch
        {
            // Never disrupt gameplay on update check failure
        }
    }

    private void SetupGlobalHooks()
    {
        _hooks = new NativeOverlayHooks
        {
            AllowCtrlDOutsideGame = () => _config.AllowCtrlDOutsideGame,
            // Lock-free volatile booleans so the dedicated Highest-priority hook thread NEVER touches WPF DispatcherObjects!
            IsOverlayOpen = () => _isOverlayVisible,
            IsOverlayPinned = () => _overlayVm.IsPinned,
            IsRitualOverlayOpen = () => _isRitualHudVisible,
            EnableCtrlWheelStashScroll = () => _config.EnableCtrlWheelStashScroll,
            EnableHideoutCommand = () => _config.EnableHideoutCommand
        };

        _hooks.PriceCheckTriggered += forcePinned => _ = HandlePriceCheckTriggerAsync(forcePinned);
        _hooks.RitualScanTriggered += () => _ = HandleRitualScanTriggerAsync();
        _hooks.LeftMouseClickedInGame += pt => _ritualHudWindow.HandleInGameLeftClick(pt);
        _hooks.ToggleDashboardRequested += ToggleDashboard;
        _hooks.OpenWikiRequested += () => _overlayVm.OpenInWiki();
        _hooks.OpenTradeBrowserRequested += () => _overlayVm.OpenInTradeBrowser();
        _hooks.EscapeRequested += () =>
        {
            _ritualScanner?.CancelAndDismiss();
            _overlayWindow.DismissOverlay();
        };
        _hooks.HideoutRequested += () => _ = _hooks.SendChatCommandToGameAsync("/hideout");
        _hooks.Install();
    }

    private async Task HandleRitualScanTriggerAsync()
    {
        if (_copyInFlight)
            return;

        _copyInFlight = true;
        try
        {
            if (_overlayWindow.IsVisible)
                _overlayWindow.DismissOverlay();

            await _ritualScanner.TryScanForegroundRitualAsync(parkCursorToClearTooltip: true);
        }
        finally
        {
            _copyInFlight = false;
        }
    }

    private async Task HandlePriceCheckTriggerAsync(bool forcePinned)
    {
        if (_copyInFlight || _hooks == null)
            return;

        _copyInFlight = true;
        try
        {
            var cursorPx = NativeOverlayHooks.GetCursorScreenPosition();

            // Hide any previous overlay FIRST so PoE 2 cleanly registers mouse hover on the item underneath
            if (_overlayWindow.IsVisible)
            {
                _overlayWindow.DismissOverlay();
                await Task.Delay(16);
            }

            var copyRes = await _hooks.CopyItemFromGameOrClipboardAsync(
                fromGameOnly: !forcePinned && !_config.AllowCtrlDOutsideGame);

            if (copyRes.InGame && !copyRes.CopiedFresh)
            {
                // 1. Check for open Ritual Favours 12x10 grid first (e.g. pressing Ctrl+D right after clicking Reroll or on empty Favours cells)
                if (await _ritualScanner.TryScanForegroundRitualAsync(parkCursorToClearTooltip: true))
                    return;

                // 2. Fallback to WinRT screen OCR for non-copyable PoE 2 panels like Expedition "Runeshape Combinations"
                var scan = await _runeshapeOcr.ScanForegroundRuneshapeAsync(
                    _ninja.Snapshot,
                    ru => _metadata.TryTranslateToEnglishBase(ru, out var enBase)
                        ? enBase
                        : (_metadata.TryTranslateToEnglishUnique(ru, out var enUniq) ? enUniq : null),
                    _metadata.KnownGemNames);

                if (scan.Rows.Count > 0)
                {
                    await _overlayWindow.ShowRuneshapeNearCursorAsync(scan, forcePinned, cursorPx);
                    return;
                }

                var notCopied = new ParsedPoe2Item
                {
                    ParseError = "Предмет не скопировался и окно Runeshape не найдено — наведи курсор прямо на предмет в PoE 2"
                };
                await _overlayWindow.ShowItemNearCursorAsync(notCopied, forcePinned, cursorPx);
                return;
            }

            if (string.IsNullOrWhiteSpace(copyRes.Text))
                return;

            var parsed = Poe2ClipboardParser.Parse(copyRes.Text, _metadata, _config.DefaultMinRollRatio);
            if (!parsed.IsValid)
            {
                if (forcePinned)
                    await _overlayWindow.ShowItemNearCursorAsync(parsed, forcePinned: true, cursorPx);
                return;
            }

            await _overlayWindow.ShowItemNearCursorAsync(parsed, forcePinned, cursorPx);
        }
        finally
        {
            _copyInFlight = false;
        }
    }

    private void OnTestItemInOverlay(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
            return;

        var cursorPx = NativeOverlayHooks.GetCursorScreenPosition();
        var parsed = Poe2ClipboardParser.Parse(rawText, _metadata, _config.DefaultMinRollRatio);
        _ = _overlayWindow.ShowItemNearCursorAsync(parsed, forcePinned: true, cursorPx);
    }

    private void ToggleAppleTheme()
    {
        var nextIsLight = !AppleThemeManager.IsLight;
        _config.AppleTheme = nextIsLight ? "light" : "dark";
        AppleThemeManager.ApplyTheme(nextIsLight);
        _config.SaveBackgroundDebounced(_configPath);
        _overlayVm.RefreshThemeBrushes();
        _dashboardVm.RefreshThemeState();
    }

    private void ToggleDashboard()
    {
        if (_dashboardWindow.IsVisible)
        {
            _dashboardWindow.Hide();
        }
        else
        {
            _dashboardWindow.Show();
            _dashboardWindow.WindowState = WindowState.Normal;
            _dashboardWindow.Activate();
        }
    }

    private void SetupNinjaAutoRefresh()
    {
        _ninjaRefreshTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMinutes(30)
        };
        _ninjaRefreshTimer.Tick += (_, _) => _ = RefreshNinjaBackgroundAsync();
        _ninjaRefreshTimer.Start();
    }

    private async Task RefreshNinjaBackgroundAsync()
    {
        try
        {
            await _ninja.RefreshAsync(_config.League, forceRefresh: true);
            _dashboardVm.SyncFromLoadedServices();
        }
        catch
        {
            // Keep existing snapshot on transient network failures
        }
    }

    private void SetupTrayIcon()
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Открыть ExilePulse 2 (Shift+Space)", null, (_, _) => Dispatcher.BeginInvoke(ToggleDashboard));
        menu.Items.Add("Настройки", null, (_, _) => Dispatcher.BeginInvoke(() => _dashboardWindow.OpenSettingsTab()));
        menu.Items.Add("Проверить обновления (GitHub)", null, (_, _) => Dispatcher.BeginInvoke(() =>
        {
            _dashboardWindow.OpenSettingsTab();
            _ = _dashboardVm.CheckForUpdatesAsync(manual: true);
        }));
        menu.Items.Add("Закрыть оверлей", null, (_, _) => Dispatcher.BeginInvoke(() =>
        {
            _ritualScanner?.CancelAndDismiss();
            _overlayWindow.DismissOverlay();
        }));
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => Dispatcher.BeginInvoke(ExitApplication));

        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Text = "ExilePulse 2 — PoE 2 Price Checker",
            Icon = CreateGoldPulseTrayIcon(),
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => Dispatcher.BeginInvoke(ToggleDashboard);
    }

    private void ExitApplication()
    {
        _ninjaRefreshTimer?.Stop();
        _config.Save(_configPath);
        _hooks?.Dispose();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }

        _dashboardWindow.AllowRealClose = true;
        _dashboardWindow.Close();
        _ritualHudWindow.Close();
        _overlayWindow.Close();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }

    private static Icon CreateGoldPulseTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.FromArgb(255, 16, 19, 28));
        using var pen = new Pen(Color.FromArgb(255, 201, 170, 113), 2.5f);
        g.DrawEllipse(pen, 3, 3, 25, 25);
        using var brush = new SolidBrush(Color.FromArgb(255, 245, 223, 176));
        using var font = new Font("Segoe UI", 11f, System.Drawing.FontStyle.Bold);
        g.DrawString("E2", font, brush, new PointF(4.5f, 6.5f));
        return Icon.FromHandle(bmp.GetHicon());
    }
}
