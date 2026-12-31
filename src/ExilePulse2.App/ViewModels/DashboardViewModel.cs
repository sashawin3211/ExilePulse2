using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using ExilePulse2.App.Themes;
using ExilePulse2.Core.Models;
using ExilePulse2.Core.Services;

namespace ExilePulse2.App.ViewModels;

public sealed class NinjaQuoteRowVm
{
    private static readonly SolidColorBrush DarkPosBrush = CreateFrozen(48, 209, 88);
    private static readonly SolidColorBrush DarkNegBrush = CreateFrozen(255, 69, 58);
    private static readonly SolidColorBrush LightPosBrush = CreateFrozen(30, 130, 76);
    private static readonly SolidColorBrush LightNegBrush = CreateFrozen(215, 0, 21);

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public NinjaItemQuote Model { get; }
    public string Name { get; }
    public string Category { get; }
    public string ExaltStr { get; }
    public string DivineStr { get; }
    public string VolumeStr { get; }
    public string Change7dStr { get; }
    public bool IsPositiveTrend { get; }

    public SolidColorBrush TrendBrush => AppleThemeManager.IsLight
        ? (IsPositiveTrend ? LightPosBrush : LightNegBrush)
        : (IsPositiveTrend ? DarkPosBrush : DarkNegBrush);

    public NinjaQuoteRowVm(NinjaItemQuote q)
    {
        Model = q;
        Name = q.Name;
        Category = q.Category;
        ExaltStr = $"{q.ExaltedValue:0.##} ex";
        DivineStr = $"{q.DivineValue:0.####} div";
        VolumeStr = $"{q.VolumeDivine:0.#} div";
        IsPositiveTrend = q.Change7dPct >= 0;
        Change7dStr = $"{(IsPositiveTrend ? "+" : "")}{q.Change7dPct:0.#}%";
    }
}

public sealed record CurrencyFilterOptionVm(string? Value, string Label);
public sealed record StatusFilterOptionVm(string Value, string Label);

public sealed class DashboardViewModel : ObservableBase
{
    private readonly AppConfig _config;
    private readonly string _configPath;
    private readonly TradeMetadataService _metadata;
    private readonly PoeNinjaExchangeService _ninja;
    private readonly Action<string> _onTestItemInOverlay;
    private readonly GitHubUpdateService _updateService;
    private readonly Action? _onAppShutdownRequested;
    private readonly bool _isInitializing = true;
    private bool _isSyncingFromServices;
    private NinjaExchangeSnapshot? _builtQuotesSnapshot;

    private bool CanTriggerLiveSave => !_isInitializing && !_isSyncingFromServices;

