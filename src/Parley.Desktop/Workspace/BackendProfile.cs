namespace Parley.Desktop.Workspace;

internal sealed record BackendProfile(BackendKind Kind)
{
    public string? Executable { get; init; }
    public string? Endpoint { get; init; }
    public string? Model { get; init; }
    public string? SecretReference { get; init; }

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
