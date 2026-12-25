using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using LocalServer.Models;

namespace LocalServer.Helpers;

public sealed class ServerStateToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool isBg = string.Equals(parameter as string, "bg", StringComparison.OrdinalIgnoreCase);
        var state = value is ServerState s ? s : ServerState.Stopped;
        string key = state switch
        {
            ServerState.Running => isBg ? "StatusGreenBgBrush" : "StatusGreenBrush",
            ServerState.Starting => isBg ? "StatusOrangeBgBrush" : "StatusOrangeBrush",
            ServerState.Warning => isBg ? "StatusOrangeBgBrush" : "StatusOrangeBrush",
            ServerState.Error => isBg ? "StatusRedBgBrush" : "StatusRedBrush",
            _ => isBg ? "StatusRedBgBrush" : "StatusRedBrush"
        };
        return System.Windows.Application.Current.TryFindResource(key) ?? System.Windows.Media.Brushes.Gray;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool flag = value is bool b && b;
        if (string.Equals(parameter as string, "invert", StringComparison.OrdinalIgnoreCase))
            flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class IntEqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is int i && parameter != null && int.TryParse(parameter.ToString(), out int target))
            return i == target;
        return false;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is bool b && b && parameter != null && int.TryParse(parameter.ToString(), out int target))
            return target;
        return System.Windows.Data.Binding.DoNothing;
    }
}
