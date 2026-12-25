using System;
using System.Windows;

namespace LocalServer.Themes;

public static class ThemeManager
{
    public static void ApplyTheme(string? _ = null)
    {
        var app = System.Windows.Application.Current;
        if (app == null) return;

        var themeUri = new Uri("Themes/LightTheme.xaml", UriKind.Relative);
        var dicts = app.Resources.MergedDictionaries;
        if (dicts.Count > 0)
        {
            dicts[0] = new ResourceDictionary { Source = themeUri };
        }
        else
        {
            dicts.Add(new ResourceDictionary { Source = themeUri });
        }
    }
}
