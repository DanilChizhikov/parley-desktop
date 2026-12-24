namespace Parley.Desktop.Files.Usages;

internal sealed record UsageSymbol(int Id, string Name, string Kind, UsageLocation? Declaration, IReadOnlyList<UsageLocation> References);
