using System.Security.Cryptography;
using System.Text;
using Parley.Core;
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
            return profile with { SecretReference = null };
        }

        var endpoint = BackendProfile.ParseEndpoint(profile.Endpoint)
            ?? throw new ArgumentException(UiText.Get("InvalidEndpoint"));
        if (string.IsNullOrWhiteSpace(profile.Model))
        {
            throw new ArgumentException(UiText.Get("ModelRequired"));
        }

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

        var model = profile.Model.Trim();
        return profile with { Endpoint = endpoint.AbsoluteUri, Model = model, SecretReference = secret };
    }

    internal static string Reference(string project, Uri endpoint)
    {
        var root = OperatingSystem.IsWindows() ? project.ToUpperInvariant() : project;
        var value = Encoding.UTF8.GetBytes(root + "\n" + endpoint.AbsoluteUri);
        var digest = SHA256.HashData(value);
        return "openai/" + Convert.ToHexString(digest);
    }
}
