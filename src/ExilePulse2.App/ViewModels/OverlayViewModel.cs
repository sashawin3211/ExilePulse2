using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Media;
using ExilePulse2.App.Themes;
using ExilePulse2.Core.Models;
using ExilePulse2.Core.Parsing;
using ExilePulse2.Core.Services;
using WpfBrush = System.Windows.Media.Brush;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;

namespace ExilePulse2.App.ViewModels;

public sealed record DivineConversionRowVm(string DivLabel, string ExaltLabel, string ChaosLabel);

public sealed record CurrencyOptionVm(string? Value, string Label);

public sealed class EditableFilterChipVm : ObservableBase
{
    private readonly Action _onChanged;
    private bool _suppress;

    public EditableFilterChipVm(string name, bool hasMax, Action onChanged)
    {
        Name = name;
        HasMax = hasMax;
        _onChanged = onChanged;
        ToggleActiveCommand = new RelayCommand(() => IsActive = !IsActive);
    }

    public string Name { get; }
    public bool HasMax { get; }
    public RelayCommand ToggleActiveCommand { get; }

    private bool _isVisible;
    public bool IsVisible { get => _isVisible; set => SetProperty(ref _isVisible, value); }

    private bool _isActive;
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (SetProperty(ref _isActive, value) && !_suppress)
                _onChanged();
        }
    }

    private string _minText = string.Empty;
    public string MinText
    {
        get => _minText;
        set
        {
            if (SetProperty(ref _minText, value))
            {
                if (!_suppress)
                {
                    if (!string.IsNullOrWhiteSpace(value) && !_isActive)
                    {
                        _suppress = true;
                        IsActive = true;
                        _suppress = false;
                    }
                    _onChanged();
                }
            }
        }
    }

    private string _maxText = string.Empty;
    public string MaxText
    {
        get => _maxText;
        set
        {
            if (SetProperty(ref _maxText, value))
            {
                if (!_suppress)
                {
                    if (!string.IsNullOrWhiteSpace(value) && !_isActive)
                    {
                        _suppress = true;
                        IsActive = true;
                        _suppress = false;
                    }
                    _onChanged();
                }
            }
        }
    }

    public double? MinDouble => ParseNullableDouble(MinText);
    public double? MaxDouble => ParseNullableDouble(MaxText);
    public int? MinInt => MinDouble.HasValue ? (int)Math.Round(MinDouble.Value) : null;
    public int? MaxInt => MaxDouble.HasValue ? (int)Math.Round(MaxDouble.Value) : null;

    public void ConfigureSilent(bool visible, bool active, double? min, double? max = null)
    {
        _suppress = true;
        IsVisible = visible;
        IsActive = active;
        MinText = min.HasValue ? FormatNum(min.Value) : string.Empty;
        MaxText = max.HasValue ? FormatNum(max.Value) : string.Empty;
        _suppress = false;
    }

    public void ClearInput(bool isMin)
    {
        if (isMin)
        {
            MinText = string.Empty;
            if (string.IsNullOrWhiteSpace(MaxText))
                IsActive = false;
        }
        else
        {
            MaxText = string.Empty;
        }
    }

    public void BumpValue(bool isMin, double delta)
    {
        if (isMin)
        {
            var cur = MinDouble ?? 0;
            MinText = FormatNum(Math.Max(0, cur + delta));
        }
        else if (HasMax)
        {
            var cur = MaxDouble ?? MinDouble ?? 0;
            MaxText = FormatNum(Math.Max(0, cur + delta));
        }
    }

    private static string FormatNum(double v) =>
        Math.Abs(v - Math.Round(v)) < 0.001
            ? ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture)
            : v.ToString("0.#", CultureInfo.InvariantCulture);

    private static double? ParseNullableDouble(string s)
    {
        if (string.IsNullOrWhiteSpace(s))
            return null;
        return double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            ? d
            : null;
    }
}

public sealed class ModFilterItemVm : ObservableBase
{
    private readonly ParsedItemMod _model;
    private readonly Action _onEdited;
    private readonly bool _alwaysShowTiers;
    private bool _suppressNotification;

    public ParsedItemMod Model => _model;

    public ModFilterItemVm(ParsedItemMod model, bool alwaysShowTiers, Action onEdited)
    {
        _model = model;
        _alwaysShowTiers = alwaysShowTiers;
        _onEdited = onEdited;
        _isChecked = model.IsChecked;
        _filterMinText = model.FilterMin.HasValue ? FormatNum(model.FilterMin.Value) : string.Empty;
        _filterMaxText = model.FilterMax.HasValue ? FormatNum(model.FilterMax.Value) : string.Empty;
        ToggleFracturedCommand = new RelayCommand(() => IsFractured = !IsFractured);
        ToggleCheckedCommand = new RelayCommand(() =>
        {
            if (IsMatched)
                IsChecked = !IsChecked;
        });
    }

    public RelayCommand ToggleFracturedCommand { get; }
    public RelayCommand ToggleCheckedCommand { get; }

    private bool _isChecked;
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (SetProperty(ref _isChecked, value))
            {
                _model.IsChecked = value;
                if (!_suppressNotification)
                    _onEdited();
            }
        }
    }

    private string _filterMinText;
    public string FilterMinText
    {
        get => _filterMinText;
        set
        {
            if (SetProperty(ref _filterMinText, value))
            {
                _model.FilterMin = ParseNullableDouble(value);
                if (!_suppressNotification)
                    _onEdited();
            }
        }
    }

    private string _filterMaxText;
    public string FilterMaxText
    {
        get => _filterMaxText;
        set
        {
            if (SetProperty(ref _filterMaxText, value))
            {
                _model.FilterMax = ParseNullableDouble(value);
                if (!_suppressNotification)
                    _onEdited();
            }
        }
    }

    public string CleanText => _model.CleanText;
    public bool IsHiddenByDefault => _model.IsHiddenByDefault;
    public string? HiddenReason => _model.HiddenReason;
    public bool IsUnscalable => _model.IsUnscalable;
    public bool IsMatched => _model.MatchedStat != null;
    public double MatchOpacity => IsMatched ? 1.0 : 0.48;
    public bool CanToggleFractured => _model.CanToggleFractured;
    public bool IsOriginallyFractured => _model.IsOriginallyFractured;

    public bool IsVariantTag => !IsMatched ? false : (_model.MatchedStat?.Id.Contains('|', StringComparison.Ordinal) ?? false);

    public string DomainLabel => IsVariantTag ? "VARIANT" : _model.DomainLabel;
    public string DomainLabelLower => IsVariantTag ? "variant" : _model.DomainLabel.ToLowerInvariant();
    public bool ShowDomainBadge => IsVariantTag || _model.Domain != ModDomain.Explicit;

    public string ModRowTooltip
    {
        get
        {
            var parts = new List<string>(3) { DomainLabel };
            if (!string.IsNullOrEmpty(TierTag))
                parts.Add(TierTag);
            if (HasRollValue)
                parts.Add($"roll {RollValueText}");
            return string.Join(" · ", parts);
        }
    }

    public string TierTag => _model.TierTag;
    public int TierNumber
    {
        get
        {
            if (string.IsNullOrEmpty(_model.TierTag))
                return 0;
            var digits = new string(_model.TierTag.Where(char.IsDigit).ToArray());
            return int.TryParse(digits, out var t) ? t : 0;
        }
    }

    public bool ShowTierPill => !string.IsNullOrEmpty(_model.TierTag) && (_alwaysShowTiers || TierNumber is 1 or 2);

    public WpfBrush TierBgBrush => AppleThemeManager.IsLight
        ? TierNumber switch
        {
            1 => new SolidColorBrush(WpfColor.FromRgb(255, 240, 194)),
            2 => WpfBrushes.Transparent,
            _ => new SolidColorBrush(WpfColor.FromRgb(235, 235, 240))
        }
        : TierNumber switch
        {
            1 => new SolidColorBrush(WpfColor.FromRgb(236, 201, 75)),
            2 => WpfBrushes.Transparent,
            _ => new SolidColorBrush(WpfColor.FromRgb(74, 85, 104))
        };

    public WpfBrush TierBorderBrush => AppleThemeManager.IsLight
        ? TierNumber switch
        {
            1 => new SolidColorBrush(WpfColor.FromRgb(230, 167, 0)),
            2 => new SolidColorBrush(WpfColor.FromRgb(204, 148, 0)),
            _ => new SolidColorBrush(WpfColor.FromRgb(210, 210, 215))
        }
        : TierNumber switch
        {
            1 => new SolidColorBrush(WpfColor.FromRgb(236, 201, 75)),
            2 => new SolidColorBrush(WpfColor.FromRgb(236, 201, 75)),
            _ => new SolidColorBrush(WpfColor.FromRgb(113, 128, 150))
        };

    public WpfBrush TierFgBrush => AppleThemeManager.IsLight
        ? TierNumber switch
        {
            1 => new SolidColorBrush(WpfColor.FromRgb(138, 75, 0)),
            2 => new SolidColorBrush(WpfColor.FromRgb(154, 78, 0)),
            _ => new SolidColorBrush(WpfColor.FromRgb(81, 81, 84))
        }
        : TierNumber switch
        {
            1 => new SolidColorBrush(WpfColor.FromRgb(26, 32, 44)),
            2 => new SolidColorBrush(WpfColor.FromRgb(236, 201, 75)),
            _ => new SolidColorBrush(WpfColor.FromRgb(226, 232, 240))
        };

    public string FracturedToolTip => _model.IsOriginallyFractured
        ? "На предмете этот мод Fractured — нажми [F], чтобы искать как Fractured-базу"
        : "Нажми [F], чтобы переключить Explicit ↔ Fractured";

    public WpfBrush FracturedPillBorder => AppleThemeManager.IsLight
        ? (_model.Domain == ModDomain.Fractured
            ? new SolidColorBrush(WpfColor.FromRgb(230, 167, 0))
            : _model.IsOriginallyFractured
                ? new SolidColorBrush(WpfColor.FromRgb(217, 155, 0))
                : new SolidColorBrush(WpfColor.FromRgb(210, 210, 215)))
        : (_model.Domain == ModDomain.Fractured
            ? new SolidColorBrush(WpfColor.FromRgb(236, 201, 75))
            : _model.IsOriginallyFractured
                ? new SolidColorBrush(WpfColor.FromRgb(214, 158, 46))
                : new SolidColorBrush(WpfColor.FromRgb(74, 85, 104)));

    public WpfBrush FracturedPillBackground => AppleThemeManager.IsLight
        ? (_model.Domain == ModDomain.Fractured
            ? new SolidColorBrush(WpfColor.FromRgb(255, 240, 194))
            : new SolidColorBrush(WpfColor.FromRgb(245, 245, 247)))
        : (_model.Domain == ModDomain.Fractured
            ? new SolidColorBrush(WpfColor.FromRgb(116, 66, 16))
            : new SolidColorBrush(WpfColor.FromRgb(26, 32, 44)));

    public WpfBrush FracturedPillForeground => AppleThemeManager.IsLight
        ? (_model.Domain == ModDomain.Fractured || _model.IsOriginallyFractured
            ? new SolidColorBrush(WpfColor.FromRgb(138, 75, 0))
            : new SolidColorBrush(WpfColor.FromRgb(110, 110, 115)))
        : (_model.Domain == ModDomain.Fractured
            ? new SolidColorBrush(WpfColor.FromRgb(254, 240, 138))
            : _model.IsOriginallyFractured
                ? new SolidColorBrush(WpfColor.FromRgb(236, 201, 75))
                : new SolidColorBrush(WpfColor.FromRgb(160, 174, 192)));

    public bool IsFractured
    {
        get => _model.Domain == ModDomain.Fractured;
        set
        {
            if (_model.Domain == ModDomain.Fractured == value)
                return;

            if (_model.ToggleFractured(value))
            {
                OnPropertyChanged();
                OnPropertyChanged(nameof(DomainLabel));
                OnPropertyChanged(nameof(DomainLabelLower));
                OnPropertyChanged(nameof(ShowDomainBadge));
                OnPropertyChanged(nameof(ModRowTooltip));
                OnPropertyChanged(nameof(DomainBadgeBrush));
                OnPropertyChanged(nameof(DomainBadgeFgBrush));
                OnPropertyChanged(nameof(FracturedPillBorder));
                OnPropertyChanged(nameof(FracturedPillBackground));
                OnPropertyChanged(nameof(FracturedPillForeground));

                if (value && !_isChecked)
                {
                    _suppressNotification = true;
                    IsChecked = true;
                    _suppressNotification = false;
                }
                _onEdited();
            }
        }
    }

    public string RollValueText => _model.Values.Count switch
    {
        0 => string.Empty,
        1 => FormatNum(_model.Values[0]),
        _ => $"{FormatNum(_model.Values[0])}-{FormatNum(_model.Values[1])}"
    };
    public bool HasRollValue => _model.Values.Count > 0;

    public WpfBrush DomainBadgeBrush
    {
        get
        {
            if (AppleThemeManager.IsLight)
            {
                if (IsVariantTag)
                    return new SolidColorBrush(WpfColor.FromRgb(255, 240, 217));
                return _model.Domain switch
                {
                    ModDomain.Implicit => new SolidColorBrush(WpfColor.FromRgb(232, 240, 254)),
                    ModDomain.Fractured => new SolidColorBrush(WpfColor.FromRgb(255, 240, 194)),
                    ModDomain.Desecrated => new SolidColorBrush(WpfColor.FromRgb(227, 247, 236)),
                    ModDomain.Crafted or ModDomain.Rune => new SolidColorBrush(WpfColor.FromRgb(229, 241, 255)),
                    ModDomain.Enchant or ModDomain.Sanctum or ModDomain.Skill => new SolidColorBrush(WpfColor.FromRgb(243, 232, 255)),
                    ModDomain.Pseudo => new SolidColorBrush(WpfColor.FromRgb(235, 235, 240)),
                    _ => WpfBrushes.Transparent
                };
            }

            if (IsVariantTag)
                return new SolidColorBrush(WpfColor.FromRgb(64, 48, 22));

            return _model.Domain switch
            {
                ModDomain.Implicit => new SolidColorBrush(WpfColor.FromRgb(28, 44, 78)),
                ModDomain.Fractured => new SolidColorBrush(WpfColor.FromRgb(236, 201, 75)),
                ModDomain.Desecrated => new SolidColorBrush(WpfColor.FromRgb(22, 62, 42)),
                ModDomain.Crafted or ModDomain.Rune => new SolidColorBrush(WpfColor.FromRgb(24, 58, 96)),
                ModDomain.Enchant or ModDomain.Sanctum or ModDomain.Skill => new SolidColorBrush(WpfColor.FromRgb(62, 38, 86)),
                ModDomain.Pseudo => new SolidColorBrush(WpfColor.FromRgb(56, 56, 62)),
                _ => WpfBrushes.Transparent
            };
        }
    }

    public WpfBrush DomainBadgeFgBrush
    {
        get
        {
            if (AppleThemeManager.IsLight)
            {
                if (IsVariantTag)
                    return new SolidColorBrush(WpfColor.FromRgb(154, 78, 0));
                return _model.Domain switch
                {
                    ModDomain.Implicit => new SolidColorBrush(WpfColor.FromRgb(29, 78, 216)),
                    ModDomain.Fractured => new SolidColorBrush(WpfColor.FromRgb(138, 75, 0)),
                    ModDomain.Desecrated => new SolidColorBrush(WpfColor.FromRgb(20, 108, 59)),
                    ModDomain.Crafted or ModDomain.Rune => new SolidColorBrush(WpfColor.FromRgb(0, 91, 181)),
                    ModDomain.Enchant or ModDomain.Sanctum or ModDomain.Skill => new SolidColorBrush(WpfColor.FromRgb(110, 44, 168)),
                    ModDomain.Pseudo => new SolidColorBrush(WpfColor.FromRgb(81, 81, 84)),
                    _ => new SolidColorBrush(WpfColor.FromRgb(110, 110, 115))
                };
            }

            if (IsVariantTag)
                return new SolidColorBrush(WpfColor.FromRgb(255, 214, 102));

            return _model.Domain switch
            {
                ModDomain.Implicit => new SolidColorBrush(WpfColor.FromRgb(147, 197, 253)),
                ModDomain.Fractured => new SolidColorBrush(WpfColor.FromRgb(20, 20, 24)),
                ModDomain.Desecrated => new SolidColorBrush(WpfColor.FromRgb(110, 231, 160)),
                ModDomain.Crafted or ModDomain.Rune => new SolidColorBrush(WpfColor.FromRgb(120, 194, 255)),
                ModDomain.Enchant or ModDomain.Sanctum or ModDomain.Skill => new SolidColorBrush(WpfColor.FromRgb(216, 180, 254)),
                ModDomain.Pseudo => new SolidColorBrush(WpfColor.FromRgb(209, 209, 214)),
                _ => new SolidColorBrush(WpfColor.FromRgb(142, 142, 147))
            };
        }
    }

    public void RefreshThemeBrushes()
    {
        OnPropertyChanged(nameof(TierBgBrush));
        OnPropertyChanged(nameof(TierBorderBrush));
        OnPropertyChanged(nameof(TierFgBrush));
        OnPropertyChanged(nameof(FracturedPillBorder));
        OnPropertyChanged(nameof(FracturedPillBackground));
        OnPropertyChanged(nameof(FracturedPillForeground));
        OnPropertyChanged(nameof(DomainBadgeBrush));
        OnPropertyChanged(nameof(DomainBadgeFgBrush));
    }

    public void SetCheckedSilent(bool check)
    {
        _suppressNotification = true;
        IsChecked = check && IsMatched;
        _suppressNotification = false;
    }

    public void SetFilterMinSilent(double? minVal)
    {
        _suppressNotification = true;
        FilterMinText = minVal.HasValue ? FormatNum(minVal.Value) : string.Empty;
        _suppressNotification = false;
    }

    public void SetFilterMaxSilent(double? maxVal)
    {
        _suppressNotification = true;
        FilterMaxText = maxVal.HasValue ? FormatNum(maxVal.Value) : string.Empty;
        _suppressNotification = false;
    }

    public void ClearInput(bool isMin)
    {
        if (isMin)
            FilterMinText = string.Empty;
        else
            FilterMaxText = string.Empty;
    }

    public void BumpBound(bool isMin, double delta)
    {
        if (!IsMatched)
            return;

        if (isMin)
        {
            var cur = _model.FilterMin ?? (_model.Values.Count > 0 ? Math.Floor(_model.Values[0]) : 0);
            FilterMinText = FormatNum(cur + delta);
        }
        else
        {
            var cur = _model.FilterMax ?? (_model.Values.Count > 0 ? Math.Ceiling(_model.Values[0]) : 0);
            FilterMaxText = FormatNum(cur + delta);
        }
    }

    private static string FormatNum(double v) =>
        Math.Abs(v - Math.Round(v)) < 0.001
            ? ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture)
            : v.ToString("0.#", CultureInfo.InvariantCulture);

    private static double? ParseNullableDouble(string s)
    {
        if (string.IsNullOrWhiteSpace(s))
            return null;
        return double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    }
}

