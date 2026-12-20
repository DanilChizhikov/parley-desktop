namespace Parley.Desktop.Workspace;

internal sealed record BackendProfile(BackendKind Kind)
{
    public Guid Id { get; init; }
    public string? Name { get; init; }
    public string? Executable { get; init; }
    public string? Endpoint { get; init; }
    public string? Model { get; init; }
    public string? Effort { get; init; }
    public bool Persistent { get; init; }
    public bool Ultracode { get; init; }
    public string? SecretReference { get; init; }
    public string? ConfigDirectory { get; init; }
    public Parley.Core.Claude.ClaudeAuthMethod ClaudeAuthentication { get; init; }
    public Parley.Core.Claude.ClaudeAuthProfile? ClaudeConnection { get; init; }
    public bool Vision { get; init; }
    public bool TextToolCalls { get; init; }
    public int ContextWindow { get; init; } = 8192;
    public string? ExtraArguments { get; init; }
    public double? Temperature { get; init; }
    public int? MaxOutputTokens { get; init; }
    public int? MaxModelCalls { get; init; }
    public string? SecretHint { get; init; }

    internal string DisplayName => Name ?? Properties.UiText.Get("Backend" + Kind);

    internal bool SameAccount(BackendProfile other) => Kind == other.Kind && Id == other.Id &&
        string.Equals(Endpoint, other.Endpoint, StringComparison.Ordinal) &&
        string.Equals(ConfigDirectory, other.ConfigDirectory, StringComparison.Ordinal) &&
        ClaudeAuthentication == other.ClaudeAuthentication &&
        ClaudeConnection == other.ClaudeConnection &&
        string.Equals(SecretReference, other.SecretReference, StringComparison.Ordinal);

    internal static Uri? ParseEndpoint(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && (uri.Scheme != Uri.UriSchemeHttp || !uri.IsLoopback)) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            return null;
        }

        return uri;
    }
}
