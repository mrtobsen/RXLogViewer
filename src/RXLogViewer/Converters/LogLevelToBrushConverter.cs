using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using RXLogViewer.Models;
using RXLogViewer.Services;

namespace RXLogViewer.Converters;

public static class BrushCache
{
    private static readonly ConcurrentDictionary<string, SolidColorBrush> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static SolidColorBrush? GetBrush(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return null;
        }

        return Cache.GetOrAdd(hex.Trim(), key =>
        {
            try
            {
                var color = (Color)ColorConverter.ConvertFromString(key);
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                return brush;
            }
            catch
            {
                var fallback = new SolidColorBrush(Colors.Transparent);
                fallback.Freeze();
                return fallback;
            }
        });
    }
}

public sealed class HexToBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string hex && !string.IsNullOrWhiteSpace(hex))
        {
            return BrushCache.GetBrush(hex);
        }

        if (parameter is string fallbackHex)
        {
            return BrushCache.GetBrush(fallbackHex);
        }

        return DependencyProperty.UnsetValue;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class LogLevelToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var level = value is LogLevel l ? l : LogLevel.Unknown;
        var mode = (parameter as string) ?? "BadgeBg";
        var dark = ThemeService.IsDarkMode;

        var hex = mode switch
        {
            "BadgeBg" => dark
                ? level switch
                {
                    LogLevel.Trace => "#334155",
                    LogLevel.Debug => "#0C4A6E",
                    LogLevel.Info => "#14532D",
                    LogLevel.Warn => "#78350F",
                    LogLevel.Error => "#7F1D1D",
                    LogLevel.Fatal => "#DC2626",
                    _ => "#334155"
                }
                : level switch
                {
                    LogLevel.Trace => "#F1F5F9",
                    LogLevel.Debug => "#E0F2FE",
                    LogLevel.Info => "#DCFCE7",
                    LogLevel.Warn => "#FEF3C7",
                    LogLevel.Error => "#FEE2E2",
                    LogLevel.Fatal => "#991B1B",
                    _ => "#E2E8F0"
                },
            "BadgeFg" => dark
                ? level switch
                {
                    LogLevel.Trace => "#CBD5E1",
                    LogLevel.Debug => "#7DD3FC",
                    LogLevel.Info => "#86EFAC",
                    LogLevel.Warn => "#FDE68A",
                    LogLevel.Error => "#FCA5A5",
                    LogLevel.Fatal => "#FFFFFF",
                    _ => "#E2E8F0"
                }
                : level switch
                {
                    LogLevel.Trace => "#475569",
                    LogLevel.Debug => "#0369A1",
                    LogLevel.Info => "#15803D",
                    LogLevel.Warn => "#B45309",
                    LogLevel.Error => "#B91C1C",
                    LogLevel.Fatal => "#FFFFFF",
                    _ => "#334155"
                },
            "RowBg" => GetDefaultRowHex(level, dark),
            _ => dark ? "#1E293B" : "#FFFFFF"
        };

        return BrushCache.GetBrush(hex) ?? Brushes.Transparent;
    }

    public static string GetDefaultRowHex(LogLevel level, bool isDarkMode) => isDarkMode
        ? level switch
        {
            LogLevel.Trace => "#182234",
            LogLevel.Debug => "#172538",
            LogLevel.Info => "#1E293B",
            LogLevel.Warn => "#2D2412",
            LogLevel.Error => "#33191D",
            LogLevel.Fatal => "#451A1A",
            _ => "#1E293B"
        }
        : level switch
        {
            LogLevel.Trace => "#FAFAFA",
            LogLevel.Debug => "#F8FAFC",
            LogLevel.Info => "#FFFFFF",
            LogLevel.Warn => "#FFFBEB",
            LogLevel.Error => "#FEF2F2",
            LogLevel.Fatal => "#FEE2E2",
            _ => "#FFFFFF"
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class RowBackgroundMultiConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        // Order: [0] HighlightBackgroundHex, [1] IsActiveSearchMatch, [2] IsSearchMatch, [3] Level
        var dark = ThemeService.IsDarkMode;

        if (values.Length > 0 && values[0] is string customHex && !string.IsNullOrWhiteSpace(customHex))
        {
            return BrushCache.GetBrush(customHex) ?? Brushes.White;
        }

        if (values.Length > 1 && values[1] is true)
        {
            return BrushCache.GetBrush(dark ? "#854D0E" : "#FDE68A") ?? Brushes.LightYellow;
        }

        if (values.Length > 2 && values[2] is true)
        {
            return BrushCache.GetBrush(dark ? "#422006" : "#FEF9C3") ?? Brushes.LightYellow;
        }

        var level = values.Length > 3 && values[3] is LogLevel l ? l : LogLevel.Unknown;
        return BrushCache.GetBrush(LogLevelToBrushConverter.GetDefaultRowHex(level, dark)) ?? Brushes.White;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => Array.Empty<object>();
}

public sealed class RowForegroundConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string hex && !string.IsNullOrWhiteSpace(hex))
        {
            return BrushCache.GetBrush(hex) ?? Brushes.Black;
        }

        var defaultHex = ThemeService.IsDarkMode ? "#F1F5F9" : "#0F172A";
        return BrushCache.GetBrush(defaultHex) ?? Brushes.Black;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}
