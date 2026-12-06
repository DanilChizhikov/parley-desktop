using System.Security.Cryptography;
using System.Text;
using Parley.Core;
using Parley.Core.Claude;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Settings;

internal sealed class BackendSettings(ISecretStore secrets)
{
    internal async Task<BackendProfile> SaveAsync(
        string project, (BackendProfile Profile, string? Key, bool Remove) draft, CancellationToken token)
    {
        var profile = draft.Profile;
        if (profile.Kind != BackendKind.OpenAi)
        {
            var prefix = profile.Kind == BackendKind.Claude ? "claude/" + project : "codex/" + project;
            var referenceKey = profile.Kind switch
            {
                BackendKind.Claude when profile.ClaudeAuthentication == Parley.Core.Claude.ClaudeAuthMethod.ApiKey => prefix + "/apiKey",
                BackendKind.Claude when profile.ClaudeAuthentication == Parley.Core.Claude.ClaudeAuthMethod.OAuthToken => prefix + "/oauthToken",
                BackendKind.Codex => prefix + "/apiKey",
                _ => null
            };
            if (referenceKey is null)
            {
                return profile with { SecretReference = null };
            }

            var retained = string.Equals(profile.SecretReference, referenceKey, StringComparison.Ordinal);
            if (!string.IsNullOrWhiteSpace(draft.Key))
            {
                await secrets.SetAsync(referenceKey, draft.Key.Trim(), token);
                retained = true;
            }
            else if (draft.Remove && retained)
            {
                await secrets.DeleteAsync(referenceKey, token);
                retained = false;
            }

            return profile with { SecretReference = retained ? referenceKey : null };
        }

        var endpoint = BackendProfile.ParseEndpoint(profile.Endpoint)
            ?? throw new ArgumentException(UiText.Get("InvalidEndpoint"));
        var reference = Reference(project, endpoint);
        var secret = string.Equals(profile.SecretReference, reference, StringComparison.Ordinal) ? reference : null;
        if (!string.IsNullOrWhiteSpace(draft.Key))
        {
            if (endpoint.Scheme != Uri.UriSchemeHttps)
            {
                throw new ArgumentException(UiText.Get("KeyRequiresHttps"));
            }

            await secrets.SetAsync(reference, draft.Key.Trim(), token);
            secret = reference;
        }
        else if (draft.Remove && secret is not null)
        {
            await secrets.DeleteAsync(reference, token);
            secret = null;
        }

        var model = string.IsNullOrWhiteSpace(profile.Model) ? null : profile.Model.Trim();
        return profile with { Endpoint = endpoint.AbsoluteUri, Model = model, SecretReference = secret };
    }

    internal static string Reference(string project, Uri endpoint)
    {
        var root = OperatingSystem.IsWindows() ? project.ToUpperInvariant() : project;
        var value = Encoding.UTF8.GetBytes(root + "\n" + endpoint.AbsoluteUri);
        var digest = SHA256.HashData(value);
        return "openai/" + Convert.ToHexString(digest);
    }

    internal async Task<ClaudeAuthProfile?> SaveClaudeConnectionAsync(string scope,
        (ClaudeAuthProfile? Profile, IReadOnlyDictionary<string, string> Secrets) settings, CancellationToken token)
    {
        if (settings.Profile is not { } profile)
        {
            return null;
        }

        var urls = new[] { profile.BaseUrl, profile.BedrockBaseUrl, profile.FoundryBaseUrl };
        for (var index = 0; index < urls.Length; index++)
        {
            if (urls[index] is { } url && BackendProfile.ParseEndpoint(url) is null)
            {
                throw new ArgumentException(UiText.Get("InvalidEndpoint"));
            }

            if (urls[index] is { } endpoint && BackendProfile.ParseEndpoint(endpoint)?.Scheme == Uri.UriSchemeHttp &&
                settings.Secrets.Count > 0)
            {
                throw new ArgumentException(UiText.Get("KeyRequiresHttps"));
            }
        }

        var identity = $"{scope}\n{profile.Method}\n{profile.BaseUrl}\n{profile.BedrockBaseUrl}\n{profile.FoundryBaseUrl}\n{profile.FoundryResource}";
        var bytes = Encoding.UTF8.GetBytes(identity);
        var digest = SHA256.HashData(bytes);
        var prefix = "claude-config/" + Convert.ToHexString(digest);
        foreach (var secret in settings.Secrets)
        {
            var key = $"{prefix}/{secret.Key}";
            await secrets.SetAsync(key, secret.Value, token);
        }

        return profile with { SecretPrefix = prefix };
    }
}
