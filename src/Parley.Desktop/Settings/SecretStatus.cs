using Parley.Desktop.Properties;

namespace Parley.Desktop.Settings;

internal static class SecretStatus
{
    private const int VisibleCharacters = 4;

    internal static string? Hint(string? typed, string? previous)
    {
        if (string.IsNullOrEmpty(typed))
        {
            return previous;
        }

        var trimmed = typed.Trim();
        return trimmed.Length <= VisibleCharacters * 2 ? null : trimmed[^VisibleCharacters..];
    }

    internal static string Describe(bool stored, string? hint)
    {
        var store = UiText.Get(OperatingSystem.IsMacOS() ? "StoreMac" : OperatingSystem.IsWindows() ? "StoreWindows" : "StoreLinux");
        if (!stored)
        {
            return UiText.Get("SecretNotSet");
        }

        return hint is { Length: > 0 }
            ? string.Format(System.Globalization.CultureInfo.CurrentCulture, UiText.Get("SecretStoredHint"), store, hint)
            : UiText.Format("SecretStored", store);
    }
}
