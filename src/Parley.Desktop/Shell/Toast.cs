namespace Parley.Desktop.Shell;

internal sealed record Toast(ToastLevel Level, string Title)
{
    internal string? Message { get; init; }
    internal string? ActionLabel { get; init; }
    internal Action? Action { get; init; }
}