public sealed class TradeListingRowVm
{
    public TradeListingRow Model { get; }

    public TradeListingRowVm(TradeListingRow row) => Model = row;

    public string PriceDisplay => Model.PriceDisplay;
    public string DisplayPrice =>
        Model.CurrencyId.Equals("exalted", StringComparison.OrdinalIgnoreCase) ||
        Model.CurrencyId.Equals("divine", StringComparison.OrdinalIgnoreCase) ||
        Model.ExaltedEquivalent <= 0
            ? Model.PriceDisplay
            : $"{Model.PriceDisplay} ({Model.ExaltedEquivalent:0.#} ex)";
    public string AmountText => Model.PriceAmount.ToString("0.##", CultureInfo.InvariantCulture);
    public string CurrencyShortText => Model.CurrencyId.ToLowerInvariant() switch
    {
        "divine" => "div",
        "exalted" => "ex",
        "chaos" => "c",
        "annul" => "annul",
        _ => Model.CurrencyLabel
    };
    public string AltExaltHint =>
        Model.CurrencyId.Equals("exalted", StringComparison.OrdinalIgnoreCase) ||
        Model.CurrencyId.Equals("divine", StringComparison.OrdinalIgnoreCase) ||
        Model.ExaltedEquivalent <= 0
            ? string.Empty
            : $"({Model.ExaltedEquivalent:0.#} ex)";
    public bool HasAltExaltHint => !string.IsNullOrEmpty(AltExaltHint);
    public string CurrencyIconUri => Model.CurrencyId.ToLowerInvariant() switch
    {
        "divine" => "pack://application:,,,/ExilePulse2;component/Assets/divine.png",
        "chaos" => "pack://application:,,,/ExilePulse2;component/Assets/chaos.png",
        "annul" => "pack://application:,,,/ExilePulse2;component/Assets/annul.png",
        _ => "pack://application:,,,/ExilePulse2;component/Assets/exa.png"
    };
    public bool HasKnownOrbIcon => Model.CurrencyId.ToLowerInvariant() is "divine" or "exalted" or "chaos" or "annul";
    public string ItemLevelCell => Model.ItemLevel > 0 ? Model.ItemLevel.ToString(CultureInfo.InvariantCulture) : "—";
    public string QualityCell => Model.Quality > 0 ? $"{Model.Quality}%" : string.Empty;
    public WpfBrush StatusDotBrush => Model.IsInstantBuyout
        ? (AppleThemeManager.IsLight
            ? new SolidColorBrush(WpfColor.FromRgb(30, 130, 76))
            : new SolidColorBrush(WpfColor.FromRgb(48, 209, 88)))
        : (AppleThemeManager.IsLight
            ? new SolidColorBrush(WpfColor.FromRgb(0, 113, 227))
            : new SolidColorBrush(WpfColor.FromRgb(10, 132, 255)));
    public string StatusTooltip => Model.IsInstantBuyout
        ? (Model.GoldFee > 0 ? $"Instant buyout ({Model.GoldFee:N0}g)" : "Instant buyout")
        : "Online";
    public string RowTooltip =>
        $"{DisplayPrice} · {BuyoutBadge}" +
        (string.IsNullOrEmpty(ItemMeta) ? string.Empty : $"\n{ItemMeta}") +
        (Model.ModLines.Count > 0 ? "\n" + string.Join("\n", Model.ModLines) : string.Empty) +
        "\n\nКлик — скопировать виспер";
    public WpfBrush PriceColorBrush => AppleThemeManager.IsLight
        ? Model.CurrencyId.ToLowerInvariant() switch
        {
            "divine" => new SolidColorBrush(WpfColor.FromRgb(158, 90, 0)),
            "chaos" => new SolidColorBrush(WpfColor.FromRgb(178, 80, 0)),
            _ => new SolidColorBrush(WpfColor.FromRgb(29, 29, 31))
        }
        : Model.CurrencyId.ToLowerInvariant() switch
        {
            "divine" => new SolidColorBrush(WpfColor.FromRgb(255, 214, 10)),
            "chaos" => new SolidColorBrush(WpfColor.FromRgb(255, 159, 10)),
            _ => new SolidColorBrush(WpfColor.FromRgb(245, 245, 247))
        };
    public string BuyoutBadge => Model.IsInstantBuyout ? (Model.GoldFee > 0 ? $"⚡ {Model.GoldFee:N0}g" : "⚡ Instant") : "Онлайн";
    public WpfBrush BuyoutBadgeBrush => Model.IsInstantBuyout
        ? new SolidColorBrush(WpfColor.FromRgb(30, 130, 76))
        : new SolidColorBrush(WpfColor.FromRgb(74, 85, 104));
    public string SellerAccount => Model.SellerAccount;
    public string AgeText => Model.AgeText;
    public string ItemMeta =>
        (Model.ItemLevel > 0 ? $"iLvl {Model.ItemLevel}" : string.Empty) +
        (Model.Quality > 0 ? $"{(Model.ItemLevel > 0 ? " · " : "")}Q {Model.Quality}%" : string.Empty) +
        (Model.Corrupted ? " · Corrupted" : string.Empty);
    public string ModSummary => Model.ModLines.Count > 0 ? string.Join("  |  ", Model.ModLines.Take(4)) : string.Empty;
    public bool IsOutlier => Model.IsPriceFixOutlier;
    public double RowOpacity => Model.IsPriceFixOutlier ? 0.52 : 1.0;
}

public sealed class ExchangeOfferRowVm
{
    public ExchangeOfferRow Model { get; }

    public ExchangeOfferRowVm(ExchangeOfferRow model) => Model = model;

    public string UnitPriceText => Model.UnitPrice.ToString("0.####", CultureInfo.InvariantCulture);
    public string ExchangeAmountText => Model.ExchangeAmount.ToString("0.##", CultureInfo.InvariantCulture);
    public string ItemAmountText => Model.ItemAmount.ToString("0.##", CultureInfo.InvariantCulture);
    public string RatioText => $"{ExchangeAmountText} / {ItemAmountText}";
    public string StockText => Model.Stock.ToString(CultureInfo.InvariantCulture);
    public string FulfillText => Model.IsStockLow ? $"⚠ {Model.FulfillableCount}" : Model.FulfillableCount.ToString(CultureInfo.InvariantCulture);
    public string AgeText => Model.AgeText;
    public string SellerText => !string.IsNullOrWhiteSpace(Model.SellerIgn) ? Model.SellerIgn : Model.SellerAccount;

    public WpfBrush StatusDotBrush => Model.AccountStatus switch
    {
        "online" => new SolidColorBrush(WpfColor.FromRgb(244, 114, 182)), // pink-400 (EE2 online)
        "afk" => new SolidColorBrush(WpfColor.FromRgb(249, 115, 22)),    // orange-500 (EE2 afk)
        _ => new SolidColorBrush(WpfColor.FromRgb(220, 38, 38))           // red-600 (offline)
    };
}

public sealed class RuneshapeRowVm : ObservableBase
{
    public RuneshapeRewardRow Model { get; private set; }

    public RuneshapeRowVm(RuneshapeRewardRow model) => Model = model;

    public void UpdateModel(RuneshapeRewardRow updated)
    {
        Model = updated;
        OnPropertyChanged(nameof(RewardLabel));
        OnPropertyChanged(nameof(PriceSummary));
        OnPropertyChanged(nameof(IsTopPick));
        OnPropertyChanged(nameof(RowBackground));
        OnPropertyChanged(nameof(RowBorder));
        OnPropertyChanged(nameof(PriceBrush));
    }

    public string RowIndexLabel => $"#{Model.RowNumber}";
    public string RewardLabel => Model.GemLevel > 0
        ? Model.ItemName
        : (Model.Quantity > 1 || (!Model.IsSpecialNonCurrency && Model.Quote != null)
            ? $"{Model.Quantity}x {Model.ItemName}"
            : Model.ItemName);
    public string PriceSummary => Model.StatusNote;
    public bool IsTopPick => Model.IsTopPick;

    public WpfBrush RowBackground => Model.IsTopPick
        ? new SolidColorBrush(WpfColor.FromRgb(20, 42, 34))
        : new SolidColorBrush(WpfColor.FromRgb(26, 32, 44));

    public WpfBrush RowBorder => Model.IsTopPick
        ? new SolidColorBrush(WpfColor.FromRgb(34, 197, 94))
        : new SolidColorBrush(WpfColor.FromRgb(74, 85, 104));

    public WpfBrush PriceBrush => AppleThemeManager.IsLight
        ? (Model.IsTopPick
            ? new SolidColorBrush(WpfColor.FromRgb(30, 130, 76))
            : Model.IsSpecialNonCurrency
                ? new SolidColorBrush(WpfColor.FromRgb(178, 80, 0))
                : new SolidColorBrush(WpfColor.FromRgb(29, 29, 31)))
        : (Model.IsTopPick
            ? new SolidColorBrush(WpfColor.FromRgb(48, 209, 88))
            : Model.IsSpecialNonCurrency
                ? new SolidColorBrush(WpfColor.FromRgb(255, 159, 10))
                : new SolidColorBrush(WpfColor.FromRgb(245, 245, 247)));
}

public sealed class MapCheckTagVm
{
    public MapCheckTag Model { get; }
    public MapCheckTagVm(MapCheckTag tag) => Model = tag;

    public string Label => Model.IsWarning ? $"! {Model.Label}" : $"+ {Model.Label.TrimStart('+')}";
    public WpfBrush Background => AppleThemeManager.IsLight
        ? (Model.IsWarning
            ? new SolidColorBrush(WpfColor.FromRgb(255, 235, 234))
            : new SolidColorBrush(WpfColor.FromRgb(227, 247, 236)))
        : (Model.IsWarning
            ? new SolidColorBrush(WpfColor.FromRgb(64, 24, 26))
            : new SolidColorBrush(WpfColor.FromRgb(20, 52, 34)));
    public WpfBrush Border => AppleThemeManager.IsLight
        ? (Model.IsWarning
            ? new SolidColorBrush(WpfColor.FromRgb(255, 148, 142))
            : new SolidColorBrush(WpfColor.FromRgb(126, 217, 160)))
        : (Model.IsWarning
            ? new SolidColorBrush(WpfColor.FromRgb(255, 69, 58))
            : new SolidColorBrush(WpfColor.FromRgb(48, 209, 88)));
    public WpfBrush Foreground => AppleThemeManager.IsLight
        ? (Model.IsWarning
            ? new SolidColorBrush(WpfColor.FromRgb(215, 0, 21))
            : new SolidColorBrush(WpfColor.FromRgb(20, 108, 59)))
        : (Model.IsWarning
            ? new SolidColorBrush(WpfColor.FromRgb(255, 180, 174))
            : new SolidColorBrush(WpfColor.FromRgb(134, 239, 172)));
}

public sealed class OverlayViewModel : ObservableBase
{
    private readonly AppConfig _config;
    private readonly TradeMetadataService _metadata;
    private readonly PoeNinjaExchangeService _ninja;
    private readonly Poe2TradeApiClient _tradeClient;
    private readonly Action<HistoryEntry> _onHistoryRecorded;
    private readonly Action _onCloseRequested;