    public DashboardViewModel(
        AppConfig config,
        string configPath,
        TradeMetadataService metadata,
        PoeNinjaExchangeService ninja,
        Action<string> onTestItemInOverlay,
        GitHubUpdateService? updateService = null,
        Action? onAppShutdownRequested = null)
    {
        _config = config;
        _configPath = configPath;
        _metadata = metadata;
        _ninja = ninja;
        _onTestItemInOverlay = onTestItemInOverlay;
        _updateService = updateService ?? new GitHubUpdateService();
        _onAppShutdownRequested = onAppShutdownRequested;

        League = _config.League;
        ListingStatus = StatusOptions.Contains(_config.ListingStatus) ? _config.ListingStatus : "securable";
        _selectedStatusFilterOption = StatusFilterOptions.FirstOrDefault(o =>
            string.Equals(o.Value, ListingStatus, StringComparison.OrdinalIgnoreCase)) ?? StatusFilterOptions[0];
        MinRollPct = (int)Math.Round(_config.DefaultMinRollRatio * 100);
        CoreCurrency = string.IsNullOrWhiteSpace(_config.CoreCurrency) ? "exalted" : _config.CoreCurrency;
        SelectedDefaultCurrencyOption = DefaultCurrencyOptions.FirstOrDefault(o =>
            string.Equals(o.Value, _config.DefaultCurrencyFilter, StringComparison.OrdinalIgnoreCase)) ?? DefaultCurrencyOptions[0];
        SmartInitialSearch = _config.SmartInitialSearch;
        LockedInitialSearch = _config.LockedInitialSearch;
        DefaultAllModsSelected = _config.DefaultAllModsSelected;
        AlwaysShowModTiers = _config.AlwaysShowModTiers;
        ActivateStockFilter = _config.ActivateStockFilter;
        CollapseByAccount = _config.CollapseListingsByAccount;
        SearchByCategorySlotForRares = _config.SearchByCategorySlotForRares;
        AllowCtrlDOutsideGame = _config.AllowCtrlDOutsideGame;
        EnableCtrlWheelStashScroll = _config.EnableCtrlWheelStashScroll;
        EnableHideoutCommand = _config.EnableHideoutCommand;
        EnableMapCheckCard = _config.EnableMapCheckCard;
        KeepOverlayWhileCtrlHeld = _config.KeepOverlayWhileCtrlHeld;
        UiScale = Math.Clamp(_config.UiScale, 1.0, 2.5);
        PoeSessId = _config.PoeSessId;
        UpdateGitHubRepo = string.IsNullOrWhiteSpace(_config.UpdateGitHubRepo) ? "sashawin3211/ExilePulse2" : _config.UpdateGitHubRepo;
        AutoCheckUpdatesOnStartup = _config.AutoCheckUpdatesOnStartup;
        AutoInstallUpdatesOnStartup = _config.AutoInstallUpdatesOnStartup;

        RefreshNinjaCommand = new RelayCommand(() => _ = RefreshNinjaAsync(true));
        ReloadMetadataCommand = new RelayCommand(() => _ = ReloadMetadataAsync());
        SaveSettingsCommand = new RelayCommand(SaveSettings);
        RunSandboxCommand = new RelayCommand(() => _onTestItemInOverlay(SandboxText));
        CheckUpdatesCommand = new RelayCommand(() => _ = CheckForUpdatesAsync(manual: true), () => !IsUpdateBusy);
        InstallUpdateCommand = new RelayCommand(() => _ = DownloadAndInstallUpdateAsync(), () => HasUpdateAvailable && !IsUpdateBusy);

        PresetUniqueCommand = new RelayCommand(() => LoadPresetAndRun(SampleUniqueAstramentis));
        PresetWeaponCommand = new RelayCommand(() => LoadPresetAndRun(SampleRareQuarterstaff));
        PresetHelmetCommand = new RelayCommand(() => LoadPresetAndRun(SampleRareHelmet));
        PresetRuneCommand = new RelayCommand(() => LoadPresetAndRun(SampleIronRune));
        PresetRuAmuletCommand = new RelayCommand(() => LoadPresetAndRun(SampleRuAmulet));
        ToggleAppleThemeCommand = new RelayCommand(() => ToggleAppleThemeRequested?.Invoke());
        SelectTab0Command = new RelayCommand(() => SelectedTabIndex = 0);
        SelectTab1Command = new RelayCommand(() => SelectedTabIndex = 1);
        SelectTab2Command = new RelayCommand(() => SelectedTabIndex = 2);
        SelectTab3Command = new RelayCommand(() => SelectedTabIndex = 3);

        ReopenHistoryCommand = new RelayCommand(p =>
        {
            if (p is HistoryEntry h)
                _onTestItemInOverlay(h.RawClipboardText);
        });

        SandboxText = SampleRareQuarterstaff;
        _isInitializing = false;
    }

    public ObservableCollection<string> AvailableLeagues { get; } = new(["Conquerors of Wraeclast", "HC Conquerors of Wraeclast", "Standard", "Hardcore"]);
    public ObservableCollection<string> StatusOptions { get; } = new(["available", "securable", "online", "any"]);
    public ObservableCollection<StatusFilterOptionVm> StatusFilterOptions { get; } = new(
    [
        new StatusFilterOptionVm("securable", "⚡ Instant (только выкуп)"),
        new StatusFilterOptionVm("available", "Instant + Online"),
        new StatusFilterOptionVm("online", "Online (в сети)"),
        new StatusFilterOptionVm("any", "Any / Offline (все лоты)")
    ]);
    public ObservableCollection<string> CoreCurrencyOptions { get; } = new(["exalted", "chaos"]);
    public ObservableCollection<CurrencyFilterOptionVm> DefaultCurrencyOptions { get; } = new(
    [
        new CurrencyFilterOptionVm(null, "Любая (Any)"),
        new CurrencyFilterOptionVm("exalted", "Exalted Orb"),
        new CurrencyFilterOptionVm("chaos", "Chaos Orb"),
        new CurrencyFilterOptionVm("divine", "Divine Orb"),
        new CurrencyFilterOptionVm("exalted_divine", "Exalted / Divine")
    ]);

    private List<NinjaQuoteRowVm> _allQuoteRows = new();
    private bool _quotesDirty = true;

