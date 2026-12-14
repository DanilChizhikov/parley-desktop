using System.Security.Cryptography;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Updates;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class InstalledUpdatesTests
{
    private const string Channel = "linux-arm64-stable";
    private const string AppId = "Parley.Desktop-linux-arm64";

    [TestMethod]
    public async Task ExplicitPreviewChannelDownloadsOnlyItsOwnFeed()
    {
        using var temporary = new TemporaryDirectory();
        var feed = Directory.CreateDirectory(Path.Combine(temporary.Path, "preview"));
        var packages = Directory.CreateDirectory(Path.Combine(temporary.Path, "packages"));
        var locator = new TestVelopackLocator(AppId, "1.0.0", packages.FullName, temporary.Path, temporary.Path, null, Channel);
        var source = new SimpleFileSource(feed);
        var service = new InstalledUpdates(locator, source, "linux-arm64-beta");
        var beta = SemanticVersion.Parse("1.0.2-beta.1");
        var name = AppId + "-1.0.2-beta.1-full.nupkg";
        await WriteFeedAsync(feed.FullName, name, beta);
        File.Move(Path.Combine(feed.FullName, $"releases.{Channel}.json"), Path.Combine(feed.FullName, "releases.linux-arm64-beta.json"));

        var result = await service.DownloadAsync(CancellationToken.None);

        Assert.AreEqual(beta, result?.Version);
        Assert.AreEqual(Workspace.DesktopUpdateChannel.Preview, service.Channel);
        Assert.AreEqual("update payload", await File.ReadAllTextAsync(Path.Combine(packages.FullName, name)));
    }

    [TestMethod]
    public async Task LocalFeedDownloadsTheNewVersionAndReplacesACorruptCachedFile()
    {
        using var temporary = new TemporaryDirectory();
        var (service, feed, packages) = CreateLocalUpdates(temporary.Path);
        var name = AppId + "-1.0.1-full.nupkg";
        var version = SemanticVersion.Parse("1.0.1");
        await WriteFeedAsync(feed, name, version);
        var cached = Path.Combine(packages, name);
        await File.WriteAllTextAsync(cached, "wrong size");

        var update = await service.DownloadAsync(CancellationToken.None);

        Assert.AreEqual(version, update?.Version);
        Assert.AreEqual("update payload", await File.ReadAllTextAsync(cached));
    }

    [TestMethod]
    public async Task LocalFeedRejectsAnInvalidDigestAndABetaOnTheStableChannel()
    {
        using var temporary = new TemporaryDirectory();
        var (service, feed, _) = CreateLocalUpdates(temporary.Path);
        var name = AppId + "-1.0.1-full.nupkg";
        var version = SemanticVersion.Parse("1.0.1");
        await WriteFeedAsync(feed, name, version);
        await File.WriteAllTextAsync(Path.Combine(feed, name), "tamper payload");

        await Assert.ThrowsExactlyAsync<Velopack.Exceptions.ChecksumFailedException>(
            () => service.DownloadAsync(CancellationToken.None));

        var beta = SemanticVersion.Parse("1.0.2-beta.1");
        var betaName = AppId + "-1.0.2-beta.1-full.nupkg";
        await WriteFeedAsync(feed, betaName, beta);
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => service.DownloadAsync(CancellationToken.None));
    }

    private static (InstalledUpdates Service, string Feed, string Packages) CreateLocalUpdates(string root)
    {
        var feed = Directory.CreateDirectory(Path.Combine(root, "feed"));
        var packages = Directory.CreateDirectory(Path.Combine(root, "packages"));
        var locator = new TestVelopackLocator(AppId, "1.0.0", packages.FullName, root, root, null, Channel);
        var source = new SimpleFileSource(feed);
        return (new InstalledUpdates(locator, source), feed.FullName, packages.FullName);
    }

    private static async Task WriteFeedAsync(string feed, string name, SemanticVersion version)
    {
        var bytes = "update payload"u8.ToArray();
        var digest = Convert.ToHexString(SHA256.HashData(bytes));
        var json = $$"""
            {"Assets":[{"PackageId":"{{AppId}}","Version":"{{version}}","Type":"Full",
            "FileName":"{{name}}","SHA256":"{{digest}}","Size":{{bytes.Length}}}]}
            """;
        await File.WriteAllBytesAsync(Path.Combine(feed, name), bytes);
        await File.WriteAllTextAsync(Path.Combine(feed, $"releases.{Channel}.json"), json);
    }
}