    private ParsedPoe2Item? _currentItem;
    private TradePriceCheckResult? _currentResult;
    private TradeExchangeResult? _currentExchangeResult;
    private CancellationTokenSource? _debounceTimerCts;
    private CancellationTokenSource? _debounceCts;
    private CancellationTokenSource? _runeshapeGemCts;
    private bool _suppressAutoSearch;
    private int _searchSeq;

    public int SearchDebounceMs { get; set; } = 3000;

    private bool _hasPendingSearch;
    public bool HasPendingSearch
    {
        get => _hasPendingSearch;
        private set => SetProperty(ref _hasPendingSearch, value);
    }

    public OverlayViewModel(
        AppConfig config,
        TradeMetadataService metadata,
        PoeNinjaExchangeService ninja,
        Poe2TradeApiClient tradeClient,
        Action<HistoryEntry> onHistoryRecorded,
        Action onCloseRequested)
    {
        _config = config;
        _metadata = metadata;
        _ninja = ninja;
        _tradeClient = tradeClient;
        _onHistoryRecorded = onHistoryRecorded;
        _onCloseRequested = onCloseRequested;

        IlvlChip = new EditableFilterChipVm("iLvl", hasMax: true, ScheduleSearch);
        QualityChip = new EditableFilterChipVm("Q", hasMax: false, ScheduleSearch);
        SocketsChip = new EditableFilterChipVm("Sockets", hasMax: false, OnSocketsChipChanged);
        DpsChip = new EditableFilterChipVm("DPS", hasMax: false, ScheduleSearch);
        PdpsChip = new EditableFilterChipVm("pDPS", hasMax: false, ScheduleSearch);
        EdpsChip = new EditableFilterChipVm("eDPS", hasMax: false, ScheduleSearch);
        ArmourChip = new EditableFilterChipVm("AR", hasMax: false, ScheduleSearch);
        EvasionChip = new EditableFilterChipVm("EV", hasMax: false, ScheduleSearch);
        EsChip = new EditableFilterChipVm("ES", hasMax: false, ScheduleSearch);
        SpiritChip = new EditableFilterChipVm("Spirit", hasMax: false, ScheduleSearch);
        WaystoneChip = new EditableFilterChipVm("Tier", hasMax: false, ScheduleSearch);
        GemLevelChip = new EditableFilterChipVm("Gem Lvl", hasMax: false, ScheduleSearch);
        StockChip = new EditableFilterChipVm("Stock", hasMax: false, ScheduleSearch);

        PresetSmartCommand = new RelayCommand(ApplySmartPreset);
        PresetAllCommand = new RelayCommand(ApplyAllPreset);
        PresetBaseCommand = new RelayCommand(ApplyBaseOnlyPreset);
        RollCustomCommand = new RelayCommand(() => ApplyRollTolerance(Math.Clamp(_config.DefaultMinRollRatio, 0.50, 1.00)));
        Roll10Command = new RelayCommand(() => ApplyRollTolerance(0.90));
        Roll15Command = new RelayCommand(() => ApplyRollTolerance(0.85));
        RollExactCommand = new RelayCommand(() => ApplyRollTolerance(1.00));
        CycleCorruptedCommand = new RelayCommand(CycleCorruptedFilter);
        ToggleFilterNameCommand = new RelayCommand(ToggleFilterNameMode);
        CycleRarityFilterCommand = new RelayCommand(CycleRarityFilter);
        ToggleMirroredCommand = new RelayCommand(ToggleMirroredFilter);
        ToggleSanctifiedCommand = new RelayCommand(ToggleSanctifiedFilter);
        ToggleModsExpandedCommand = new RelayCommand(() => IsModsExpanded = !IsModsExpanded);
        ToggleShowHiddenModsCommand = new RelayCommand(() => ShowHiddenMods = !ShowHiddenMods);

        SwitchToExchangeModeCommand = new RelayCommand(() => SetTradeMode(useExchange: true));
        SwitchToTradeItemsModeCommand = new RelayCommand(() => SetTradeMode(useExchange: false));
        SelectExchangeExaltedCommand = new RelayCommand(() => SelectExchangeCurrency("exalted"));
        SelectExchangeChaosCommand = new RelayCommand(() => SelectExchangeCurrency("chaos"));
        SelectExchangeDivineCommand = new RelayCommand(() => SelectExchangeCurrency("divine"));
        FilterExaltDivineCommand = new RelayCommand(ApplyExaltDivineFilter);

        SearchNowCommand = new RelayCommand(() => _ = ExecuteSearchAsync());
        LoadMoreCommand = new RelayCommand(() => _ = LoadMoreAsync(), () => CanLoadMore);
        TogglePinCommand = new RelayCommand(() => IsPinned = !IsPinned);
        ToggleAppleThemeCommand = new RelayCommand(() => ToggleAppleThemeRequested?.Invoke());
        OpenSettingsCommand = new RelayCommand(() => OpenSettingsRequested?.Invoke());
        OpenTradeBrowserCommand = new RelayCommand(OpenInTradeBrowser);
        OpenWikiCommand = new RelayCommand(OpenInWiki);
        CloseCommand = new RelayCommand(_onCloseRequested);
        SetStatusAvailableCommand = new RelayCommand(() => SetListingStatus("available"));
        SetStatusSecurableCommand = new RelayCommand(() => SetListingStatus("securable"));
        SetStatusOnlineCommand = new RelayCommand(() => SetListingStatus("online"));
        SetStatusAnyCommand = new RelayCommand(() => SetListingStatus("any"));
    }

    public event Action? OpenSettingsRequested;
    public event Action? ToggleAppleThemeRequested;
    public event Action? ListingStatusChanged;

    public bool IsLightTheme => AppleThemeManager.IsLight;
    public RelayCommand ToggleAppleThemeCommand { get; }

    private bool _isPresetSmart = true;
    public bool IsPresetSmart { get => _isPresetSmart; set => SetProperty(ref _isPresetSmart, value); }

    private bool _isPresetAll;
    public bool IsPresetAll { get => _isPresetAll; set => SetProperty(ref _isPresetAll, value); }

    private bool _isPresetBase;
    public bool IsPresetBase { get => _isPresetBase; set => SetProperty(ref _isPresetBase, value); }

    private bool _hasCustomRollPreset;
    public bool HasCustomRollPreset { get => _hasCustomRollPreset; set => SetProperty(ref _hasCustomRollPreset, value); }

    private string _customRollLabel = "±15%";
    public string CustomRollLabel { get => _customRollLabel; set => SetProperty(ref _customRollLabel, value); }

    private string _customRollTooltip = "Из настроек";
    public string CustomRollTooltip { get => _customRollTooltip; set => SetProperty(ref _customRollTooltip, value); }

    private bool _isRollCustom;
    public bool IsRollCustom { get => _isRollCustom; set => SetProperty(ref _isRollCustom, value); }

    private bool _isRoll10;
    public bool IsRoll10 { get => _isRoll10; set => SetProperty(ref _isRoll10, value); }

    private bool _isRoll15 = true;
    public bool IsRoll15 { get => _isRoll15; set => SetProperty(ref _isRoll15, value); }

    private bool _isRollExact;
    public bool IsRollExact { get => _isRollExact; set => SetProperty(ref _isRollExact, value); }

    private void UpdateRollSegmentFlags(double activeRatio)
    {
        var cfgRatio = Math.Clamp(_config.DefaultMinRollRatio, 0.50, 1.00);
        IsRollExact = Math.Abs(activeRatio - 1.00) < 0.005;
        IsRoll10 = !IsRollExact && Math.Abs(activeRatio - 0.90) < 0.005;
        IsRoll15 = !IsRollExact && !IsRoll10 && Math.Abs(activeRatio - 0.85) < 0.005;

        var isCfgStandard = Math.Abs(cfgRatio - 1.00) < 0.005 ||
                            Math.Abs(cfgRatio - 0.90) < 0.005 ||
                            Math.Abs(cfgRatio - 0.85) < 0.005;
        HasCustomRollPreset = !isCfgStandard;
        var tolPct = (int)Math.Round((1.0 - cfgRatio) * 100.0);
        CustomRollLabel = $"±{tolPct}%";
        CustomRollTooltip = $"{(int)Math.Round(cfgRatio * 100.0)}% от ролла (из настроек)";
        IsRollCustom = HasCustomRollPreset && Math.Abs(activeRatio - cfgRatio) < 0.005;
    }

    private static double ScaleByRollRatio(double value, double ratio) =>
        ratio >= 0.999 ? Math.Floor(value) : Math.Floor(value * ratio);

    public void RefreshThemeBrushes()
    {
        OnPropertyChanged(nameof(IsLightTheme));
        UpdateCorruptedLabel();
        if (_currentItem != null && HasNinjaQuote)
        {
            var isPos = !NinjaTrendText.Contains('-');
            NinjaTrendBrush = AppleThemeManager.IsLight
                ? (isPos ? new SolidColorBrush(WpfColor.FromRgb(30, 130, 76)) : new SolidColorBrush(WpfColor.FromRgb(215, 0, 21)))
                : (isPos ? new SolidColorBrush(WpfColor.FromRgb(48, 209, 88)) : new SolidColorBrush(WpfColor.FromRgb(255, 69, 58)));
        }
        foreach (var m in Mods)
            m.RefreshThemeBrushes();
        var oldListings = Listings.ToList();
        Listings.Clear();
        foreach (var l in oldListings)
            Listings.Add(l);
        var oldOffers = ExchangeOffers.ToList();
        ExchangeOffers.Clear();
        foreach (var o in oldOffers)
            ExchangeOffers.Add(o);
        var oldRows = RuneshapeRows.ToList();
        RuneshapeRows.Clear();
        foreach (var r in oldRows)
            RuneshapeRows.Add(r);
        var oldTags = MapCheckTags.ToList();
        MapCheckTags.Clear();
        foreach (var t in oldTags)
            MapCheckTags.Add(t);
    }

    public EditableFilterChipVm IlvlChip { get; }
    public EditableFilterChipVm QualityChip { get; }
    public EditableFilterChipVm SocketsChip { get; }
    public EditableFilterChipVm DpsChip { get; }
    public EditableFilterChipVm PdpsChip { get; }
    public EditableFilterChipVm EdpsChip { get; }
    public EditableFilterChipVm ArmourChip { get; }
    public EditableFilterChipVm EvasionChip { get; }
    public EditableFilterChipVm EsChip { get; }
    public EditableFilterChipVm SpiritChip { get; }
    public EditableFilterChipVm WaystoneChip { get; }
    public EditableFilterChipVm GemLevelChip { get; }
    public EditableFilterChipVm StockChip { get; }

    public ObservableCollection<ModFilterItemVm> Mods { get; } = new();
    public ObservableCollection<ModFilterItemVm> VisibleMods { get; } = new();
    public ObservableCollection<AugmentEffectLine> AugmentEffects { get; } = new();
    public ObservableCollection<DivineConversionRowVm> DivineConversions { get; } = new();
    public ObservableCollection<PriceBucket> Histogram { get; } = new();
    public ObservableCollection<TradeListingRowVm> Listings { get; } = new();
    public ObservableCollection<ExchangeOfferRowVm> ExchangeOffers { get; } = new();
    public ObservableCollection<RuneshapeRowVm> RuneshapeRows { get; } = new();
    public ObservableCollection<MapCheckTagVm> MapCheckTags { get; } = new();

    public ObservableCollection<string> ListingStatusOptions { get; } = new(["securable", "available", "online", "any"]);
    public ObservableCollection<CurrencyOptionVm> CurrencyFilterOptions { get; } = new(
    [
        new CurrencyOptionVm(null, "Любая"),
        new CurrencyOptionVm("exalted", "Exalted"),
        new CurrencyOptionVm("chaos", "Chaos"),
        new CurrencyOptionVm("divine", "Divine"),
        new CurrencyOptionVm("exalted_divine", "Exalt+Div")
    ]);

    public double UiScale => Math.Clamp(_config.UiScale, 1.0, 2.5);
    public string LeagueTitle => string.IsNullOrWhiteSpace(_config.League) ? "Exiled Exchange 2" : _config.League;

    private string _divineRateText = "⇄ 250 ex · 18 c";
    public string DivineRateText
    {
        get => _divineRateText;
        set
        {
            if (SetProperty(ref _divineRateText, value))
                OnPropertyChanged(nameof(DivineRateNumberText));
        }
    }
    public string DivineRateNumberText => DivineRateText.Replace("⇄", string.Empty).Trim();

    private string _chaosToExaltText = "1 c ≈ 13.9 ex";
    public string ChaosToExaltText
    {
        get => _chaosToExaltText;
        set => SetProperty(ref _chaosToExaltText, value);
    }

    private string _title = "ExilePulse 2";
    public string Title { get => _title; set => SetProperty(ref _title, value); }

    private string _subTitle = string.Empty;
    public string SubTitle { get => _subTitle; set => SetProperty(ref _subTitle, value); }

    private WpfBrush _headerAccentBrush = new SolidColorBrush(WpfColor.FromRgb(212, 175, 106));
    public WpfBrush HeaderAccentBrush { get => _headerAccentBrush; set => SetProperty(ref _headerAccentBrush, value); }

    // FilterName Bar
    private bool _showFilterNameBar;
    public bool ShowFilterNameBar { get => _showFilterNameBar; set => SetProperty(ref _showFilterNameBar, value); }

    private string _filterNameLabel = string.Empty;
    public string FilterNameLabel { get => _filterNameLabel; set => SetProperty(ref _filterNameLabel, value); }

    private bool _canToggleFilterName;
    public bool CanToggleFilterName { get => _canToggleFilterName; set => SetProperty(ref _canToggleFilterName, value); }

    private bool _lockBaseType;
    public bool LockBaseType
    {
        get => _lockBaseType;
        set
        {
            if (SetProperty(ref _lockBaseType, value))
            {
                UpdateFilterNameLabel();
                if (!_suppressAutoSearch)
                    ScheduleSearch();
            }
        }
    }

    private bool? _corruptedState;
    private bool _showCorruptedPill;
    public bool ShowCorruptedPill { get => _showCorruptedPill; set => SetProperty(ref _showCorruptedPill, value); }

    private bool _isCorruptedPillActive;
    public bool IsCorruptedPillActive { get => _isCorruptedPillActive; set => SetProperty(ref _isCorruptedPillActive, value); }

    private string _corruptedStateLabel = "Any";
    public string CorruptedStateLabel { get => _corruptedStateLabel; set => SetProperty(ref _corruptedStateLabel, value); }

    private WpfBrush _corruptedBrush = new SolidColorBrush(WpfColor.FromRgb(160, 174, 192));
    public WpfBrush CorruptedBrush { get => _corruptedBrush; set => SetProperty(ref _corruptedBrush, value); }

    // Rarity / Mirrored / Sanctified logical pills
    private bool _showRarityPill;
    public bool ShowRarityPill { get => _showRarityPill; set => SetProperty(ref _showRarityPill, value); }