    private IReadOnlyList<NinjaQuoteRowVm> _filteredQuotes = Array.Empty<NinjaQuoteRowVm>();
    public IReadOnlyList<NinjaQuoteRowVm> FilteredQuotes
    {
        get => _filteredQuotes;
        private set => SetProperty(ref _filteredQuotes, value);
    }

    private string _economyCountText = string.Empty;
    public string EconomyCountText { get => _economyCountText; private set => SetProperty(ref _economyCountText, value); }

    public ObservableCollection<HistoryEntry> History { get; } = new();

    private int _selectedTabIndex;
    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set
        {
            if (SetProperty(ref _selectedTabIndex, value))
            {
                OnPropertyChanged(nameof(IsTab0));
                OnPropertyChanged(nameof(IsTab1));
                OnPropertyChanged(nameof(IsTab2));
                OnPropertyChanged(nameof(IsTab3));
                if (value == 1 && _quotesDirty)
                    RebuildFilteredQuotes();
            }
        }
    }

    public bool IsTab0 => SelectedTabIndex == 0;
    public bool IsTab1 => SelectedTabIndex == 1;
    public bool IsTab2 => SelectedTabIndex == 2;
    public bool IsTab3 => SelectedTabIndex == 3;

    public bool IsLightTheme => AppleThemeManager.IsLight;
    public event Action? ToggleAppleThemeRequested;
    public RelayCommand ToggleAppleThemeCommand { get; }
    public RelayCommand SelectTab0Command { get; }
    public RelayCommand SelectTab1Command { get; }
    public RelayCommand SelectTab2Command { get; }
    public RelayCommand SelectTab3Command { get; }

    public void RefreshThemeState()
    {
        OnPropertyChanged(nameof(IsLightTheme));
        if (_allQuoteRows.Count > 0 && SelectedTabIndex == 1)
            FilteredQuotes = FilteredQuotes.ToArray();
    }

    private string _metadataStatus = "Загрузка статов Trade2 и курсов poe.ninja...";
    public string MetadataStatus { get => _metadataStatus; set => SetProperty(ref _metadataStatus, value); }

    private string _rateBanner = "1 Divine ≈ 250 Exalted";
    public string RateBanner { get => _rateBanner; set => SetProperty(ref _rateBanner, value); }

    private string _economySearchQuery = string.Empty;
    public string EconomySearchQuery
    {
        get => _economySearchQuery;
        set { if (SetProperty(ref _economySearchQuery, value)) RebuildFilteredQuotes(); }
    }

    private string _sandboxText = string.Empty;
    public string SandboxText { get => _sandboxText; set => SetProperty(ref _sandboxText, value); }

    private string _league = "Conquerors of Wraeclast";
    public string League
    {
        get => _league;
        set
        {
            // CRITICAL: Ignore transient null/empty values pushed by WPF ComboBox TwoWay binding when ItemsSource mutates!
            if (string.IsNullOrWhiteSpace(value))
                return;

            if (SetProperty(ref _league, value) && CanTriggerLiveSave)
                ApplyLiveSettingsToConfig(saveToDisk: true);
        }
    }

    private bool _syncingStatusOption;
    private string _listingStatus = "securable";
    public string ListingStatus
    {
        get => _listingStatus;
        set
        {
            if (string.IsNullOrWhiteSpace(value))
                return;

            if (SetProperty(ref _listingStatus, value))
            {
                if (!_syncingStatusOption)
                {
                    _syncingStatusOption = true;
                    var match = StatusFilterOptions.FirstOrDefault(o =>
                        string.Equals(o.Value, value, StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                        SelectedStatusFilterOption = match;
                    _syncingStatusOption = false;
                }
                if (CanTriggerLiveSave)
                    ApplyLiveSettingsToConfig(saveToDisk: true);
            }
        }
    }

    private StatusFilterOptionVm _selectedStatusFilterOption = null!;
    public StatusFilterOptionVm SelectedStatusFilterOption
    {
        get => _selectedStatusFilterOption;
        set
        {
            if (value != null && SetProperty(ref _selectedStatusFilterOption, value) && !_syncingStatusOption)
            {
                _syncingStatusOption = true;
                ListingStatus = value.Value;
                _syncingStatusOption = false;
            }
        }
    }

    public void SyncListingStatusFromConfig()
    {
        var normalized = StatusOptions.Contains(_config.ListingStatus) ? _config.ListingStatus : "securable";
        _syncingStatusOption = true;
        SetProperty(ref _listingStatus, normalized, nameof(ListingStatus));
        var match = StatusFilterOptions.FirstOrDefault(o =>
            string.Equals(o.Value, normalized, StringComparison.OrdinalIgnoreCase));
        if (match != null)
            SetProperty(ref _selectedStatusFilterOption, match, nameof(SelectedStatusFilterOption));
        _syncingStatusOption = false;
    }

    private string _coreCurrency = "exalted";
    public string CoreCurrency
    {
        get => _coreCurrency;
        set
        {
            if (string.IsNullOrWhiteSpace(value))
                return;
            if (SetProperty(ref _coreCurrency, value) && CanTriggerLiveSave)
                ApplyLiveSettingsToConfig(saveToDisk: true);
        }
    }

    private CurrencyFilterOptionVm _selectedDefaultCurrencyOption = null!;
    public CurrencyFilterOptionVm SelectedDefaultCurrencyOption
    {
        get => _selectedDefaultCurrencyOption;
        set { if (value != null && SetProperty(ref _selectedDefaultCurrencyOption, value) && CanTriggerLiveSave) ApplyLiveSettingsToConfig(saveToDisk: true); }
    }

    private int _minRollPct = 85;
    public int MinRollPct
    {
        get => _minRollPct;
        set { if (SetProperty(ref _minRollPct, Math.Clamp(value, 50, 100)) && CanTriggerLiveSave) ApplyLiveSettingsToConfig(saveToDisk: true); }
    }

    private bool _smartInitialSearch = true;
    public bool SmartInitialSearch
    {
        get => _smartInitialSearch;
        set { if (SetProperty(ref _smartInitialSearch, value) && CanTriggerLiveSave) ApplyLiveSettingsToConfig(saveToDisk: true); }
    }

    private bool _lockedInitialSearch = true;
    public bool LockedInitialSearch
    {
        get => _lockedInitialSearch;
        set { if (SetProperty(ref _lockedInitialSearch, value) && CanTriggerLiveSave) ApplyLiveSettingsToConfig(saveToDisk: true); }
    }

    private bool _defaultAllModsSelected;
    public bool DefaultAllModsSelected
    {
        get => _defaultAllModsSelected;
        set { if (SetProperty(ref _defaultAllModsSelected, value) && CanTriggerLiveSave) ApplyLiveSettingsToConfig(saveToDisk: true); }
    }

    private bool _alwaysShowModTiers = true;
    public bool AlwaysShowModTiers
    {
        get => _alwaysShowModTiers;
        set { if (SetProperty(ref _alwaysShowModTiers, value) && CanTriggerLiveSave) ApplyLiveSettingsToConfig(saveToDisk: true); }
    }

    private bool _activateStockFilter;
    public bool ActivateStockFilter
    {
        get => _activateStockFilter;
        set { if (SetProperty(ref _activateStockFilter, value) && CanTriggerLiveSave) ApplyLiveSettingsToConfig(saveToDisk: true); }
    }

    private bool _collapseByAccount = true;
    public bool CollapseByAccount
    {
        get => _collapseByAccount;
        set { if (SetProperty(ref _collapseByAccount, value) && CanTriggerLiveSave) ApplyLiveSettingsToConfig(saveToDisk: true); }
    }

    private bool _searchByCategorySlotForRares = true;
    public bool SearchByCategorySlotForRares
    {
        get => _searchByCategorySlotForRares;
        set { if (SetProperty(ref _searchByCategorySlotForRares, value) && CanTriggerLiveSave) ApplyLiveSettingsToConfig(saveToDisk: true); }
    }

    private bool _allowCtrlDOutsideGame;
    public bool AllowCtrlDOutsideGame
    {
        get => _allowCtrlDOutsideGame;
        set { if (SetProperty(ref _allowCtrlDOutsideGame, value) && CanTriggerLiveSave) ApplyLiveSettingsToConfig(saveToDisk: true); }
    }

    private bool _enableCtrlWheelStashScroll = true;
    public bool EnableCtrlWheelStashScroll
    {
        get => _enableCtrlWheelStashScroll;
        set { if (SetProperty(ref _enableCtrlWheelStashScroll, value) && CanTriggerLiveSave) ApplyLiveSettingsToConfig(saveToDisk: true); }
    }

    private bool _enableHideoutCommand = true;
    public bool EnableHideoutCommand
    {
        get => _enableHideoutCommand;
        set { if (SetProperty(ref _enableHideoutCommand, value) && CanTriggerLiveSave) ApplyLiveSettingsToConfig(saveToDisk: true); }
    }

    private bool _enableMapCheckCard = true;
    public bool EnableMapCheckCard
    {
        get => _enableMapCheckCard;
        set { if (SetProperty(ref _enableMapCheckCard, value) && CanTriggerLiveSave) ApplyLiveSettingsToConfig(saveToDisk: true); }
    }

    private bool _keepOverlayWhileCtrlHeld = true;
    public bool KeepOverlayWhileCtrlHeld
    {
        get => _keepOverlayWhileCtrlHeld;
        set { if (SetProperty(ref _keepOverlayWhileCtrlHeld, value) && CanTriggerLiveSave) ApplyLiveSettingsToConfig(saveToDisk: true); }
    }

    private double _uiScale = 2.0;
    public double UiScale
    {
        get => _uiScale;
        set
        {
            var clamped = Math.Round(Math.Clamp(value, 1.0, 2.5), 2);
            if (SetProperty(ref _uiScale, clamped))
            {
                OnPropertyChanged(nameof(UiScalePctText));
                OnPropertyChanged(nameof(WindowWidth));
                OnPropertyChanged(nameof(WindowHeight));
                if (CanTriggerLiveSave)
                    ApplyLiveSettingsToConfig(saveToDisk: true);
            }
        }
    }

    public string UiScalePctText => $" {Math.Round(UiScale * 100)}%";

    public double WindowWidth
    {
        get
        {
            var desired = Math.Round(860.0 * UiScale);
            var workW = SystemParameters.WorkArea.Width;
            return workW > 100 ? Math.Min(desired, Math.Max(700.0, workW - 24.0)) : desired;
        }
    }

    public double WindowHeight
    {
        get
        {
            var desired = Math.Round(610.0 * UiScale);
            var workH = SystemParameters.WorkArea.Height;
            return workH > 100 ? Math.Min(desired, Math.Max(480.0, workH - 24.0)) : desired;
        }
    }

    private string _poeSessId = string.Empty;
    public string PoeSessId { get => _poeSessId; set => SetProperty(ref _poeSessId, value); }

    private string _settingsSavedToast = string.Empty;
    public string SettingsSavedToast { get => _settingsSavedToast; set => SetProperty(ref _settingsSavedToast, value); }

    // GitHub Auto-Update State
    public string CurrentVersionText => $"v{GitHubUpdateService.GetCurrentVersion().ToString(3)}";

    private string _updateGitHubRepo = "sashawin3211/ExilePulse2";
    public string UpdateGitHubRepo
    {
        get => _updateGitHubRepo;
        set { if (SetProperty(ref _updateGitHubRepo, value) && CanTriggerLiveSave) ApplyLiveSettingsToConfig(saveToDisk: true); }
    }

    private bool _autoCheckUpdatesOnStartup = true;
    public bool AutoCheckUpdatesOnStartup
    {
        get => _autoCheckUpdatesOnStartup;
        set { if (SetProperty(ref _autoCheckUpdatesOnStartup, value) && CanTriggerLiveSave) ApplyLiveSettingsToConfig(saveToDisk: true); }
    }

    private bool _autoInstallUpdatesOnStartup;
    public bool AutoInstallUpdatesOnStartup
    {
        get => _autoInstallUpdatesOnStartup;
        set { if (SetProperty(ref _autoInstallUpdatesOnStartup, value) && CanTriggerLiveSave) ApplyLiveSettingsToConfig(saveToDisk: true); }
    }

    private bool _hasUpdateAvailable;
    public bool HasUpdateAvailable
    {
        get => _hasUpdateAvailable;
        set
        {
            if (SetProperty(ref _hasUpdateAvailable, value))
                InstallUpdateCommand.RaiseCanExecuteChanged();
        }
    }

    private bool _isUpdateBusy;
    public bool IsUpdateBusy
    {
        get => _isUpdateBusy;
        set
        {
            if (SetProperty(ref _isUpdateBusy, value))
            {
                CheckUpdatesCommand.RaiseCanExecuteChanged();
                InstallUpdateCommand.RaiseCanExecuteChanged();
            }
        }
    }

    private string _updateBannerText = string.Empty;
    public string UpdateBannerText { get => _updateBannerText; set => SetProperty(ref _updateBannerText, value); }

    private string _updateStatusText = "Автообновление через GitHub Releases";
    public string UpdateStatusText { get => _updateStatusText; set => SetProperty(ref _updateStatusText, value); }

    private string? _latestDownloadUrl;

    public RelayCommand CheckUpdatesCommand { get; }
    public RelayCommand InstallUpdateCommand { get; }
    public RelayCommand RefreshNinjaCommand { get; }
    public RelayCommand ReloadMetadataCommand { get; }
    public RelayCommand SaveSettingsCommand { get; }
    public RelayCommand RunSandboxCommand { get; }
    public RelayCommand PresetUniqueCommand { get; }
    public RelayCommand PresetWeaponCommand { get; }
    public RelayCommand PresetHelmetCommand { get; }
    public RelayCommand PresetRuneCommand { get; }
    public RelayCommand PresetRuAmuletCommand { get; }
    public RelayCommand ReopenHistoryCommand { get; }

    public void OpenSettingsTab()
    {
        SelectedTabIndex = 3;
    }

    public void SyncFromLoadedServices()
    {
        _isSyncingFromServices = true;
        try
        {
            if (_metadata.Leagues.Count > 0)
            {
                var preservedLeague = !string.IsNullOrWhiteSpace(_league) ? _league : _config.League;
                var incoming = _metadata.Leagues
                    .Select(l => l.Id)
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();

                if (incoming.Count > 0)
                {
                    // Never call AvailableLeagues.Clear() when items match — and even when updating, keep _isSyncingFromServices=true
                    // so WPF ComboBox TwoWay SelectedItem can NEVER null out League or trigger a save/refresh loop!
                    if (!AvailableLeagues.SequenceEqual(incoming, StringComparer.Ordinal))
                    {
                        AvailableLeagues.Clear();
                        foreach (var id in incoming)
                            AvailableLeagues.Add(id);
                    }

                    var resolvedLeague = incoming.Contains(preservedLeague, StringComparer.Ordinal)
                        ? preservedLeague
                        : incoming[0];

                    _league = resolvedLeague;
                    OnPropertyChanged(nameof(League));

                    if (!string.Equals(_config.League, resolvedLeague, StringComparison.Ordinal))
                    {
                        _config.League = resolvedLeague;
                        _config.SaveBackgroundDebounced(_configPath);
                    }
                }
            }

            var snap = _ninja.Snapshot;
            var updatedText = snap.FetchedUtc != default
                ? $" · обн. {snap.FetchedUtc.ToLocalTime():HH:mm}"
                : string.Empty;
            MetadataStatus = $"Готово · {_metadata.StatusSummary} · Курсов poe.ninja: {snap.AllQuotes.Count}{updatedText}";
            RateBanner = $"1 Divine = {snap.ExaltedPerDivine:0.#} Exalted = {snap.ChaosPerDivine:0.#} Chaos";

            // Defer allocating 2,500+ NinjaQuoteRowVm view-models until the user actually opens Tab 1 ("Курсы poe.ninja"),
            // avoiding UI-thread allocations and GC pressure during startup and 30-minute background refreshes!
            if (!ReferenceEquals(snap, _builtQuotesSnapshot))
                _quotesDirty = true;

            if (SelectedTabIndex == 1)
                RebuildFilteredQuotes();
            else
                EconomyCountText = $"{snap.AllQuotes.Count} курсов";
        }
        finally
        {
            _isSyncingFromServices = false;
        }
    }

    public void AddHistory(HistoryEntry entry)
    {
        if (History.Count > 0 && History[0].Title == entry.Title && History[0].SummaryPrice == entry.SummaryPrice)
            return;

        History.Insert(0, entry);
        while (History.Count > 25)
            History.RemoveAt(History.Count - 1);
    }

    public async Task RefreshNinjaAsync(bool force)
    {
        MetadataStatus = "Обновление курсов poe.ninja PoE 2...";
        await _ninja.RefreshAsync(League, forceRefresh: force);
        SyncFromLoadedServices();
    }

    public async Task ReloadMetadataAsync()
    {
        MetadataStatus = "Перезагрузка базы статов Trade2...";
        await _metadata.InitializeAsync(forceRefresh: true);
        await _ninja.RefreshAsync(League, forceRefresh: true);
        SyncFromLoadedServices();
    }

    private void ApplyLiveSettingsToConfig(bool saveToDisk)
    {
        var effectiveLeague = string.IsNullOrWhiteSpace(League) ? _config.League : League;
        var leagueChanged = !string.IsNullOrWhiteSpace(effectiveLeague) &&
                            !string.Equals(_config.League, effectiveLeague, StringComparison.Ordinal);
        _config.League = effectiveLeague;
        _config.ListingStatus = ListingStatus;
        _config.DefaultMinRollRatio = MinRollPct / 100.0;
        _config.CoreCurrency = CoreCurrency;
        _config.DefaultCurrencyFilter = SelectedDefaultCurrencyOption?.Value;
        _config.SmartInitialSearch = SmartInitialSearch;
        _config.LockedInitialSearch = LockedInitialSearch;
        _config.DefaultAllModsSelected = DefaultAllModsSelected;
        _config.AlwaysShowModTiers = AlwaysShowModTiers;
        _config.ActivateStockFilter = ActivateStockFilter;
        _config.CollapseListingsByAccount = CollapseByAccount;
        _config.SearchByCategorySlotForRares = SearchByCategorySlotForRares;
        _config.AllowCtrlDOutsideGame = AllowCtrlDOutsideGame;
        _config.AutoHoverPriceBadge = false; // Safety invariant: zero background Ctrl auto-spam
        _config.EnableCtrlWheelStashScroll = EnableCtrlWheelStashScroll;
        _config.EnableHideoutCommand = EnableHideoutCommand;
        _config.EnableMapCheckCard = EnableMapCheckCard;
        _config.KeepOverlayWhileCtrlHeld = KeepOverlayWhileCtrlHeld;
        _config.UiScale = UiScale;
        _config.UpdateGitHubRepo = string.IsNullOrWhiteSpace(UpdateGitHubRepo) ? "sashawin3211/ExilePulse2" : UpdateGitHubRepo.Trim();
        _config.AutoCheckUpdatesOnStartup = AutoCheckUpdatesOnStartup;
        _config.AutoInstallUpdatesOnStartup = AutoInstallUpdatesOnStartup;

        if (saveToDisk)
            _config.SaveBackgroundDebounced(_configPath);

        if (leagueChanged)
            _ = RefreshNinjaAsync(true);
    }

    public void SaveSettings()
    {
        ApplyLiveSettingsToConfig(saveToDisk: false);
        _config.PoeSessId = PoeSessId;
        _config.Save(_configPath);
        SettingsSavedToast = $"Сохранено ({DateTime.Now:HH:mm:ss})";
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(bool manual)
    {
        if (IsUpdateBusy)
            return new UpdateCheckResult { IsUpdateAvailable = HasUpdateAvailable };

        IsUpdateBusy = true;
        if (manual)
            UpdateStatusText = "Проверка релизов на GitHub...";

        try
        {
            var res = await _updateService.CheckForUpdateAsync(_config.UpdateGitHubRepo);
            if (!string.IsNullOrEmpty(res.ErrorMessage))
            {
                HasUpdateAvailable = false;
                _latestDownloadUrl = null;
                UpdateStatusText = res.ErrorMessage;
                return res;
            }

            if (res.IsUpdateAvailable && !string.IsNullOrEmpty(res.DownloadUrl))
            {
                HasUpdateAvailable = true;
                _latestDownloadUrl = res.DownloadUrl;
                UpdateBannerText = res.LatestTag;
                var sizeText = FormatAssetSize(res.AssetSizeBytes);
                UpdateStatusText = $"Доступна новая версия {res.LatestTag}{sizeText}";
            }
            else
            {
                HasUpdateAvailable = false;
                _latestDownloadUrl = null;
                UpdateBannerText = string.Empty;
                UpdateStatusText = $"Установлена актуальная версия ({CurrentVersionText})";
            }

            return res;
        }
        finally
        {
            IsUpdateBusy = false;
        }
    }

    public static string FormatAssetSize(long bytes)
    {
        if (bytes <= 0)
            return string.Empty;

        if (bytes < 1024 * 1024)
            return $" ({Math.Max(1.0, bytes / 1024.0):0} КБ)";

        return $" ({bytes / (1024.0 * 1024.0):0.#} МБ)";
    }

    public async Task DownloadAndInstallUpdateAsync()
    {
        if (IsUpdateBusy || string.IsNullOrEmpty(_latestDownloadUrl))
            return;

        IsUpdateBusy = true;
        UpdateStatusText = "Скачивание обновления 0%...";
        UpdateBannerText = "0%";

        try
        {
            var progress = new Progress<int>(pct =>
            {
                UpdateStatusText = $"Скачивание обновления {pct}%...";
                UpdateBannerText = $"{pct}%";
            });

            var (tempRoot, stagedDir) = await _updateService.DownloadAndStageUpdateAsync(_latestDownloadUrl, progress);
            UpdateStatusText = "Распаковано — перезапуск ExilePulse...";
            var targetDir = AppDomain.CurrentDomain.BaseDirectory;
            _updateService.LaunchUpdaterScriptAndShutdown(
                tempRoot,
                stagedDir,
                targetDir,
                () => _onAppShutdownRequested?.Invoke());
        }
        catch (Exception ex)
        {
            UpdateStatusText = $"Ошибка обновления: {ex.Message}";
            IsUpdateBusy = false;
        }
    }

    private void RebuildFilteredQuotes()
    {
        var snap = _ninja.Snapshot;
        if (!ReferenceEquals(snap, _builtQuotesSnapshot))
        {
            var prebuilt = new List<NinjaQuoteRowVm>(snap.AllQuotes.Count);
            foreach (var item in snap.AllQuotes)
                prebuilt.Add(new NinjaQuoteRowVm(item));
            _allQuoteRows = prebuilt;
            _builtQuotesSnapshot = snap;
        }

        _quotesDirty = false;
        var q = EconomySearchQuery.Trim();
        if (string.IsNullOrEmpty(q))
        {
            FilteredQuotes = _allQuoteRows;
            EconomyCountText = $"Показано: {_allQuoteRows.Count}";
            return;
        }

        var matched = new List<NinjaQuoteRowVm>(_allQuoteRows.Count);
        foreach (var row in _allQuoteRows)
        {
            if (row.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                row.Category.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                matched.Add(row);
            }
        }

        FilteredQuotes = matched;
        EconomyCountText = $"Найдено: {matched.Count} из {_allQuoteRows.Count}";
    }

    private void LoadPresetAndRun(string text)
    {
        SandboxText = text;
        _onTestItemInOverlay(text);
    }

    private const string SampleUniqueAstramentis =
        """
        Item Class: Amulets
        Rarity: Unique
        Astramentis
        Stellar Amulet
        --------
        Requirements:
        Level: 20
        --------
        Item Level: 75
        --------
        +7 to all Attributes (implicit)
        --------
        +92 to all Attributes
        -4 Physical Damage taken from Attack Hits
        """;

    private const string SampleRareQuarterstaff =
        """
        Item Class: Quarterstaves
        Rarity: Rare
        Storm Pillar
        Gothic Quarterstaff
        --------
        Quality: +20% (augmented)
        Physical Damage: 210-390 (augmented)
        Elemental Damage: 45-92 (augmented)
        Critical Hit Chance: 12.50% (augmented)
        Attacks per Second: 1.68 (augmented)
        --------
        Requirements:
        Level: 72
        Dex: 105
        Int: 105
        --------
        Sockets: S S
        --------
        Item Level: 82
        --------
        +15% to Critical Damage Bonus (rune)
        --------
        142% increased Physical Damage
        Adds 24 to 48 Physical Damage
        Adds 45 to 92 Lightning Damage
        +3.50% to Critical Hit Chance
        22% increased Attack Speed
        +4 to Level of all Attack Skills
        """;

    private const string SampleRareHelmet =
        """
        Item Class: Helmets
        Rarity: Rare
        Crown of Ash
        Kamasan Tiara
        --------
        Quality: +20% (augmented)
        Energy Shield: 312 (augmented)
        --------
        Requirements:
        Level: 75
        Int: 128
        --------
        Item Level: 81
        --------
        +112 to maximum Energy Shield
        78% increased Energy Shield
        +88 to maximum Life
        +38% to Fire Resistance
        +41% to Cold Resistance
        +24% increased Rarity of Items found
        """;

    private const string SampleIronRune =
        """
        Item Class: Socketable
        Rarity: Currency
        Greater Iron Rune
        --------
        Stack Size: 4/10
        --------
        Martial Weapon: 25% increased Physical Damage
        Armour: 25% increased Armour, Evasion and Energy Shield
        """;

    private const string SampleRuAmulet =
        """
        Класс предмета: Амулеты
        Редкость: Редкий
        Сияние Предков
        Амулет с янтарём
        --------
        Уровень предмета: 80
        --------
        +28 к силе (собственное)
        --------
        +42 к духу
        +94 к максимуму здоровья
        +38% к сопротивлению огню
        +33% к сопротивлению холоду
        """;
}
