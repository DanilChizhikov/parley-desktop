namespace Parley.Desktop.Files.Usages;

internal sealed record UsageAssembly(string Id, IReadOnlyList<string> References)
{
    internal IReadOnlyList<string> Defines { get; init; } = [];
    internal bool ImplicitUsings { get; init; }
}
