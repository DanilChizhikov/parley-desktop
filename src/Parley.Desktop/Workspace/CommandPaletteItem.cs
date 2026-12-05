namespace Parley.Desktop.Workspace;

internal sealed record CommandPaletteItem(string Title, string Detail)
{
    internal string? Project { get; init; }
    internal Guid? Session { get; init; }
}
