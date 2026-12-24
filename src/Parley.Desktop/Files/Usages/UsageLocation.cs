namespace Parley.Desktop.Files.Usages;

internal readonly record struct UsageLocation(string Path, int Offset, int Length, int Line, int Column);
