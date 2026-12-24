using System.Windows;

namespace ExilePulse2.App.Themes;

public static class AppleThemeManager
{
    private const string DarkPaletteUriString = "pack://application:,,,/ExilePulse2;component/Themes/AppleDarkLiquidGlassTheme.xaml";
    private const string LightPaletteUriString = "pack://application:,,,/ExilePulse2;component/Themes/AppleLightHigTheme.xaml";
    private const string SharedStylesUriString = "pack://application:,,,/ExilePulse2;component/Themes/AppleSharedStyles.xaml";

    public static bool IsLight { get; private set; }
    public static event Action? ThemeChanged;

    public static void ApplyTheme(bool isLight, ResourceDictionary? targetResources = null)
    {
        IsLight = isLight;

        var resources = targetResources ?? System.Windows.Application.Current?.Resources;
        if (resources != null && UriParser.IsKnownScheme("pack"))
        {
            var paletteUri = new Uri(isLight ? LightPaletteUriString : DarkPaletteUriString, UriKind.Absolute);
            var sharedUri = new Uri(SharedStylesUriString, UriKind.Absolute);
            var merged = resources.MergedDictionaries;

            // Remove existing theme dictionaries (wrapper, dark/light palettes, shared styles)
            for (var i = merged.Count - 1; i >= 0; i--)
            {
                var src = merged[i].Source?.OriginalString;
                if (src != null && (
                    src.Contains("ExileDarkTheme.xaml", StringComparison.OrdinalIgnoreCase) ||
                    src.Contains("AppleDarkLiquidGlassTheme.xaml", StringComparison.OrdinalIgnoreCase) ||
                    src.Contains("AppleLightHigTheme.xaml", StringComparison.OrdinalIgnoreCase) ||
                    src.Contains("AppleSharedStyles.xaml", StringComparison.OrdinalIgnoreCase)))
                {
                    merged.RemoveAt(i);
                }
            }

            merged.Add(new ResourceDictionary { Source = paletteUri });
            merged.Add(new ResourceDictionary { Source = sharedUri });
        }

        ThemeChanged?.Invoke();
    }
}
