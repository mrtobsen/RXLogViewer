using System.Windows;

namespace RXLogViewer.Services;

public static class ThemeService
{
    private const string LightThemeUri = "Themes/LightTheme.xaml";
    private const string DarkThemeUri = "Themes/DarkTheme.xaml";

    public static bool IsDarkMode { get; private set; }

    public static event Action<bool>? ThemeChanged;

    public static void ApplyTheme(bool isDarkMode)
    {
        IsDarkMode = isDarkMode;

        if (Application.Current is not null)
        {
            var dictionaries = Application.Current.Resources.MergedDictionaries;
            var existing = dictionaries.FirstOrDefault(d =>
                d.Source is not null &&
                (d.Source.OriginalString.EndsWith(LightThemeUri, StringComparison.OrdinalIgnoreCase) ||
                 d.Source.OriginalString.EndsWith(DarkThemeUri, StringComparison.OrdinalIgnoreCase)));

            var newUri = new Uri(isDarkMode ? DarkThemeUri : LightThemeUri, UriKind.Relative);
            var newDict = new ResourceDictionary { Source = newUri };

            if (existing is not null)
            {
                var idx = dictionaries.IndexOf(existing);
                dictionaries[idx] = newDict;
            }
            else
            {
                dictionaries.Insert(0, newDict);
            }
        }

        ThemeChanged?.Invoke(isDarkMode);
    }
}
