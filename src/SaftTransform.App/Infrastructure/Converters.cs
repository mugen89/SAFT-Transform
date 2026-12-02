using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using SaftTransform.Core.Validation;
using Wpf.Ui.Controls;

namespace SaftTransform.App.Infrastructure;

/// <summary>true → Visible (or the opposite with Invert).</summary>
public sealed class BoolToVisibility : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (value is true) ^ Invert ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (value is Visibility.Visible) ^ Invert;
}

/// <summary>Null, empty text, 0 or an empty list → Collapsed (or the opposite with Invert).</summary>
public sealed class HasValueToVisibility : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var has = value switch
        {
            null => false,
            string s => !string.IsNullOrWhiteSpace(s),
            int i => i != 0,
            bool b => b,
            ICollection c => c.Count > 0,
            _ => true,
        };
        return has ^ Invert ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Binds a radio button to an enum value: ConverterParameter = the value's name.</summary>
public sealed class EnumToBool : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not null && string.Equals(value.ToString(), parameter as string, StringComparison.OrdinalIgnoreCase);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true && parameter is string name ? Enum.Parse(targetType, name, ignoreCase: true) : Binding.DoNothing;
}

/// <summary>Inverts a boolean (for IsEnabled while busy).</summary>
public sealed class Not : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

/// <summary>Severity → icon.</summary>
public sealed class SeverityToSymbol : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        Severity.Error => SymbolRegular.ErrorCircle24,
        Severity.Warning => SymbolRegular.Warning24,
        _ => SymbolRegular.Info24,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Severity → theme colour.</summary>
public sealed class SeverityToBrush : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        Severity.Error => Shell.ThemeBrush("SystemFillColorCriticalBrush"),
        Severity.Warning => Shell.ThemeBrush("SystemFillColorCautionBrush"),
        _ => Shell.ThemeBrush("AccentTextFillColorPrimaryBrush"),
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Severity → translated name.</summary>
public sealed class SeverityToText : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        Severity.Error => Loc.Get("Sev_Error"),
        Severity.Warning => Loc.Get("Sev_Warning"),
        _ => Loc.Get("Sev_Info"),
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>A boolean result → green/red theme colour.</summary>
public sealed class BoolToStatusBrush : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        true => Shell.ThemeBrush("SystemFillColorSuccessBrush"),
        false => Shell.ThemeBrush("SystemFillColorCriticalBrush"),
        _ => Shell.ThemeBrush("TextFillColorSecondaryBrush"),
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Solid colour from a hex string (used for the template legend).</summary>
public sealed class HexToBrush : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string s ? new SolidColorBrush((Color)ColorConverter.ConvertFromString(s)) : Brushes.Transparent;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
