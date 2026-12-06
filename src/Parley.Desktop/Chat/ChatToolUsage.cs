namespace Parley.Desktop.Chat;

internal sealed record ChatToolUsage(string Tool, int? Characters = null, bool Failed = false);
