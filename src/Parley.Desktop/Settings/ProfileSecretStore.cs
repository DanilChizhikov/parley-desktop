using Parley.Core;

namespace Parley.Desktop.Settings;

internal sealed class ProfileSecretStore(ISecretStore underlying, string prefix, Action? requireAuthority = null) : ISecretStore
{
    public ValueTask<string?> GetAsync(string key, CancellationToken cancellationToken)
    {
        requireAuthority?.Invoke();
        return underlying.GetAsync(prefix + key, cancellationToken);
    }

    public ValueTask SetAsync(string key, string value, CancellationToken cancellationToken)
    {
        requireAuthority?.Invoke();
        return underlying.SetAsync(prefix + key, value, cancellationToken);
    }

    public ValueTask DeleteAsync(string key, CancellationToken cancellationToken)
    {
        requireAuthority?.Invoke();
        return underlying.DeleteAsync(prefix + key, cancellationToken);
    }
}
