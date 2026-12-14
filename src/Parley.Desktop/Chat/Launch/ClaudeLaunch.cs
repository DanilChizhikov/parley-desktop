namespace Parley.Desktop.Chat.Launch;

internal sealed record ClaudeLaunch(IReadOnlyList<string> Arguments)
{
    internal ClaudeStreamFacts? Facts { get; init; }

    internal string Fingerprint => string.Join('\u001f', Arguments);
}
