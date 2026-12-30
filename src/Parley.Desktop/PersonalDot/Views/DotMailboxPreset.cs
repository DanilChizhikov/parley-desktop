namespace Parley.Desktop.PersonalDot.Views;

internal sealed record DotMailboxPreset(string Id, string Name, DotMailboxFields Fields, IReadOnlyList<string> Domains, string Help, string HelpKey);
