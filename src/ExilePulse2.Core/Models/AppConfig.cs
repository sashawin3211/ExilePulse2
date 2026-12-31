using System.Collections.Concurrent;
using System.Text.Json;

namespace ExilePulse2.Core.Models;

public sealed class AppConfig
{
    public int ConfigSchemaVersion { get; set; } = 0;
    public string League { get; set; } = "Conquerors of Wraeclast";
    public string ListingStatus { get; set; } = "securable"; // securable (Instant only) | available (Instant+Online) | online | any
    public string? DefaultCurrencyFilter { get; set; } = null; // null | "exalted" | "chaos" | "divine" | "exalted_divine"
    public double DefaultMinRollRatio { get; set; } = 0.85; // 0.50 .. 1.00 (single persisted source of truth)
    public bool CollapseListingsByAccount { get; set; } = true;
    public bool SearchByCategorySlotForRares { get; set; } = true;
    public bool SmartInitialSearch { get; set; } = true;
    public bool LockedInitialSearch { get; set; } = true;
    public bool DefaultAllModsSelected { get; set; } = false;
    public bool AlwaysShowModTiers { get; set; } = true;
    public bool ActivateStockFilter { get; set; } = false;
    public bool AllowCtrlDOutsideGame { get; set; } = false;
    // Safety invariant: AutoHoverPriceBadge MUST NEVER trigger background Ctrl+C timers.
    // Kept only for legacy JSON compatibility and coerced to false on Load().
    public bool AutoHoverPriceBadge { get; set; } = false;
    public bool AutoHoverShowRareHint { get; set; } = true;
    public int AutoHoverDwellMs { get; set; } = 450;
    public bool EnableCtrlWheelStashScroll { get; set; } = true;
    public bool EnableHideoutCommand { get; set; } = true;
    public bool EnableMapCheckCard { get; set; } = true;
    public bool KeepOverlayWhileCtrlHeld { get; set; } = true;
    public double UiScale { get; set; } = 2.0; // Default 2.0x (range 1.0 .. 2.5)
    public string AppleTheme { get; set; } = "dark"; // "dark" (Liquid Glass) | "light" (Apple HIG Light)
    public string UpdateGitHubRepo { get; set; } = "sashawin3211/ExilePulse2";
    public bool AutoCheckUpdatesOnStartup { get; set; } = true;
    public bool AutoInstallUpdatesOnStartup { get; set; } = false;
    public string PoeSessId { get; set; } = string.Empty;
    public string CoreCurrency { get; set; } = "exalted"; // exalted | chaos

    public string PriceCheckHotkey { get; set; } = "Ctrl+D";
    public string PinPriceCheckHotkey { get; set; } = "Ctrl+Alt+D";
    public string DashboardHotkey { get; set; } = "Shift+Space";
    public string WikiHotkey { get; set; } = "Alt+W";
    public string TradeBrowserHotkey { get; set; } = "Alt+T";

    public bool AutoOpenDashboardOnFirstRun { get; set; } = true;

    public int DerivedTolerancePct => (int)Math.Round((1.0 - DefaultMinRollRatio) * 100.0);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly ConcurrentDictionary<string, AppConfig> PendingDebouncedByPath = new(StringComparer.OrdinalIgnoreCase);

    private readonly object _saveGate = new();
    private CancellationTokenSource? _debounceCts;
    private string? _lastPersistedJson;

