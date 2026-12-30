using Avalonia;
using Avalonia.Styling;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Settings;

internal static class DesktopThemes
{
    public static ThemeVariant Dracula { get; } = new(nameof(Dracula), ThemeVariant.Dark);
    public static ThemeVariant Graphite { get; } = new(nameof(Graphite), ThemeVariant.Dark);
    public static ThemeVariant Sunset { get; } = new(nameof(Sunset), ThemeVariant.Dark);
    public static ThemeVariant Cherry { get; } = new(nameof(Cherry), ThemeVariant.Light);
    public static ThemeVariant Mint { get; } = new(nameof(Mint), ThemeVariant.Light);

    internal static void Apply(DesktopTheme theme)
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = Variant(theme);
        }
    }

    internal static bool IsDark(ThemeVariant? variant) => variant == ThemeVariant.Dark || variant?.InheritVariant == ThemeVariant.Dark;

    internal static ThemeVariant Variant(DesktopTheme theme) => theme switch
    {
        DesktopTheme.Light => ThemeVariant.Light,
        DesktopTheme.Dark => ThemeVariant.Dark,
        DesktopTheme.Dracula => Dracula,
        DesktopTheme.Graphite => Graphite,
        DesktopTheme.Sunset => Sunset,
        DesktopTheme.Cherry => Cherry,
        DesktopTheme.Mint => Mint,
        _ => ThemeVariant.Default,
    };
}
