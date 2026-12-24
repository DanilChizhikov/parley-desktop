namespace Parley.Desktop.Files.Usages;

internal sealed record UsageSource(string Path, string Text)
{
    internal UsageAssembly? Assembly { get; init; }
    internal bool AmbiguousAssembly { get; init; }
}