    public static AppConfig Load(string path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                var fullKey = Path.GetFullPath(path);
                if (PendingDebouncedByPath.TryRemove(fullKey, out var pendingCfg))
                    pendingCfg.Save(fullKey);
            }

            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var loaded = JsonSerializer.Deserialize<AppConfig>(json, JsonOpts);
                if (loaded != null)
                {
                    loaded.DefaultMinRollRatio = Math.Clamp(loaded.DefaultMinRollRatio, 0.5, 1.0);
                    loaded.UiScale = loaded.UiScale <= 0 ? 2.0 : Math.Clamp(loaded.UiScale, 1.0, 2.5);
                    loaded.AppleTheme = string.Equals(loaded.AppleTheme, "light", StringComparison.OrdinalIgnoreCase) ? "light" : "dark";
                    if (string.IsNullOrWhiteSpace(loaded.UpdateGitHubRepo))
                        loaded.UpdateGitHubRepo = "sashawin3211/ExilePulse2";
                    else
                        loaded.UpdateGitHubRepo = loaded.UpdateGitHubRepo.Trim();
                    loaded.AutoHoverDwellMs = loaded.AutoHoverDwellMs <= 0 ? 450 : Math.Clamp(loaded.AutoHoverDwellMs, 150, 1500);
                    // Safety invariant: never allow legacy config files to re-enable background Ctrl auto-hover
                    loaded.AutoHoverPriceBadge = false;
                    if (string.IsNullOrWhiteSpace(loaded.League))
                        loaded.League = "Conquerors of Wraeclast";
                    if (loaded.ConfigSchemaVersion < 2)
                    {
                        if (string.IsNullOrWhiteSpace(loaded.ListingStatus) ||
                            loaded.ListingStatus.Equals("available", StringComparison.OrdinalIgnoreCase) ||
                            loaded.ListingStatus.Equals("onlineleague", StringComparison.OrdinalIgnoreCase))
                        {
                            loaded.ListingStatus = "securable";
                        }
                        loaded.ConfigSchemaVersion = 2;
                    }
                    else if (string.IsNullOrWhiteSpace(loaded.ListingStatus) ||
                             loaded.ListingStatus.Equals("onlineleague", StringComparison.OrdinalIgnoreCase))
                    {
                        loaded.ListingStatus = "securable";
                    }
                    if (string.IsNullOrWhiteSpace(loaded.CoreCurrency))
                        loaded.CoreCurrency = "exalted";
                    loaded._lastPersistedJson = json;
                    return loaded;
                }
            }
        }
        catch
        {
            // Fallback to safe defaults if config file is corrupted
        }

        return new AppConfig { ConfigSchemaVersion = 2 };
    }

    public void Save(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var fullPath = Path.GetFullPath(path);
            PendingDebouncedByPath.TryRemove(fullPath, out _);
            lock (_saveGate)
            {
                _debounceCts?.Cancel();
                _debounceCts = null;
                SaveCoreLocked(fullPath);
            }
        }
        catch
        {
            // Best-effort persistence
        }
    }

    /// <summary>
    /// Coalesces rapid UI setting edits (sliders, text boxes, toggles) and persists atomically on a background
    /// thread-pool worker so the WPF UI thread never blocks on disk I/O.
    /// </summary>
    public void SaveBackgroundDebounced(string path, int delayMs = 350)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        var fullPath = Path.GetFullPath(path);
        PendingDebouncedByPath[fullPath] = this;

        CancellationToken token;
        lock (_saveGate)
        {
            _debounceCts?.Cancel();
            _debounceCts = new CancellationTokenSource();
            token = _debounceCts.Token;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                if (delayMs > 0)
                    await Task.Delay(delayMs, token).ConfigureAwait(false);

                lock (_saveGate)
                {
                    if (token.IsCancellationRequested)
                        return;
                    PendingDebouncedByPath.TryRemove(fullPath, out _);
                    SaveCoreLocked(fullPath);
                }
            }
            catch
            {
                // Best-effort background persistence
            }
        }, token);
    }

    private void SaveCoreLocked(string path)
    {
        if (ConfigSchemaVersion < 2)
            ConfigSchemaVersion = 2;

        if (string.IsNullOrWhiteSpace(League))
            League = "Conquerors of Wraeclast";

        AutoHoverPriceBadge = false;

        var json = JsonSerializer.Serialize(this, JsonOpts);
        if (string.Equals(json, _lastPersistedJson, StringComparison.Ordinal) && File.Exists(path))
            return;

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tmpPath = path + ".tmp";
        File.WriteAllText(tmpPath, json);
        File.Move(tmpPath, path, overwrite: true);
        _lastPersistedJson = json;
    }
}
