using System.Security.Cryptography;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Updates;

internal sealed class InstalledUpdates(IVelopackLocator locator, IUpdateSource source, string? channel = null)
{
    private const string RepositoryUrl = "https://github.com/DanilChizhikov/parley-desktop";

    private readonly UpdateManager _manager = new(source, new UpdateOptions { MaximumDeltasBeforeFallback = -1, ExplicitChannel = channel }, locator);
    private readonly string? _channel = channel ?? locator.Channel;

    internal DesktopUpdateChannel Channel => _channel?.EndsWith("-beta", StringComparison.Ordinal) == true
        ? DesktopUpdateChannel.Preview : DesktopUpdateChannel.Stable;

    internal static InstalledUpdates? Create(DesktopUpdateChannel preference = DesktopUpdateChannel.None)
    {
        if (!VelopackLocator.IsCurrentSet ||
            OperatingSystem.IsLinux() && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("APPIMAGE")))
        {
            return null;
        }

        var locator = VelopackLocator.Current;
        if (locator.CurrentlyInstalledVersion is null || locator.Channel is not { } channel ||
            locator.AppId is not { } id || !id.StartsWith("Parley.Desktop-", StringComparison.Ordinal))
        {
            return null;
        }

        var runtime = id["Parley.Desktop-".Length..];
        if (runtime is not ("win-x64" or "win-arm64" or "osx-x64" or "osx-arm64" or "linux-x64" or "linux-arm64"))
        {
            return null;
        }

        channel = preference switch
        {
            DesktopUpdateChannel.Stable => $"{runtime}-stable",
            DesktopUpdateChannel.Preview => $"{runtime}-beta",
            _ => channel
        };
        IUpdateSource? source = channel == $"{runtime}-stable"
            ? new SimpleWebSource(RepositoryUrl + "/releases/latest/download/", timeout: 0.25)
            : channel == $"{runtime}-beta" ? new GithubSource(RepositoryUrl, accessToken: null, prerelease: true) : null;
        return source is null ? null : new InstalledUpdates(locator, source, channel);
    }

    internal async Task<VelopackAsset?> DownloadAsync(CancellationToken token)
    {
        var check = _manager.CheckForUpdatesAsync();
        var update = await check.WaitAsync(token).ConfigureAwait(false);
        if (update is null)
        {
            return null;
        }

        var asset = update.TargetFullRelease;
        var path = PackagePath(asset);
        if (File.Exists(path) && !await VerifyAsync(path, asset, token).ConfigureAwait(false))
        {
            File.Delete(path);
        }

        await _manager.DownloadUpdatesAsync(update, cancelToken: token).ConfigureAwait(false);
        if (!await VerifyAsync(path, asset, token).ConfigureAwait(false))
        {
            throw new InvalidDataException("The downloaded update failed SHA-256 verification.");
        }

        return asset;
    }

    internal async Task ApplyAsync(VelopackAsset asset, bool restart)
    {
        var path = PackagePath(asset);
        if (!await VerifyAsync(path, asset, CancellationToken.None).ConfigureAwait(false))
        {
            throw new InvalidDataException("The prepared update failed SHA-256 verification.");
        }

        _manager.WaitExitThenApplyUpdates(asset, silent: !restart, restart: restart);
    }

    private string PackagePath(VelopackAsset asset)
    {
        var name = asset.FileName;
        if (asset.PackageId != locator.AppId || asset.Type != VelopackAssetType.Full || asset.Size <= 0 ||
            asset.SHA256 is not { Length: 64 } hash || !hash.All(Uri.IsHexDigit) ||
            asset.Version.IsPrerelease != (_channel?.EndsWith("-beta", StringComparison.Ordinal) == true) ||
            !name.StartsWith(asset.PackageId + "-", StringComparison.Ordinal) ||
            !name.EndsWith("-full.nupkg", StringComparison.Ordinal) ||
            !name.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-'))
        {
            throw new InvalidDataException("The release asset does not match the installed package and channel.");
        }

        var directory = locator.PackagesDir ?? throw new InvalidOperationException("The installed package directory is unavailable.");
        return Path.Combine(directory, name);
    }

    private static async Task<bool> VerifyAsync(string path, VelopackAsset asset, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
        if (stream.Length != asset.Size)
        {
            return false;
        }

        var hash = await SHA256.HashDataAsync(stream, token).ConfigureAwait(false);
        return string.Equals(Convert.ToHexString(hash), asset.SHA256, StringComparison.OrdinalIgnoreCase);
    }
}
