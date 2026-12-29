using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace Parley.Desktop.PersonalDot.Transport;

internal sealed class DotRevocationCache
{
    private const int MaximumProofs = 8;
    private const int MaximumRevocations = 64;
    private readonly object _gate = new();
    private readonly Dictionary<string, DotRevocationProof> _proofs = new(StringComparer.Ordinal);
    private readonly HashSet<string> _revoked = new(StringComparer.Ordinal);
    private bool _saturated;

    internal void Revoke(string key)
    {
        lock (_gate)
        {
            if (_revoked.Contains(key) || _saturated)
                return;
            if (_revoked.Count >= MaximumRevocations)
            {
                _saturated = true;
                _proofs.Clear();
                return;
            }
            _revoked.Add(key);
            foreach (var cacheKey in _proofs.Where(item => item.Value.IdentityKey == key).Select(item => item.Key).ToArray())
                _proofs.Remove(cacheKey);
        }
    }

    internal bool IsAllowed(string key)
    {
        lock (_gate)
            return IsAllowedUnderGate(key);
    }

    internal DotRevocationProof? Find(DotValidatedChain chain)
    {
        lock (_gate)
            return IsAllowedUnderGate(chain.IdentityKey) && _proofs.TryGetValue(chain.CacheKey, out var proof) && proof.IsCurrent ? proof : null;
    }

    internal bool Publish(DotRevocationProof proof)
    {
        lock (_gate)
        {
            if (!IsAllowedUnderGate(proof.IdentityKey) || !proof.IsCurrent)
                return false;
            foreach (var key in _proofs.Where(item => !item.Value.IsCurrent).Select(item => item.Key).ToArray())
                _proofs.Remove(key);
            if (_proofs.Count >= MaximumProofs && !_proofs.ContainsKey(proof.CacheKey))
                _proofs.Remove(_proofs.Keys.First());
            _proofs[proof.CacheKey] = proof;
            return true;
        }
    }

    internal bool Admit(DotRevocationProof proof, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        lock (_gate)
            return IsAllowedUnderGate(proof.IdentityKey) && proof.Accepts(certificate, chain, errors);
    }

    internal Task StartAuthentication(DotRevocationProof proof, Func<Task> invoke, CancellationToken token)
    {
        lock (_gate)
        {
            token.ThrowIfCancellationRequested();
            if (!IsAllowedUnderGate(proof.IdentityKey) || !proof.IsCurrent)
                throw new DotRevocationUnavailableException();
            return invoke();
        }
    }

    private bool IsAllowedUnderGate(string key) => !_saturated && !_revoked.Contains(key);
}
