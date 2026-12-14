using System.Globalization;
using System.Resources;

namespace Parley.Desktop.Properties;

internal static class UiText
{
    private static readonly ResourceManager Resources = new("Parley.Desktop.Properties.Strings", typeof(UiText).Assembly);

    internal static string Get(string name) => Resources.GetString(name, CultureInfo.CurrentUICulture) ?? name;

    internal static string Format(string name, object value)
    {
        var format = Get(name);
        return string.Format(CultureInfo.CurrentCulture, format, value);
    }

    internal static string Format(string name, object first, object second)
    {
        var format = Get(name);
        return string.Format(CultureInfo.CurrentCulture, format, first, second);
    }
}
