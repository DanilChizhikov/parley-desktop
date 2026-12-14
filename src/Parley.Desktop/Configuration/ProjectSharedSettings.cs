namespace Parley.Desktop.Configuration;

internal sealed record ProjectSharedSettings
{
    public IReadOnlyList<string> ExtraDirectories { get; init; } = [];
    public bool UseInstructionFiles { get; init; }
    public IReadOnlyList<string> InstructionFiles { get; init; } = [];
    public string? Instructions { get; init; }

    internal bool IsEmpty => ExtraDirectories.Count == 0 && !UseInstructionFiles && InstructionFiles.Count == 0 &&
        string.IsNullOrWhiteSpace(Instructions);
}
