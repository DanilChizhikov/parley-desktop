using Avalonia;
using Avalonia.Styling;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Settings;

internal static class DesktopThemes
{
    public static ThemeVariant Dracula { get; } = new(nameof(Dracula), ThemeVariant.Dark);

    internal static void Apply(DesktopTheme theme)
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = Variant(theme);
        }
    }

    internal static ThemeVariant Variant(DesktopTheme theme) => theme switch
    {
        DesktopTheme.Light => ThemeVariant.Light,
        DesktopTheme.Dark => ThemeVariant.Dark,
        DesktopTheme.Dracula => Dracula,
        _ => ThemeVariant.Default,
    };
}
