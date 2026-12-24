namespace Parley.Desktop.Files.Usages;

internal sealed record UsageDocument(string Text, IReadOnlyList<UsageBinding> Bindings, IReadOnlyList<UsageBinding> Declarations);
