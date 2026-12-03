using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using DriverSuite.Core.Analysis;

namespace DriverSuite.App.Converters;

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is not true;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => value is not true;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c) =>
        value is null || (value is string s && s.Length == 0) ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Sichtbar, wenn die aktuelle Seite dem Parameter entspricht.</summary>
public sealed class PageToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        string.Equals(value?.ToString(), p?.ToString(), StringComparison.Ordinal) ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class StatusToBrushConverter : IValueConverter
{
    private static Brush B(string hex) { var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }
    private static readonly Brush Red = B("#C42B1C"), Orange = B("#9D5D00"), Green = B("#0F7B0F"), Purple = B("#6B2FA0"), Gray = B("#5F5F5F"), Blue = B("#005FB8");

    public object Convert(object value, Type t, object p, CultureInfo c) => value switch
    {
        DriverStatus.Missing or DriverStatus.Faulty => Red,
        DriverStatus.Outdated or DriverStatus.UpdateRecommended => Orange,
        DriverStatus.UpdateOptional => Blue,
        DriverStatus.Uncertain => Purple,
        DriverStatus.UpToDate => Green,
        _ => Gray,
    };
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}