    private RarityFilterOption _rarityFilter = RarityFilterOption.Auto;
    public RarityFilterOption RarityFilter
    {
        get => _rarityFilter;
        set
        {
            if (SetProperty(ref _rarityFilter, value))
            {
                UpdateRarityPillUi();
                if (!_suppressAutoSearch)
                    ScheduleSearch();
            }
        }
    }

    private bool _isRarityPillActive;
    public bool IsRarityPillActive { get => _isRarityPillActive; set => SetProperty(ref _isRarityPillActive, value); }

    private string _rarityPillText = "Rarity: Auto";
    public string RarityPillText { get => _rarityPillText; set => SetProperty(ref _rarityPillText, value); }

    private bool _showMirroredPill;
    public bool ShowMirroredPill { get => _showMirroredPill; set => SetProperty(ref _showMirroredPill, value); }

    private bool? _filterMirrored;
    private bool _isMirroredPillActive;
    public bool IsMirroredPillActive { get => _isMirroredPillActive; set => SetProperty(ref _isMirroredPillActive, value); }

    private string _mirroredPillText = "Not Mirrored";
    public string MirroredPillText { get => _mirroredPillText; set => SetProperty(ref _mirroredPillText, value); }

    private bool _showSanctifiedPill;
    public bool ShowSanctifiedPill { get => _showSanctifiedPill; set => SetProperty(ref _showSanctifiedPill, value); }

    private bool? _filterSanctified;
    private bool _isSanctifiedPillActive;
    public bool IsSanctifiedPillActive { get => _isSanctifiedPillActive; set => SetProperty(ref _isSanctifiedPillActive, value); }

    private string _sanctifiedPillText = "Not Sanctified";
    public string SanctifiedPillText { get => _sanctifiedPillText; set => SetProperty(ref _sanctifiedPillText, value); }

    // Socketable effects
    private bool _hasAugmentEffects;
    public bool HasAugmentEffects { get => _hasAugmentEffects; set => SetProperty(ref _hasAugmentEffects, value); }

    // Map check & Metrics
    private bool _hasMapCheck;
    public bool HasMapCheck { get => _hasMapCheck; set => SetProperty(ref _hasMapCheck, value); }

    private string _mapRiskLabel = string.Empty;
    public string MapRiskLabel { get => _mapRiskLabel; set => SetProperty(ref _mapRiskLabel, value); }

    private WpfBrush _mapRiskBrush = WpfBrushes.LightGray;
    public WpfBrush MapRiskBrush { get => _mapRiskBrush; set => SetProperty(ref _mapRiskBrush, value); }

    private string _mapCheckSummary = string.Empty;
    public string MapCheckSummary { get => _mapCheckSummary; set => SetProperty(ref _mapCheckSummary, value); }

    private bool _hasMetricsSummary;
    public bool HasMetricsSummary { get => _hasMetricsSummary; set => SetProperty(ref _hasMetricsSummary, value); }

    private string _metricsSummaryText = string.Empty;
    public string MetricsSummaryText { get => _metricsSummaryText; set => SetProperty(ref _metricsSummaryText, value); }

    // Runeshape OCR
    private bool _hasRuneshapeRows;
    public bool HasRuneshapeRows
    {
        get => _hasRuneshapeRows;
        set
        {
            if (SetProperty(ref _hasRuneshapeRows, value))
                OnPropertyChanged(nameof(HasNormalTradeUi));
        }
    }

    private bool _hasValidItem;
    public bool HasNormalTradeUi => _hasValidItem && !HasRuneshapeRows;

    // PriceTrend & StackValue
    private bool _hasNinjaQuote;
    public bool HasNinjaQuote { get => _hasNinjaQuote; set => SetProperty(ref _hasNinjaQuote, value); }

    private string _ninjaUnitSummary = string.Empty;
    public string NinjaUnitSummary { get => _ninjaUnitSummary; set => SetProperty(ref _ninjaUnitSummary, value); }

    private string _ninjaQuickAmount = string.Empty;
    public string NinjaQuickAmount { get => _ninjaQuickAmount; set => SetProperty(ref _ninjaQuickAmount, value); }

    private string _ninjaQuickIconUri = "pack://application:,,,/ExilePulse2;component/Assets/exa.png";
    public string NinjaQuickIconUri { get => _ninjaQuickIconUri; set => SetProperty(ref _ninjaQuickIconUri, value); }

    private string _ninjaQuickAlt = string.Empty;
    public string NinjaQuickAlt { get => _ninjaQuickAlt; set => SetProperty(ref _ninjaQuickAlt, value); }

    private bool _ninjaHasAlt;
    public bool NinjaHasAlt { get => _ninjaHasAlt; set => SetProperty(ref _ninjaHasAlt, value); }

    private string _ninjaVolumePerHour = string.Empty;
    public string NinjaVolumePerHour { get => _ninjaVolumePerHour; set => SetProperty(ref _ninjaVolumePerHour, value); }

    private bool _hasStackValue;
    public bool HasStackValue { get => _hasStackValue; set => SetProperty(ref _hasStackValue, value); }

    private string _stackHaveText = string.Empty;
    public string StackHaveText { get => _stackHaveText; set => SetProperty(ref _stackHaveText, value); }

    private string _stackFullText = string.Empty;
    public string StackFullText { get => _stackFullText; set => SetProperty(ref _stackFullText, value); }

    private string _ninjaTrendText = string.Empty;
    public string NinjaTrendText { get => _ninjaTrendText; set => SetProperty(ref _ninjaTrendText, value); }

    private WpfBrush _ninjaTrendBrush = WpfBrushes.LightGray;
    public WpfBrush NinjaTrendBrush { get => _ninjaTrendBrush; set => SetProperty(ref _ninjaTrendBrush, value); }

    private PointCollection _sparklinePoints = new();
    public PointCollection SparklinePoints { get => _sparklinePoints; set => SetProperty(ref _sparklinePoints, value); }

    // Mods & Hidden / Unmatched / Collapse state
    private bool _hasMods;
    public bool HasMods { get => _hasMods; set => SetProperty(ref _hasMods, value); }

    private bool _isModsExpanded = true;
    public bool IsModsExpanded
    {
        get => _isModsExpanded;
        set
        {
            if (SetProperty(ref _isModsExpanded, value))
                OnPropertyChanged(nameof(ModsToggleLabel));
        }
    }

    public string ModsToggleLabel
    {
        get
        {
            var selected = Mods.Count(m => m.IsChecked);
            var total = Mods.Count;
            var baseTxt = selected > 0 ? $"Моды {selected}/{total}" : "Моды (0)";
            return IsModsExpanded ? $"{baseTxt} ▲" : $"{baseTxt} ▼";
        }
    }

    private bool _showHiddenMods;
    public bool ShowHiddenMods
    {
        get => _showHiddenMods;
        set
        {
            if (SetProperty(ref _showHiddenMods, value))
                RebuildVisibleMods();
        }
    }

    private int _hiddenModsCount;
    public int HiddenModsCount
    {
        get => _hiddenModsCount;
        set
        {
            if (SetProperty(ref _hiddenModsCount, value))
            {
                OnPropertyChanged(nameof(HasHiddenMods));
                OnPropertyChanged(nameof(ShowHiddenButtonText));
            }
        }
    }

    public bool HasHiddenMods => HiddenModsCount > 0;
    public string ShowHiddenButtonText => ShowHiddenMods
        ? $"Скрыть фиксированные ({HiddenModsCount})"
        : $"Показать скрытые ({HiddenModsCount})";

    private int _unmatchedModsCount;
    public int UnmatchedModsCount
    {
        get => _unmatchedModsCount;
        set
        {
            if (SetProperty(ref _unmatchedModsCount, value))
            {
                OnPropertyChanged(nameof(HasUnmatchedMods));
                OnPropertyChanged(nameof(UnmatchedModsNotice));
            }
        }
    }

    public bool HasUnmatchedMods => UnmatchedModsCount > 0;
    public string UnmatchedModsNotice => $"Не сопоставлено модов: {UnmatchedModsCount}";

    // Trade Mode Switcher (Exchange Bulk vs Trade2 Item Listing)
    private bool _canUseExchangeMode;
    public bool CanUseExchangeMode { get => _canUseExchangeMode; set => SetProperty(ref _canUseExchangeMode, value); }

    private bool _isExchangeMode;
    public bool IsExchangeMode
    {
        get => _isExchangeMode;
        set
        {
            if (SetProperty(ref _isExchangeMode, value))
            {
                OnPropertyChanged(nameof(IsItemTradeMode));
                OnPropertyChanged(nameof(ShowExchangeTable));
                OnPropertyChanged(nameof(ShowItemTradeTable));
            }
        }
    }

    public bool IsItemTradeMode => !IsExchangeMode;
    public bool ShowExchangeTable => HasNormalTradeUi && IsExchangeMode;
    public bool ShowItemTradeTable => HasNormalTradeUi && !IsExchangeMode;

    private string _selectedExchangeCurrency = "exalted";
    public string SelectedExchangeCurrency
    {
        get => _selectedExchangeCurrency;
        set
        {
            if (SetProperty(ref _selectedExchangeCurrency, value))
            {
                OnPropertyChanged(nameof(IsExchangeExaltedSelected));
                OnPropertyChanged(nameof(IsExchangeChaosSelected));
                OnPropertyChanged(nameof(IsExchangeDivineSelected));
                OnPropertyChanged(nameof(ExchangeRateColumnHeader));
                PopulateExchangeOffersForSelectedBucket();
            }
        }
    }

    public bool IsExchangeExaltedSelected => SelectedExchangeCurrency == "exalted";
    public bool IsExchangeChaosSelected => SelectedExchangeCurrency == "chaos";
    public bool IsExchangeDivineSelected => SelectedExchangeCurrency == "divine";

    public string ExchangeRateColumnHeader => SelectedExchangeCurrency switch
    {
        "chaos" => "chaos / шт",
        "divine" => "div / шт",
        _ => "exalt / шт"
    };

    private string _exchangeExaltedTabLabel = "Exalted (0)";
    public string ExchangeExaltedTabLabel { get => _exchangeExaltedTabLabel; set => SetProperty(ref _exchangeExaltedTabLabel, value); }

    private string _exchangeChaosTabLabel = "Chaos (0)";
    public string ExchangeChaosTabLabel { get => _exchangeChaosTabLabel; set => SetProperty(ref _exchangeChaosTabLabel, value); }

    private string _exchangeDivineTabLabel = "Divine (0)";
    public string ExchangeDivineTabLabel { get => _exchangeDivineTabLabel; set => SetProperty(ref _exchangeDivineTabLabel, value); }

    private string _exchangeExaltedCount = "0";
    public string ExchangeExaltedCount { get => _exchangeExaltedCount; set => SetProperty(ref _exchangeExaltedCount, value); }

    private string _exchangeChaosCount = "0";
    public string ExchangeChaosCount { get => _exchangeChaosCount; set => SetProperty(ref _exchangeChaosCount, value); }

    private string _exchangeDivineCount = "0";
    public string ExchangeDivineCount { get => _exchangeDivineCount; set => SetProperty(ref _exchangeDivineCount, value); }

    private bool _hasExchangeExalted = true;
    public bool HasExchangeExalted { get => _hasExchangeExalted; set => SetProperty(ref _hasExchangeExalted, value); }

    private bool _hasExchangeChaos = true;
    public bool HasExchangeChaos { get => _hasExchangeChaos; set => SetProperty(ref _hasExchangeChaos, value); }

    private bool _hasExchangeDivine = true;
    public bool HasExchangeDivine { get => _hasExchangeDivine; set => SetProperty(ref _hasExchangeDivine, value); }

    // Status & Currency Filter
    private string _listingStatus = "securable";
    public string ListingStatus
    {
        get => _listingStatus;
        set
        {
            if (SetProperty(ref _listingStatus, value))
            {
                OnPropertyChanged(nameof(IsStatusAvailable));
                OnPropertyChanged(nameof(IsStatusSecurable));
                OnPropertyChanged(nameof(IsStatusOnline));
                OnPropertyChanged(nameof(IsStatusAny));
                OnPropertyChanged(nameof(ListingStatusDisplay));
                OnPropertyChanged(nameof(StatusSecurableMenuLabel));
                OnPropertyChanged(nameof(StatusAvailableMenuLabel));
                OnPropertyChanged(nameof(StatusOnlineMenuLabel));
                OnPropertyChanged(nameof(StatusAnyMenuLabel));
                if (!_suppressAutoSearch)
                    _ = ExecuteSearchAsync();
            }
        }
    }

    public bool IsStatusAvailable => ListingStatus == "available";
    public bool IsStatusSecurable => ListingStatus == "securable";
    public bool IsStatusOnline => ListingStatus == "online";
    public bool IsStatusAny => ListingStatus == "any";

    public string ListingStatusDisplay => ListingStatus switch
    {
        "securable" => "⚡ Instant",
        "available" => "Inst+Onl",
        "online" => "Online",
        "any" => "Offline",
        _ => "⚡ Instant"
    };

    public string StatusSecurableMenuLabel => IsStatusSecurable ? "✓  ⚡ Instant (только выкуп)" : "    ⚡ Instant (только выкуп)";
    public string StatusAvailableMenuLabel => IsStatusAvailable ? "✓  Instant + Online" : "    Instant + Online";
    public string StatusOnlineMenuLabel => IsStatusOnline ? "✓  Online (в сети)" : "    Online (в сети)";
    public string StatusAnyMenuLabel => IsStatusAny ? "✓  Any / Offline (все)" : "    Any / Offline (все)";

    private CurrencyOptionVm _selectedCurrencyFilterOption = null!;
    public CurrencyOptionVm SelectedCurrencyFilterOption
    {
        get => _selectedCurrencyFilterOption;
        set
        {
            if (SetProperty(ref _selectedCurrencyFilterOption, value) && !_suppressAutoSearch)
                _ = ExecuteSearchAsync();
        }
    }

    // Price Summary, Matched Count, Price-Fix Warning, Loading, Pinned
    private bool _isPinned;
    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (SetProperty(ref _isPinned, value))
                OnPropertyChanged(nameof(PinLabel));
        }
    }

    public string PinLabel => IsPinned ? "📌 Закреп." : "📌";

    private bool _isLoading;
    public bool IsLoading { get => _isLoading; set => SetProperty(ref _isLoading, value); }

    private int _matchedTotal;
    public int MatchedTotal { get => _matchedTotal; set => SetProperty(ref _matchedTotal, value); }

    private bool _isLikelyPriceFixed;
    public bool IsLikelyPriceFixed { get => _isLikelyPriceFixed; set => SetProperty(ref _isLikelyPriceFixed, value); }

    private string _floorPriceText = "—";
    public string FloorPriceText { get => _floorPriceText; set => SetProperty(ref _floorPriceText, value); }

    private string _medianPriceText = string.Empty;
    public string MedianPriceText { get => _medianPriceText; set => SetProperty(ref _medianPriceText, value); }

    private string _confidenceText = string.Empty;
    public string ConfidenceText { get => _confidenceText; set => SetProperty(ref _confidenceText, value); }

    private string _timingStatusText = string.Empty;
    public string TimingStatusText { get => _timingStatusText; set => SetProperty(ref _timingStatusText, value); }

    private string _errorBanner = string.Empty;
    public string ErrorBanner
    {
        get => _errorBanner;
        set
        {
            if (SetProperty(ref _errorBanner, value))
                OnPropertyChanged(nameof(HasErrorBanner));
        }
    }
    public bool HasErrorBanner => !string.IsNullOrEmpty(ErrorBanner);

    private bool _canLoadMore;
    public bool CanLoadMore
    {
        get => _canLoadMore;
        set
        {
            if (SetProperty(ref _canLoadMore, value))
                ((RelayCommand)LoadMoreCommand).RaiseCanExecuteChanged();
        }
    }

    public RelayCommand PresetSmartCommand { get; }
    public RelayCommand PresetAllCommand { get; }
    public RelayCommand PresetBaseCommand { get; }
    public RelayCommand RollCustomCommand { get; }
    public RelayCommand Roll10Command { get; }
    public RelayCommand Roll15Command { get; }
    public RelayCommand RollExactCommand { get; }
    public RelayCommand CycleCorruptedCommand { get; }
    public RelayCommand ToggleFilterNameCommand { get; }
    public RelayCommand CycleRarityFilterCommand { get; }
    public RelayCommand ToggleMirroredCommand { get; }
    public RelayCommand ToggleSanctifiedCommand { get; }
    public RelayCommand ToggleModsExpandedCommand { get; }
    public RelayCommand ToggleShowHiddenModsCommand { get; }
    public RelayCommand SwitchToExchangeModeCommand { get; }
    public RelayCommand SwitchToTradeItemsModeCommand { get; }
    public RelayCommand SelectExchangeExaltedCommand { get; }
    public RelayCommand SelectExchangeChaosCommand { get; }
    public RelayCommand SelectExchangeDivineCommand { get; }
    public RelayCommand FilterExaltDivineCommand { get; }
    public RelayCommand SearchNowCommand { get; }
    public RelayCommand LoadMoreCommand { get; }
    public RelayCommand TogglePinCommand { get; }
    public RelayCommand OpenSettingsCommand { get; }
    public RelayCommand OpenTradeBrowserCommand { get; }
    public RelayCommand OpenWikiCommand { get; }
    public RelayCommand CloseCommand { get; }
    public RelayCommand SetStatusAvailableCommand { get; }
    public RelayCommand SetStatusSecurableCommand { get; }
    public RelayCommand SetStatusOnlineCommand { get; }
    public RelayCommand SetStatusAnyCommand { get; }

    public async Task LoadItemAsync(ParsedPoe2Item item, bool forcePinned)
    {
        OnPropertyChanged(nameof(UiScale));
        OnPropertyChanged(nameof(LeagueTitle));
        RefreshDivineRatePopover();

        _debounceTimerCts?.Cancel();
        _debounceCts?.Cancel();
        _runeshapeGemCts?.Cancel();
        HasPendingSearch = false;
        _suppressAutoSearch = true;

        _currentItem = item;
        _currentResult = null;
        _currentExchangeResult = null;
        IsPinned = forcePinned;
        ListingStatus = ListingStatusOptions.Contains(_config.ListingStatus) ? _config.ListingStatus : "securable";
        SelectedCurrencyFilterOption = CurrencyFilterOptions.FirstOrDefault(o =>
            string.Equals(o.Value, _config.DefaultCurrencyFilter, StringComparison.OrdinalIgnoreCase)) ?? CurrencyFilterOptions[0];

        Mods.Clear();
        VisibleMods.Clear();
        AugmentEffects.Clear();
        Histogram.Clear();
        Listings.Clear();
        ExchangeOffers.Clear();
        RuneshapeRows.Clear();
        MapCheckTags.Clear();

        HasMapCheck = false;
        HasMetricsSummary = false;
        HasAugmentEffects = false;
        HasRuneshapeRows = false;
        HasStackValue = false;
        IsLikelyPriceFixed = false;
        MatchedTotal = 0;
        ShowHiddenMods = false;
        IsModsExpanded = true;
        _hasValidItem = item.IsValid;
        OnPropertyChanged(nameof(HasNormalTradeUi));
        OnPropertyChanged(nameof(ShowExchangeTable));
        OnPropertyChanged(nameof(ShowItemTradeTable));
        ErrorBanner = string.Empty;
        CanLoadMore = false;

        if (!item.IsValid)
        {
            ShowFilterNameBar = false;
            ShowRarityPill = false;
            ShowCorruptedPill = false;
            ShowMirroredPill = false;
            ShowSanctifiedPill = false;
            CanUseExchangeMode = false;
            IsExchangeMode = false;
            HideAllFilterChips();

            Title = "Предмет не распознан";
            SubTitle = item.ParseError ?? "Скопируй предмет PoE 2 в буфер (Ctrl+C)";
            HeaderAccentBrush = new SolidColorBrush(WpfColor.FromRgb(185, 28, 28));
            HasMods = false;
            HiddenModsCount = 0;
            UnmatchedModsCount = 0;
            HasNinjaQuote = false;
            FloorPriceText = "—";
            MedianPriceText = string.Empty;
            ConfidenceText = string.Empty;
            _suppressAutoSearch = false;
            return;
        }

        Title = item.DisplayTitle;
        var subParts = new List<string> { item.Rarity.ToString() };
        if (!string.IsNullOrWhiteSpace(item.ItemClassRaw)) subParts.Add(item.ItemClassRaw);
        if (item.ItemLevel > 0) subParts.Add($"iLvl {item.ItemLevel}");
        if (item.Quality > 0) subParts.Add($"+{item.Quality}%");
        if (item.WaystoneTier > 0) subParts.Add($"Tier {item.WaystoneTier}");
        if (item.Corrupted) subParts.Add("Corrupted");
        SubTitle = string.Join(" · ", subParts);

        HeaderAccentBrush = item.Rarity switch
        {
            Poe2ItemRarity.Unique => new SolidColorBrush(WpfColor.FromRgb(175, 96, 37)),
            Poe2ItemRarity.Rare => new SolidColorBrush(WpfColor.FromRgb(255, 255, 119)),
            Poe2ItemRarity.Magic => new SolidColorBrush(WpfColor.FromRgb(136, 136, 255)),
            Poe2ItemRarity.Gem => new SolidColorBrush(WpfColor.FromRgb(27, 162, 155)),
            Poe2ItemRarity.Currency => new SolidColorBrush(WpfColor.FromRgb(214, 186, 138)),
            _ => new SolidColorBrush(WpfColor.FromRgb(200, 200, 200))
        };

        UpdateMetricsAndMapCheck(item);
        UpdateAugmentEffects(item);

        // FilterName Bar (Base/Category toggle + Corrupted)
        ShowFilterNameBar = true;
        CanToggleFilterName = item.Rarity is Poe2ItemRarity.Rare or Poe2ItemRarity.Magic &&
                              !string.IsNullOrWhiteSpace(item.TradeCategory);
        _lockBaseType = item.Rarity switch
        {
            Poe2ItemRarity.Rare or Poe2ItemRarity.Magic => !_config.SearchByCategorySlotForRares,
            _ => true
        };
        OnPropertyChanged(nameof(LockBaseType));
        UpdateFilterNameLabel();

        // Filter chips (EE2 FilterBtnNumeric / FilterBtnLogical)
        // Auto-enable iLvl on Normal crafting bases / Normal blank Tablets (iLvl >= 78) and Logbooks (monster area level),
        // NOT on already-rolled Magic/Rare Tablets where iLvl >= 82 artificially filters out 95% of identical T1 rolled Tablets!
        var isNormalBaseOrTablet = item.Rarity == Poe2ItemRarity.Normal && !item.IsCurrencyOrExchange;
        var showIlvl = item.ItemLevel > 0 && !item.IsCurrencyOrExchange && item.Rarity != Poe2ItemRarity.Gem;
        var activeIlvl = (item.TradeCategory == "map.logbook" && item.ItemLevel >= 78) ||
                         (isNormalBaseOrTablet && item.ItemLevel >= (item.TradeCategory == "map.tablet" ? 78 : 80));
        IlvlChip.ConfigureSilent(showIlvl, activeIlvl, item.ItemLevel > 0 ? item.ItemLevel : null, null);

        QualityChip.ConfigureSilent(
            item.Quality > 0 && !item.IsCurrencyOrExchange,
            item.Rarity == Poe2ItemRarity.Gem && item.Quality >= 15,
            item.Quality > 0 ? item.Quality : null);

        var normalMaxSockets = ItemCategoryMapper.GetNormalMaxAugmentSockets(item.TradeCategory, item.EffectiveSearchName);
        var isOverSocketedEquipment = item.Rarity != Poe2ItemRarity.Gem &&
                                      !item.IsCurrencyOrExchange &&
                                      item.Metrics.AugmentSockets > normalMaxSockets &&
                                      (normalMaxSockets > 0 || item.Metrics.AugmentSockets > 0);
        if (item.Rarity == Poe2ItemRarity.Gem)
        {
            SocketsChip.ConfigureSilent(
                item.Metrics.AugmentSockets > 0,
                item.Metrics.AugmentSockets >= 4,
                item.Metrics.AugmentSockets > 0 ? item.Metrics.AugmentSockets : null);
        }
        else
        {
            var showSockets = !item.IsCurrencyOrExchange && (item.Metrics.AugmentSockets > 0 || normalMaxSockets > 0);
            var autoEnableSockets = isOverSocketedEquipment ||
                                    (item.IsExceptional && item.Metrics.AugmentSockets >= 2) ||
                                    (item.Corrupted && normalMaxSockets > 0 && item.Metrics.AugmentSockets >= Math.Max(2, normalMaxSockets));
            var defaultSocketMin = item.Metrics.AugmentSockets > 0
                ? item.Metrics.AugmentSockets
                : (normalMaxSockets > 0 ? normalMaxSockets + 1 : (int?)null);
            SocketsChip.ConfigureSilent(showSockets, autoEnableSockets, defaultSocketMin);

            if (isOverSocketedEquipment && !item.Corrupted &&
                item.Rarity is Poe2ItemRarity.Normal or Poe2ItemRarity.Magic &&
                item.ItemLevel >= 78 && showIlvl)
            {
                IlvlChip.ConfigureSilent(true, true, item.ItemLevel, null);
            }
        }

        // Exiled Exchange 2 Corrupted filter parity:
        // Modifiable wearable equipment defaults to "Not Corrupted" (false) when uncorrupted so bricked Vaal items
        // (especially cheap corrupted 2-3 socket items!) never undercut uncorrupted crafting bases / gear.
        ShowCorruptedPill = !item.IsCurrencyOrExchange;
        var isModifiableSocketableGear = !item.IsCurrencyOrExchange &&
                                         !item.Unmodifiable &&
                                         item.Rarity != Poe2ItemRarity.Gem &&
                                         (normalMaxSockets > 0 || isOverSocketedEquipment ||
                                          (ItemCategoryMapper.IsEquipmentCategory(item.TradeCategory) &&
                                           item.TradeCategory is not ("jewel" or "sanctum.relic")));
        _corruptedState = item.Corrupted
            ? true
            : (isModifiableSocketableGear ? false : null);
        UpdateCorruptedLabel();

        var rollRatio = Math.Clamp(_config.DefaultMinRollRatio, 0.50, 1.00);

        // Exiled Exchange 2 weapon DPS filter parity:
        // - Predominantly physical weapons (pDPS / DPS >= 0.67 with < 15% eDPS) filter by pDPS so cheap tri-ele weapons don't undercut physical bases!
        // - Predominantly elemental weapons (eDPS / DPS >= 0.67 with > 25 eDPS) filter by both Total DPS and eDPS so cheap physical weapons don't undercut ele bases!
        // - Hybrid / Chaos weapons filter by Total DPS (and show pDPS / eDPS chips right alongside for 1-click toggling).
        var isRareOrMagicWeapon = item.Metrics.HasWeaponDps && item.Rarity is Poe2ItemRarity.Rare or Poe2ItemRarity.Magic;
        var physShare = item.Metrics.HasWeaponDps ? (item.Metrics.PhysicalDps / item.Metrics.TotalDps) : 0.0;
        var eleShare = item.Metrics.HasWeaponDps ? (item.Metrics.ElementalDps / item.Metrics.TotalDps) : 0.0;
        var preferPdpsOverTotal = isRareOrMagicWeapon && physShare >= 0.67 && eleShare < 0.15 && item.Metrics.PhysicalDps > 25;
        var autoEnableEdps = isRareOrMagicWeapon && eleShare >= 0.67 && item.Metrics.ElementalDps > 25;

        DpsChip.ConfigureSilent(
            item.Metrics.HasWeaponDps,
            isRareOrMagicWeapon && !preferPdpsOverTotal,
            item.Metrics.HasWeaponDps ? ScaleByRollRatio(item.Metrics.TotalDps, rollRatio) : null);

        PdpsChip.ConfigureSilent(
            item.Metrics.PhysicalDps > 25,
            preferPdpsOverTotal,
            item.Metrics.PhysicalDps > 25 ? ScaleByRollRatio(item.Metrics.PhysicalDps, rollRatio) : null);

        EdpsChip.ConfigureSilent(
            item.Metrics.ElementalDps > 25,
            autoEnableEdps,
            item.Metrics.ElementalDps > 25 ? ScaleByRollRatio(item.Metrics.ElementalDps, rollRatio) : null);

        ArmourChip.ConfigureSilent(
            item.Metrics.Armour > 40,
            item.Rarity == Poe2ItemRarity.Rare && !isOverSocketedEquipment && item.Metrics.Armour >= 250,
            item.Metrics.Armour > 40 ? (int)ScaleByRollRatio(item.Metrics.Armour, rollRatio) : null);

        EvasionChip.ConfigureSilent(
            item.Metrics.Evasion > 40,
            item.Rarity == Poe2ItemRarity.Rare && !isOverSocketedEquipment && item.Metrics.Evasion >= 250,
            item.Metrics.Evasion > 40 ? (int)ScaleByRollRatio(item.Metrics.Evasion, rollRatio) : null);

        EsChip.ConfigureSilent(
            item.Metrics.EnergyShield > 20,
            item.Rarity == Poe2ItemRarity.Rare && !isOverSocketedEquipment && item.Metrics.EnergyShield >= 100,
            item.Metrics.EnergyShield > 20 ? (int)ScaleByRollRatio(item.Metrics.EnergyShield, rollRatio) : null);

        SpiritChip.ConfigureSilent(
            item.Metrics.Spirit > 0,
            item.Metrics.Spirit >= 25 && item.Rarity == Poe2ItemRarity.Rare,
            item.Metrics.Spirit > 0 ? (int)ScaleByRollRatio(item.Metrics.Spirit, rollRatio) : null);

        WaystoneChip.ConfigureSilent(
            item.WaystoneTier > 0,
            item.WaystoneTier > 0,
            item.WaystoneTier > 0 ? item.WaystoneTier : null);

        GemLevelChip.ConfigureSilent(
            item.GemLevel > 0,
            item.GemLevel >= 18 || item.Rarity == Poe2ItemRarity.Gem,
            item.GemLevel > 0 ? item.GemLevel : null);

        StockChip.ConfigureSilent(
            item.StackSize > 1 || item.IsCurrencyOrExchange,
            _config.ActivateStockFilter && item.StackSize > 1,
            item.StackSize > 1 ? item.StackSize : null);

        // Rarity pill (shown & enabled by default for Normal Delirium Tablet iLvl 80, Normal/Magic items, etc.)
        if (!item.IsCurrencyOrExchange && item.Rarity is Poe2ItemRarity.Normal or Poe2ItemRarity.Magic or Poe2ItemRarity.Rare)
        {
            ShowRarityPill = true;
            _rarityFilter = item.Rarity switch
            {
                Poe2ItemRarity.Normal => RarityFilterOption.Normal,
                Poe2ItemRarity.Magic => RarityFilterOption.Magic,
                _ => RarityFilterOption.NonUnique
            };
        }
        else if (item.Rarity == Poe2ItemRarity.Unique && item.IsFoil)
        {
            ShowRarityPill = true;
            _rarityFilter = RarityFilterOption.UniqueFoil;
        }
        else
        {
            ShowRarityPill = false;
            _rarityFilter = RarityFilterOption.Auto;
        }
        OnPropertyChanged(nameof(RarityFilter));
        UpdateRarityPillUi();

        // Mirrored & Sanctified pills
        ShowMirroredPill = !item.IsCurrencyOrExchange && item.Rarity != Poe2ItemRarity.Gem;
        _filterMirrored = item.Mirrored ? true : null;
        UpdateMirroredPillUi();

        ShowSanctifiedPill = item.Sanctified || (!item.IsCurrencyOrExchange && item.Rarity is Poe2ItemRarity.Rare or Poe2ItemRarity.Unique);
        _filterSanctified = item.Sanctified ? true : null;
        UpdateSanctifiedPillUi();

        // Mod rows
        var unmatchedCount = 0;
        foreach (var m in item.Mods)
        {
            if (_config.DefaultAllModsSelected && m.MatchedStat != null && !m.IsHiddenByDefault && !m.IsSynthesizedPseudo)
                m.IsChecked = true;
            if (m.MatchedStat == null)
                unmatchedCount++;
            Mods.Add(new ModFilterItemVm(m, _config.AlwaysShowModTiers, OnModFilterEdited));
        }

        UnmatchedModsCount = unmatchedCount;
        HasMods = Mods.Count > 0;
        IsPresetSmart = !_config.DefaultAllModsSelected;
        IsPresetAll = _config.DefaultAllModsSelected;
        IsPresetBase = false;
        UpdateRollSegmentFlags(rollRatio);
        RebuildVisibleMods();
        OnPropertyChanged(nameof(ModsToggleLabel));

        // 0ms Instant Exchange Quote via poe.ninja PoE 2
        if (_ninja.TryGetInstantQuote(item, out var quote))
        {
            HasNinjaQuote = true;
            var stackMult = Math.Max(1, item.StackSize);
            NinjaUnitSummary = $"1×  →  {quote.ExaltedValue:0.##} ex  |  {quote.DivineValue:0.###} div  |  {quote.ChaosValue:0.##} c";
            if (quote.DivineValue >= 0.85)
            {
                NinjaQuickAmount = quote.DivineValue.ToString("0.##", CultureInfo.InvariantCulture);
                NinjaQuickIconUri = "pack://application:,,,/ExilePulse2;component/Assets/divine.png";
                NinjaQuickAlt = $"({quote.ExaltedValue:0.#} ex)";
                NinjaHasAlt = true;
            }
            else
            {
                NinjaQuickAmount = quote.ExaltedValue.ToString("0.#", CultureInfo.InvariantCulture);
                NinjaQuickIconUri = "pack://application:,,,/ExilePulse2;component/Assets/exa.png";
                NinjaQuickAlt = quote.ChaosValue > 0 ? $"({quote.ChaosValue:0.##} c)" : string.Empty;
                NinjaHasAlt = !string.IsNullOrEmpty(NinjaQuickAlt);
            }
            NinjaVolumePerHour = quote.VolumeDivine > 0
                ? $"{quote.VolumeDivine / 24.0:0.#} div/hr  ({quote.VolumeDivine:0.#} div/24ч)"
                : string.Empty;

            var sign = quote.Change7dPct >= 0 ? "+" : string.Empty;
            NinjaTrendText = $"7д: {sign}{quote.Change7dPct:0.#}%";
            NinjaTrendBrush = AppleThemeManager.IsLight
                ? (quote.Change7dPct >= 0
                    ? new SolidColorBrush(WpfColor.FromRgb(30, 130, 76))
                    : new SolidColorBrush(WpfColor.FromRgb(215, 0, 21)))
                : (quote.Change7dPct >= 0
                    ? new SolidColorBrush(WpfColor.FromRgb(48, 209, 88))
                    : new SolidColorBrush(WpfColor.FromRgb(255, 69, 58)));
            SparklinePoints = BuildSparklinePoints(quote.Sparkline, 88, 22);

            if (item.StackSize > 1 || item.StackMax > 1)
            {
                HasStackValue = true;
                StackHaveText = $"У вас ×{stackMult} → {FormatExOrDiv(quote.ExaltedValue * stackMult, quote.DivineValue * stackMult)}";
                var maxMult = Math.Max(stackMult, item.StackMax);
                StackFullText = $"Полный стек ×{maxMult} → {FormatExOrDiv(quote.ExaltedValue * maxMult, quote.DivineValue * maxMult)}";
            }

            FloorPriceText = quote.DivineValue >= 0.85
                ? $"{quote.DivineValue:0.##} div ({quote.ExaltedValue:0.#} ex)"
                : $"{quote.ExaltedValue:0.##} ex";
            MedianPriceText = $"poe.ninja PoE2 ({quote.Category})";
            ConfidenceText = "Мгновенная оценка 0 мс";
            TimingStatusText = "0 мс · poe.ninja";

            _onHistoryRecorded(new HistoryEntry
            {
                Title = item.DisplayTitle,
                RawClipboardText = item.RawClipboardText,
                SummaryPrice = FloorPriceText,
                Rarity = item.Rarity
            });
        }
        else
        {
            HasNinjaQuote = false;
        }

        // Trade Mode Switcher: Currency Exchange (Bulk) default for Currency / Runes / Soul Cores / Idols / Fragments / Uncut Gems with StaticTradeTag
        CanUseExchangeMode = item.IsCurrencyOrExchange && !string.IsNullOrWhiteSpace(item.StaticTradeTag);
        IsExchangeMode = CanUseExchangeMode;

        _suppressAutoSearch = false;

        var hasCheckedVariantMods = item.Rarity == Poe2ItemRarity.Unique &&
                                    item.Mods.Any(m => m.IsChecked && m.MatchedStat != null && m.MatchedStat.Id.Contains('|', StringComparison.Ordinal));
        var isDbPricedSimpleUnique = item.Rarity == Poe2ItemRarity.Unique &&
                                     HasNinjaQuote &&
                                     !hasCheckedVariantMods &&
                                     !SocketsChip.IsActive;

        var shouldInitialSearch = forcePinned ? _config.LockedInitialSearch : _config.SmartInitialSearch;
        if (isDbPricedSimpleUnique && !forcePinned)
        {
            // Quick Ctrl+D on a standard Unique uses the local Unique DB (0ms, 0 GGG Trade2 limits burned);
            // Ctrl+Alt+D, clicking ↻, or toggling any roll checkbox queries live Trade2 listings on demand.
            TimingStatusText = "0 мс · база уников (↻ для лотов Trade2)";
        }
        else if (shouldInitialSearch || IsExchangeMode || (item.Rarity == Poe2ItemRarity.Unique && !isDbPricedSimpleUnique))
        {
            await ExecuteSearchAsync();
        }
        else
        {
            FloorPriceText = HasNinjaQuote ? FloorPriceText : "Нажми ↻ для поиска";
        }
    }

    public void CancelPendingWork()
    {
        _debounceTimerCts?.Cancel();
        _debounceCts?.Cancel();
        _runeshapeGemCts?.Cancel();
        HasPendingSearch = false;
    }

    public void LoadRuneshapeScan(RuneshapeScanResult scan, bool forcePinned)
    {
        OnPropertyChanged(nameof(UiScale));
        OnPropertyChanged(nameof(LeagueTitle));
        RefreshDivineRatePopover();

        _debounceTimerCts?.Cancel();
        _debounceCts?.Cancel();
        _runeshapeGemCts?.Cancel();
        HasPendingSearch = false;
        _suppressAutoSearch = true;

        _currentItem = null;
        _currentResult = null;
        _currentExchangeResult = null;
        IsPinned = forcePinned;
        IsLoading = false;

        Mods.Clear();
        VisibleMods.Clear();
        AugmentEffects.Clear();
        Histogram.Clear();
        Listings.Clear();
        ExchangeOffers.Clear();
        RuneshapeRows.Clear();
        MapCheckTags.Clear();

        HasMapCheck = false;
        HasMetricsSummary = false;
        HasAugmentEffects = false;
        HasStackValue = false;
        ShowFilterNameBar = false;
        ShowRarityPill = false;
        ShowCorruptedPill = false;
        ShowMirroredPill = false;
        ShowSanctifiedPill = false;
        CanUseExchangeMode = false;
        IsExchangeMode = false;
        HideAllFilterChips();
        ErrorBanner = string.Empty;
        CanLoadMore = false;
        HasMods = false;
        HiddenModsCount = 0;
        UnmatchedModsCount = 0;
        HasNinjaQuote = false;

        _hasValidItem = false;
        HasRuneshapeRows = scan.Rows.Count > 0;
        OnPropertyChanged(nameof(HasNormalTradeUi));
        OnPropertyChanged(nameof(ShowExchangeTable));
        OnPropertyChanged(nameof(ShowItemTradeTable));

        Title = "Экспедиция · Runeshape Combinations";
        SubTitle = string.IsNullOrWhiteSpace(scan.SummaryLine) ? "OCR по экрану · poe.ninja PoE 2" : scan.SummaryLine;
        HeaderAccentBrush = new SolidColorBrush(WpfColor.FromRgb(217, 173, 84));

        foreach (var row in scan.Rows)
            RuneshapeRows.Add(new RuneshapeRowVm(row));

        _suppressAutoSearch = false;

        if (scan.Rows.Any(r => r.GemLevel > 0 && !string.IsNullOrWhiteSpace(r.GemName)))
        {
            _runeshapeGemCts = new CancellationTokenSource();
            _ = FetchRuneshapeGemPricesAsync(_runeshapeGemCts.Token);
        }
    }

    private async Task FetchRuneshapeGemPricesAsync(CancellationToken ct)
    {
        var rowSnapshot = RuneshapeRows.ToList();
        var exPerDiv = Math.Max(1.0, _ninja.Snapshot.ExaltedPerDivine);

        foreach (var vm in rowSnapshot)
        {
            if (ct.IsCancellationRequested)
                return;

            var r = vm.Model;
            if (r.GemLevel <= 0 || string.IsNullOrWhiteSpace(r.GemName))
                continue;

            try
            {
                // 1. Check poe.ninja first (LineageSupportGems / UncutGems / direct quote match)
                var gemProbe = new ParsedPoe2Item
                {
                    ItemClassRaw = "Skill Gems",
                    Rarity = Poe2ItemRarity.Gem,
                    BaseType = r.GemName,
                    EnglishBaseType = r.GemName,
                    Name = r.GemName,
                    EnglishName = r.GemName,
                    GemLevel = r.GemLevel
                };

                if (_ninja.TryGetInstantQuote(gemProbe, out var ninjaQuote) && ninjaQuote.ExaltedValue > 0)
                {
                    var exVal = ninjaQuote.ExaltedValue;
                    var divVal = ninjaQuote.DivineValue > 0 ? ninjaQuote.DivineValue : exVal / exPerDiv;
                    var ninjaPriceText = divVal >= 0.75
                        ? $"{divVal:0.##} div ({exVal:0.#} ex) · poe.ninja"
                        : (exVal >= 10 ? $"{exVal:0.#} ex · poe.ninja" : $"{exVal:0.##} ex · poe.ninja");

                    vm.UpdateModel(r with
                    {
                        Quote = ninjaQuote,
                        UnitExalted = exVal,
                        TotalExalted = exVal,
                        TotalDivine = divVal,
                        StatusNote = ninjaPriceText
                    });
                    RefreshRuneshapeTopPickAndSummary();
                    continue;
                }

                // 2. Fallback to live Trade2 gem search
                var opts = new TradeSearchOptions
                {
                    League = _config.League,
                    StatusOption = _config.ListingStatus,
                    CollapseByAccount = true,
                    UseCategoryFilter = false,
                    LockBaseType = true,
                    FilterGemLevel = true,
                    MinGemLevel = r.GemLevel,
                    PoeSessId = _config.PoeSessId
                };

                var res = await _tradeClient.SearchAsync(gemProbe, opts, ct);
                if (ct.IsCancellationRequested)
                    return;

                RuneshapeRewardRow updated;
                if (!string.IsNullOrWhiteSpace(res.ErrorMessage))
                {
                    updated = r with { StatusNote = res.IsRateLimited ? "⏳ Лимит GGG" : "Ошибка Trade2" };
                }
                else if (res.Listings.Count == 0)
                {
                    updated = r with { StatusNote = res.TotalMatches > 0 ? $"Найдено {res.TotalMatches} (без цены)" : "Нет лотов" };
                }
                else
                {
                    var valid = res.Listings.Where(l => !l.IsPriceFixOutlier).ToList();
                    if (valid.Count == 0)
                        valid = res.Listings;

                    var floor = valid[0];
                    var floorEx = floor.ExaltedEquivalent;
                    var floorDiv = floorEx / exPerDiv;
                    var priceText = floorDiv >= 0.75
                        ? $"{floorDiv:0.##} div ({floorEx:0.#} ex) · {res.TotalMatches} шт"
                        : (floorEx >= 10 ? $"{floorEx:0.#} ex · {res.TotalMatches} шт" : $"{floorEx:0.##} ex · {res.TotalMatches} шт");

                    updated = r with
                    {
                        UnitExalted = floorEx,
                        TotalExalted = floorEx,
                        TotalDivine = floorDiv,
                        StatusNote = priceText
                    };
                }

                vm.UpdateModel(updated);
                RefreshRuneshapeTopPickAndSummary();
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                vm.UpdateModel(r with { StatusNote = "Ошибка запроса" });
            }
        }
    }

    private void RefreshRuneshapeTopPickAndSummary()
    {
        var recomputed = RuneshapeOcrParser.RecomputeTopPick(RuneshapeRows.Select(x => x.Model).ToList());
        for (var i = 0; i < recomputed.Count && i < RuneshapeRows.Count; i++)
            RuneshapeRows[i].UpdateModel(recomputed[i]);

        var summary = RuneshapeOcrParser.BuildSummaryLine(recomputed);
        if (!string.IsNullOrWhiteSpace(summary))
            SubTitle = summary;
    }

    private void OnModFilterEdited()
    {
        OnPropertyChanged(nameof(ModsToggleLabel));
        ScheduleSearch();
    }

    private void ScheduleSearch()
    {
        if (_suppressAutoSearch || _currentItem is not { IsValid: true })
            return;

        _debounceTimerCts?.Cancel();
        _debounceCts?.Cancel();
        _debounceTimerCts = new CancellationTokenSource();
        var token = _debounceTimerCts.Token;
        HasPendingSearch = true;
        var delayMs = Math.Clamp(SearchDebounceMs, 20, 10000);
        TimingStatusText = $"Ожидание выбора ({delayMs / 1000.0:0.#}с)...";

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delayMs, token);
                if (token.IsCancellationRequested)
                    return;

                var app = System.Windows.Application.Current;
                if (app != null)
                    await app.Dispatcher.InvokeAsync(() => _ = ExecuteSearchAsync());
                else
                    await ExecuteSearchAsync();
            }
            catch (TaskCanceledException) { }
        }, token);
    }

    public Task FlushPendingSearchAsync()
    {
        if (!HasPendingSearch || _suppressAutoSearch || _currentItem is not { IsValid: true })
            return Task.CompletedTask;

        _debounceTimerCts?.Cancel();
        HasPendingSearch = false;
        return ExecuteSearchAsync();
    }

    private async Task ExecuteSearchAsync()
    {
        if (_currentItem is not { IsValid: true })
            return;

        _debounceTimerCts?.Cancel();
        HasPendingSearch = false;
        _debounceCts?.Cancel();
        _debounceCts = new CancellationTokenSource();
        var ct = _debounceCts.Token;
        var searchSeq = Interlocked.Increment(ref _searchSeq);

        IsLoading = true;
        ErrorBanner = string.Empty;
        IsLikelyPriceFixed = false;

        if (IsExchangeMode && !string.IsNullOrWhiteSpace(_currentItem.StaticTradeTag))
        {
            await ExecuteExchangeSearchAsync(_currentItem, searchSeq, ct);
            return;
        }

        FloorPriceText = HasNinjaQuote ? FloorPriceText : "Поиск на Trade2...";
        MedianPriceText = HasNinjaQuote ? MedianPriceText : string.Empty;
        TimingStatusText = "Запрос к pathofexile.com/api/trade2...";

        try
        {
            var opts = BuildTradeOptions(_currentItem);
            var res = await _tradeClient.SearchAsync(_currentItem, opts, ct);
            if (ct.IsCancellationRequested || searchSeq != _searchSeq)
                return;

            ApplyResult(res);

            if (string.IsNullOrEmpty(res.ErrorMessage))
            {
                _onHistoryRecorded(new HistoryEntry
                {
                    Title = _currentItem.DisplayTitle,
                    RawClipboardText = _currentItem.RawClipboardText,
                    SummaryPrice = res.FloorSummary,
                    Rarity = _currentItem.Rarity
                });
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (searchSeq == _searchSeq)
            {
                ErrorBanner = $"Ошибка поиска: {ex.Message}";
                FloorPriceText = "Ошибка";
            }
        }
        finally
        {
            if (searchSeq == _searchSeq)
                IsLoading = false;
        }
    }

    private async Task ExecuteExchangeSearchAsync(ParsedPoe2Item item, int searchSeq, CancellationToken ct)
    {
        TimingStatusText = "Запрос к Trade2 Exchange...";
        try
        {
            var minStock = StockChip.IsActive ? StockChip.MinInt : null;
            var res = await _tradeClient.SearchExchangeAsync(
                item.StaticTradeTag!,
                _config.League,
                ListingStatus,
                minStock,
                _config.PoeSessId,
                ct);

            if (ct.IsCancellationRequested || searchSeq != _searchSeq)
                return;

            ApplyExchangeResult(res);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (searchSeq == _searchSeq)
                ErrorBanner = $"Ошибка Exchange: {ex.Message}";
        }
        finally
        {
            if (searchSeq == _searchSeq)
                IsLoading = false;
        }
    }

    private async Task LoadMoreAsync()
    {
        if (_currentResult == null || !_currentResult.HasMore || IsLoading)
            return;

        IsLoading = true;
        try
        {
            var updated = await _tradeClient.FetchMoreAsync(_currentResult, _config.PoeSessId);
            ApplyResult(updated);
        }
        catch (Exception ex)
        {
            ErrorBanner = $"Ошибка дозагрузки: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void ApplyExchangeResult(TradeExchangeResult res)
    {
        _currentExchangeResult = res;
        ExchangeOffers.Clear();

        if (!string.IsNullOrEmpty(res.ErrorMessage))
        {
            ErrorBanner = res.ErrorMessage;
            TimingStatusText = $"{res.ElapsedMs} мс";
            return;
        }

        HasExchangeExalted = res.ExaltedBucket != null;
        HasExchangeChaos = res.ChaosBucket != null;
        HasExchangeDivine = res.DivineBucket != null;

        ExchangeExaltedTabLabel = $"Exalted ({res.ExaltedBucket?.TotalOffers ?? 0})";
        ExchangeChaosTabLabel = $"Chaos ({res.ChaosBucket?.TotalOffers ?? 0})";
        ExchangeDivineTabLabel = $"Divine ({res.DivineBucket?.TotalOffers ?? 0})";
        ExchangeExaltedCount = (res.ExaltedBucket?.TotalOffers ?? 0).ToString(CultureInfo.InvariantCulture);
        ExchangeChaosCount = (res.ChaosBucket?.TotalOffers ?? 0).ToString(CultureInfo.InvariantCulture);
        ExchangeDivineCount = (res.DivineBucket?.TotalOffers ?? 0).ToString(CultureInfo.InvariantCulture);

        var exTot = res.ExaltedBucket?.TotalOffers ?? 0;
        var chTot = res.ChaosBucket?.TotalOffers ?? 0;
        var divTot = res.DivineBucket?.TotalOffers ?? 0;

        if (_config.CoreCurrency.Equals("chaos", StringComparison.OrdinalIgnoreCase))
        {
            SelectedExchangeCurrency =
                divTot > chTot && HasExchangeDivine ? "divine" :
                (HasExchangeChaos && chTot > 0 ? "chaos" :
                (HasExchangeExalted && exTot > 0 ? "exalted" :
                (HasExchangeDivine ? "divine" : (HasExchangeChaos ? "chaos" : "exalted"))));
        }
        else
        {
            SelectedExchangeCurrency =
                divTot > exTot && HasExchangeDivine ? "divine" :
                (HasExchangeExalted && exTot > 0 ? "exalted" :
                (HasExchangeChaos && chTot > 0 ? "chaos" :
                (HasExchangeDivine ? "divine" : (HasExchangeExalted ? "exalted" : "chaos"))));
        }

        MatchedTotal = exTot + chTot + divTot;
        TimingStatusText = res.FromCache
            ? "0 мс (Exchange кэш 90с)"
            : $"{res.ElapsedMs} мс · Trade2 Exchange";

        PopulateExchangeOffersForSelectedBucket();
    }

    private void PopulateExchangeOffersForSelectedBucket()
    {
        ExchangeOffers.Clear();
        if (_currentExchangeResult == null)
            return;

        var bucket = SelectedExchangeCurrency switch
        {
            "chaos" => _currentExchangeResult.ChaosBucket,
            "divine" => _currentExchangeResult.DivineBucket,
            _ => _currentExchangeResult.ExaltedBucket
        };

        if (bucket == null)
            return;

        foreach (var offer in bucket.Offers)
            ExchangeOffers.Add(new ExchangeOfferRowVm(offer));
    }

    private void ApplyResult(TradePriceCheckResult res)
    {
        _currentResult = res;
        Histogram.Clear();
        Listings.Clear();

        if (!string.IsNullOrEmpty(res.ErrorMessage))
        {
            ErrorBanner = res.ErrorMessage;
            FloorPriceText = res.IsRateLimited ? $"Пауза {res.RetryAfterSeconds:F0}с" : "Ошибка запроса";
            MedianPriceText = string.Empty;
            ConfidenceText = res.IsRateLimited ? "GGG ограничивает частые запросы" : string.Empty;
            TimingStatusText = $"{res.ElapsedMs} мс";
            CanLoadMore = false;
            MatchedTotal = 0;
            IsLikelyPriceFixed = false;
            return;
        }

        MatchedTotal = res.TotalMatches;
        FloorPriceText = res.FloorSummary;
        MedianPriceText = res.MedianSummary;
        ConfidenceText = res.ConfidenceNote;
        TimingStatusText = res.FromCache
            ? "0 мс (Кэш 90с)"
            : $"{res.ElapsedMs} мс · {_tradeClient.RateGovernor.EvaluateDelay("trade-search-request-limit").Summary}";

        foreach (var b in res.Histogram)
            Histogram.Add(b);
        foreach (var l in res.Listings)
            Listings.Add(new TradeListingRowVm(l));

        // EE2-style price-fix detection when listings are overwhelmingly non-Exalt/Chaos/Divine
        if (res.Listings.Count >= 10)
        {
            var commonCount = res.Listings.Count(l =>
                l.CurrencyId.Equals("exalted", StringComparison.OrdinalIgnoreCase) ||
                l.CurrencyId.Equals("chaos", StringComparison.OrdinalIgnoreCase) ||
                l.CurrencyId.Equals("divine", StringComparison.OrdinalIgnoreCase));
            IsLikelyPriceFixed = commonCount < 4 || res.Listings.Count(l => l.IsPriceFixOutlier) >= 2;
        }
        else
        {
            IsLikelyPriceFixed = res.Listings.Count(l => l.IsPriceFixOutlier) >= 2;
        }

        CanLoadMore = res.HasMore;
    }

    private TradeSearchOptions BuildTradeOptions(ParsedPoe2Item item) => new()
    {
        League = _config.League,
        StatusOption = ListingStatus,
        CollapseByAccount = _config.CollapseListingsByAccount,
        LockBaseType = LockBaseType,
        UseCategoryFilter = !LockBaseType,
        RarityFilter = RarityFilter,
        CurrencyFilter = SelectedCurrencyFilterOption?.Value,
        PoeSessId = _config.PoeSessId,

        FilterItemLevel = IlvlChip.IsActive,
        MinItemLevel = IlvlChip.MinInt,
        MaxItemLevel = IlvlChip.MaxInt,
        FilterQuality = QualityChip.IsActive,
        MinQuality = QualityChip.MinInt,
        FilterCorrupted = _corruptedState,
        FilterIdentified = item.Rarity == Poe2ItemRarity.Unique && !item.Identified ? false : null,
        FilterMirrored = _filterMirrored,
        FilterSanctified = _filterSanctified,

        FilterTotalDps = DpsChip.IsActive,
        MinTotalDps = DpsChip.MinDouble,
        FilterPhysicalDps = PdpsChip.IsActive,
        MinPhysicalDps = PdpsChip.MinDouble,
        FilterElementalDps = EdpsChip.IsActive,
        MinElementalDps = EdpsChip.MinDouble,

        FilterArmour = ArmourChip.IsActive,
        MinArmour = ArmourChip.MinInt,
        FilterEvasion = EvasionChip.IsActive,
        MinEvasion = EvasionChip.MinInt,
        FilterEnergyShield = EsChip.IsActive,
        MinEnergyShield = EsChip.MinInt,
        FilterSpirit = SpiritChip.IsActive,
        MinSpirit = SpiritChip.MinInt,
        FilterAugmentSockets = item.Rarity != Poe2ItemRarity.Gem && SocketsChip.IsActive,
        MinAugmentSockets = item.Rarity != Poe2ItemRarity.Gem ? SocketsChip.MinInt : null,
        MaxAugmentSockets = item.Rarity != Poe2ItemRarity.Gem ? SocketsChip.MaxInt : null,

        FilterWaystoneTier = WaystoneChip.IsActive,
        MinWaystoneTier = WaystoneChip.MinInt,
        FilterGemLevel = GemLevelChip.IsActive,
        MinGemLevel = GemLevelChip.MinInt,
        FilterGemSockets = item.Rarity == Poe2ItemRarity.Gem && SocketsChip.IsActive,
        MinGemSockets = item.Rarity == Poe2ItemRarity.Gem ? SocketsChip.MinInt : null
    };

    private void RebuildVisibleMods()
    {
        VisibleMods.Clear();
        var hiddenCount = 0;
        foreach (var m in Mods)
        {
            if (m.IsHiddenByDefault)
            {
                hiddenCount++;
                if (ShowHiddenMods)
                    VisibleMods.Add(m);
            }
            else if (!ShowHiddenMods)
            {
                VisibleMods.Add(m);
            }
        }
        HiddenModsCount = hiddenCount;
    }

    private void ApplySmartPreset()
    {
        if (_currentItem == null) return;
        IsPresetSmart = true;
        IsPresetAll = false;
        IsPresetBase = false;
        _suppressAutoSearch = true;
        foreach (var vm in Mods)
            vm.SetCheckedSilent(!vm.IsHiddenByDefault && (vm.Model.IsSmartPriority || vm.Model.IsSynthesizedPseudo));
        OnPropertyChanged(nameof(ModsToggleLabel));
        _suppressAutoSearch = false;
        ScheduleSearch();
    }

    private void ApplyAllPreset()
    {
        IsPresetSmart = false;
        IsPresetAll = true;
        IsPresetBase = false;
        _suppressAutoSearch = true;
        foreach (var vm in Mods)
        {
            if (!vm.Model.IsSynthesizedPseudo && !vm.IsHiddenByDefault)
                vm.SetCheckedSilent(vm.IsMatched);
        }
        OnPropertyChanged(nameof(ModsToggleLabel));
        _suppressAutoSearch = false;
        ScheduleSearch();
    }

    private void ApplyBaseOnlyPreset()
    {
        IsPresetSmart = false;
        IsPresetAll = false;
        IsPresetBase = true;
        _suppressAutoSearch = true;
        foreach (var vm in Mods)
            vm.SetCheckedSilent(false);
        OnPropertyChanged(nameof(ModsToggleLabel));
        _suppressAutoSearch = false;
        ScheduleSearch();
    }

    private void ApplyRollTolerance(double ratio)
    {
        UpdateRollSegmentFlags(ratio);
        _suppressAutoSearch = true;

        if (_currentItem is { IsValid: true } item)
        {
            if (DpsChip.IsVisible && item.Metrics.HasWeaponDps)
                DpsChip.ConfigureSilent(true, DpsChip.IsActive, ScaleByRollRatio(item.Metrics.TotalDps, ratio));
            if (PdpsChip.IsVisible && item.Metrics.PhysicalDps > 25)
                PdpsChip.ConfigureSilent(true, PdpsChip.IsActive, ScaleByRollRatio(item.Metrics.PhysicalDps, ratio));
            if (EdpsChip.IsVisible && item.Metrics.ElementalDps > 25)
                EdpsChip.ConfigureSilent(true, EdpsChip.IsActive, ScaleByRollRatio(item.Metrics.ElementalDps, ratio));
            if (ArmourChip.IsVisible && item.Metrics.Armour > 40)
                ArmourChip.ConfigureSilent(true, ArmourChip.IsActive, (int)ScaleByRollRatio(item.Metrics.Armour, ratio));
            if (EvasionChip.IsVisible && item.Metrics.Evasion > 40)
                EvasionChip.ConfigureSilent(true, EvasionChip.IsActive, (int)ScaleByRollRatio(item.Metrics.Evasion, ratio));
            if (EsChip.IsVisible && item.Metrics.EnergyShield > 20)
                EsChip.ConfigureSilent(true, EsChip.IsActive, (int)ScaleByRollRatio(item.Metrics.EnergyShield, ratio));
            if (SpiritChip.IsVisible && item.Metrics.Spirit > 0)
                SpiritChip.ConfigureSilent(true, SpiritChip.IsActive, (int)ScaleByRollRatio(item.Metrics.Spirit, ratio));
        }

        foreach (var vm in Mods)
        {
            if (vm.Model.Values.Count == 0 || vm.IsUnscalable)
                continue;

            var val = vm.Model.Values.Count == 2 &&
                      (vm.Model.Skeleton.Contains("# to #", StringComparison.Ordinal) ||
                       vm.Model.Skeleton.Contains("от # до #", StringComparison.Ordinal))
                ? (vm.Model.Values[0] + vm.Model.Values[1]) * 0.5
                : vm.Model.Values[0];

            var isDiscrete = Poe2ClipboardParser.IsDiscreteSmallMod(vm.Model, _currentItem?.TradeCategory, val);
            if (vm.Model.BetterDirection == StatBetterDirection.NegativeRoll)
            {
                var maxVal = isDiscrete || ratio >= 0.999
                    ? val
                    : (val >= 0 ? Math.Ceiling(val * (2.0 - ratio)) : Math.Ceiling(val * ratio));
                vm.SetFilterMinSilent(null);
                vm.SetFilterMaxSilent(maxVal);
            }
            else if (val > 0)
            {
                vm.SetFilterMaxSilent(null);
                vm.SetFilterMinSilent(isDiscrete || ratio >= 0.999 ? val : Math.Floor(val * ratio));
            }
        }
        _suppressAutoSearch = false;
        ScheduleSearch();
    }

    private void UpdateMetricsAndMapCheck(ParsedPoe2Item item)
    {
        var parts = new List<string>();
        var q20Suffix = item.Metrics.IsQualityNormalizedTo20 ? " (@20% Q)" : string.Empty;
        if (item.Metrics.HasWeaponDps)
        {
            var rawHint = item.Metrics.IsQualityNormalizedTo20 && Math.Abs(item.Metrics.TotalDps - item.Metrics.RawTotalDps) >= 0.5
                ? $" (@20% Q · тек. {item.Metrics.RawTotalDps:0.#})"
                : q20Suffix;
            parts.Add($"DPS {item.Metrics.TotalDps:0.#}{rawHint}");
            if (item.Metrics.PhysicalDps > 0) parts.Add($"pDPS {item.Metrics.PhysicalDps:0.#}");
            if (item.Metrics.ElementalDps > 0) parts.Add($"eDPS {item.Metrics.ElementalDps:0.#}");
            if (item.Metrics.ChaosDps > 0) parts.Add($"cDPS {item.Metrics.ChaosDps:0.#}");
            if (item.Metrics.AttacksPerSecond > 0) parts.Add($"APS {item.Metrics.AttacksPerSecond:0.00}");
            if (item.Metrics.CritChance > 0) parts.Add($"Crit {item.Metrics.CritChance:0.##}%");
        }
        else if (item.Metrics.HasDefences)
        {
            if (item.Metrics.EnergyShield > 0) parts.Add($"ES {item.Metrics.EnergyShield}{q20Suffix}");
            if (item.Metrics.Evasion > 0) parts.Add($"EV {item.Metrics.Evasion}{(item.Metrics.EnergyShield == 0 ? q20Suffix : string.Empty)}");
            if (item.Metrics.Armour > 0) parts.Add($"AR {item.Metrics.Armour}{(item.Metrics.EnergyShield == 0 && item.Metrics.Evasion == 0 ? q20Suffix : string.Empty)}");
            if (item.Metrics.BlockChance > 0) parts.Add($"Block {item.Metrics.BlockChance}%");
        }
        if (item.Metrics.Spirit > 0) parts.Add($"Spirit {item.Metrics.Spirit}");
        if (item.Metrics.AugmentSockets > 0) parts.Add($"Sockets {item.Metrics.AugmentSockets}");

        MetricsSummaryText = string.Join("  ·  ", parts);
        HasMetricsSummary = parts.Count > 0;

        if (_config.EnableMapCheckCard)
        {
            var eval = WaystoneEvaluator.Evaluate(item);
            HasMapCheck = eval.HasFindings;
            MapRiskLabel = eval.RiskLabel;
            MapCheckSummary = eval.SummaryText;
            var color = (WpfColor)System.Windows.Media.ColorConverter.ConvertFromString(eval.RiskColorHex);
            MapRiskBrush = new SolidColorBrush(color);
            foreach (var t in eval.Tags)
                MapCheckTags.Add(new MapCheckTagVm(t));
        }
    }

    private void UpdateAugmentEffects(ParsedPoe2Item item)
    {
        AugmentEffects.Clear();
        if (item.AugmentEffects.Count == 0)
        {
            HasAugmentEffects = false;
            return;
        }

        foreach (var eff in item.AugmentEffects)
            AugmentEffects.Add(eff);
        HasAugmentEffects = true;
    }

    private void RefreshDivineRatePopover()
    {
        var exPerDiv = Math.Max(1.0, _ninja.Snapshot.ExaltedPerDivine);
        var chaosPerDiv = _ninja.Snapshot.ChaosPerDivine > 0.01 ? _ninja.Snapshot.ChaosPerDivine : 0.0;
        var roundedEx = (int)Math.Round(exPerDiv);

        if (chaosPerDiv > 0)
        {
            var chaosStr = chaosPerDiv >= 10
                ? Math.Round(chaosPerDiv).ToString("0", CultureInfo.InvariantCulture)
                : chaosPerDiv.ToString("0.#", CultureInfo.InvariantCulture);
            DivineRateText = $"⇄ {roundedEx} ex · {chaosStr} c";
            var exPerChaos = exPerDiv / chaosPerDiv;
            ChaosToExaltText = exPerChaos >= 10
                ? $"1 c ≈ {Math.Round(exPerChaos):0} ex"
                : $"1 c ≈ {exPerChaos:0.#} ex";
        }
        else
        {
            DivineRateText = $"⇄ {roundedEx} ex";
            ChaosToExaltText = string.Empty;
        }

        DivineConversions.Clear();
        for (var i = 1; i <= 9; i++)
        {
            var frac = i / 10.0;
            var divStr = $"0.{i} div";
            var exStr = $"⇒ {Math.Round(exPerDiv * frac)} ex";
            var chVal = chaosPerDiv * frac;
            var chStr = chaosPerDiv > 0
                ? (chVal >= 10
                    ? $"·  {Math.Round(chVal):0} c"
                    : $"·  {chVal:0.#} c")
                : string.Empty;
            DivineConversions.Add(new DivineConversionRowVm(divStr, exStr, chStr));
        }
    }

    private void ToggleFilterNameMode()
    {
        if (!CanToggleFilterName)
            return;
        LockBaseType = !LockBaseType;
    }

    private void UpdateFilterNameLabel()
    {
        if (_currentItem == null)
        {
            FilterNameLabel = string.Empty;
            return;
        }

        if (_currentItem.Rarity == Poe2ItemRarity.Unique && !string.IsNullOrWhiteSpace(_currentItem.Name))
        {
            FilterNameLabel = _currentItem.Name;
            return;
        }

        if (LockBaseType || string.IsNullOrWhiteSpace(_currentItem.TradeCategory))
            FilterNameLabel = !string.IsNullOrWhiteSpace(_currentItem.BaseType) ? _currentItem.BaseType : _currentItem.Name;
        else
            FilterNameLabel = $"Category: {_currentItem.TradeCategory}";
    }

    private void CycleRarityFilter()
    {
        RarityFilter = RarityFilter switch
        {
            RarityFilterOption.Normal => RarityFilterOption.NonUnique,
            RarityFilterOption.Magic => RarityFilterOption.NonUnique,
            RarityFilterOption.NonUnique => RarityFilterOption.Any,
            RarityFilterOption.Any => _currentItem?.Rarity switch
            {
                Poe2ItemRarity.Normal => RarityFilterOption.Normal,
                Poe2ItemRarity.Magic => RarityFilterOption.Magic,
                _ => RarityFilterOption.NonUnique
            },
            RarityFilterOption.UniqueFoil => RarityFilterOption.Unique,
            RarityFilterOption.Unique => RarityFilterOption.UniqueFoil,
            _ => RarityFilterOption.NonUnique
        };
    }

    private void UpdateRarityPillUi()
    {
        IsRarityPillActive = RarityFilter is not RarityFilterOption.Any and not RarityFilterOption.Auto;
        RarityPillText = RarityFilter switch
        {
            RarityFilterOption.Normal => "Rarity: Normal",
            RarityFilterOption.Magic => "Rarity: Magic",
            RarityFilterOption.NonUnique => "Rarity: Non-Unique",
            RarityFilterOption.Unique => "Rarity: Unique",
            RarityFilterOption.UniqueFoil => "Rarity: Foil Unique",
            _ => "Rarity: Any"
        };
    }

    private void ToggleMirroredFilter()
    {
        _filterMirrored = _filterMirrored switch
        {
            null => false,
            false => true,
            true => null
        };
        UpdateMirroredPillUi();
        ScheduleSearch();
    }

    private void UpdateMirroredPillUi()
    {
        IsMirroredPillActive = _filterMirrored.HasValue;
        MirroredPillText = _filterMirrored switch
        {
            true => "Mirrored",
            false => "Not Mirrored",
            _ => "Mirrored: Any"
        };
    }

    private void ToggleSanctifiedFilter()
    {
        _filterSanctified = _filterSanctified switch
        {
            null => false,
            false => true,
            true => null
        };
        UpdateSanctifiedPillUi();
        ScheduleSearch();
    }

    private void UpdateSanctifiedPillUi()
    {
        IsSanctifiedPillActive = _filterSanctified.HasValue;
        SanctifiedPillText = _filterSanctified switch
        {
            true => "Sanctified",
            false => "Not Sanctified",
            _ => "Sanctified: Any"
        };
    }

    private void OnSocketsChipChanged()
    {
        if (SocketsChip.IsActive && _currentItem is { Corrupted: false } && _corruptedState == null)
        {
            _corruptedState = false;
            UpdateCorruptedLabel();
        }
        ScheduleSearch();
    }

    private void CycleCorruptedFilter()
    {
        _corruptedState = _corruptedState switch
        {
            null => false,
            false => true,
            true => null
        };
        UpdateCorruptedLabel();
        ScheduleSearch();
    }

    private void UpdateCorruptedLabel()
    {
        IsCorruptedPillActive = _corruptedState.HasValue;
        CorruptedStateLabel = _corruptedState switch
        {
            false => "Not Corrupted",
            true => "Corrupted",
            _ => "Corrupted: Any"
        };
        CorruptedBrush = AppleThemeManager.IsLight
            ? (_corruptedState switch
            {
                true => new SolidColorBrush(WpfColor.FromRgb(215, 0, 21)),
                false => new SolidColorBrush(WpfColor.FromRgb(20, 125, 68)),
                _ => new SolidColorBrush(WpfColor.FromRgb(110, 110, 115))
            })
            : (_corruptedState switch
            {
                true => new SolidColorBrush(WpfColor.FromRgb(255, 69, 58)),
                false => new SolidColorBrush(WpfColor.FromRgb(48, 209, 88)),
                _ => new SolidColorBrush(WpfColor.FromRgb(142, 142, 147))
            });
    }

    private void SetTradeMode(bool useExchange)
    {
        if (useExchange && !CanUseExchangeMode)
            return;
        if (IsExchangeMode == useExchange)
            return;

        IsExchangeMode = useExchange;
        _ = ExecuteSearchAsync();
    }

    private void SelectExchangeCurrency(string currency)
    {
        if (SelectedExchangeCurrency == currency)
            return;
        SelectedExchangeCurrency = currency;
    }

    private void ApplyExaltDivineFilter()
    {
        var opt = CurrencyFilterOptions.FirstOrDefault(o =>
            string.Equals(o.Value, "exalted_divine", StringComparison.OrdinalIgnoreCase));
        if (opt != null)
            SelectedCurrencyFilterOption = opt;
    }

    private void SetListingStatus(string status)
    {
        if (ListingStatus == status && string.Equals(_config.ListingStatus, status, StringComparison.OrdinalIgnoreCase))
            return;

        _config.ListingStatus = status;
        ListingStatusChanged?.Invoke();
        ListingStatus = status;
    }

    private void HideAllFilterChips()
    {
        IlvlChip.ConfigureSilent(false, false, null, null);
        QualityChip.ConfigureSilent(false, false, null);
        SocketsChip.ConfigureSilent(false, false, null);
        DpsChip.ConfigureSilent(false, false, null);
        PdpsChip.ConfigureSilent(false, false, null);
        EdpsChip.ConfigureSilent(false, false, null);
        ArmourChip.ConfigureSilent(false, false, null);
        EvasionChip.ConfigureSilent(false, false, null);
        EsChip.ConfigureSilent(false, false, null);
        SpiritChip.ConfigureSilent(false, false, null);
        WaystoneChip.ConfigureSilent(false, false, null);
        GemLevelChip.ConfigureSilent(false, false, null);
        StockChip.ConfigureSilent(false, false, null);
    }

    public void OpenInTradeBrowser()
    {
        var url = IsExchangeMode && !string.IsNullOrWhiteSpace(_currentExchangeResult?.TradeUrl)
            ? _currentExchangeResult.TradeUrl
            : (!string.IsNullOrWhiteSpace(_currentResult?.TradeUrl)
                ? _currentResult.TradeUrl
                : $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(_config.League)}");
        TryOpenUrl(url);
    }

    public void OpenInWiki()
    {
        if (_currentItem == null)
            return;
        var q = !string.IsNullOrWhiteSpace(_currentItem.EffectiveSearchName)
            ? _currentItem.EffectiveSearchName
            : _currentItem.EffectiveSearchBaseType;
        if (string.IsNullOrWhiteSpace(q))
            return;
        var url = $"https://poe2db.tw/us/search?q={Uri.EscapeDataString(q)}";
        TryOpenUrl(url);
    }

    private static string FormatExOrDiv(double ex, double div) =>
        div >= 0.85 ? $"{div:0.##} div ({ex:0.#} ex)" : $"{ex:0.##} ex";

    private static void TryOpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }

    private static PointCollection BuildSparklinePoints(IReadOnlyList<double> values, double w, double h)
    {
        var pts = new PointCollection();
        if (values == null || values.Count < 2)
            return pts;

        var min = values.Min();
        var max = values.Max();
        var span = Math.Max(0.0001, max - min);

        for (var i = 0; i < values.Count; i++)
        {
            var x = (double)i / (values.Count - 1) * (w - 4) + 2;
            var normY = (values[i] - min) / span;
            var y = (h - 4) - normY * (h - 6) + 1;
            pts.Add(new WpfPoint(x, y));
        }
        return pts;
    }
}
