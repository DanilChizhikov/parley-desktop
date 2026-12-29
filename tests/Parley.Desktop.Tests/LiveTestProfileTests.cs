using System.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Settings;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.PersonalDot;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class LiveTestProfileTests
{
    [TestMethod]
    public void InvalidOrConflictingArgumentsCannotFallBackToNormalWorkspace()
    {
        var path = Path.GetFullPath(Path.GetTempPath());
        Assert.IsNull(LiveTestProfile.ReadArgument([]));
        Assert.AreEqual(path, LiveTestProfile.ReadArgument([LiveTestProfile.Argument, path]));
        Assert.ThrowsExactly<ArgumentException>(() => LiveTestProfile.ReadArgument([LiveTestProfile.Argument]));
        Assert.ThrowsExactly<ArgumentException>(() => LiveTestProfile.ReadArgument([LiveTestProfile.Argument + "=" + path]));
        Assert.ThrowsExactly<ArgumentException>(() => LiveTestProfile.ReadArgument([LiveTestProfile.Argument, "relative"]));
        Assert.ThrowsExactly<ArgumentException>(() => LiveTestProfile.ReadArgument([LiveTestProfile.Argument, path, "--preview"]));
        Assert.ThrowsExactly<ArgumentException>(() => LiveTestProfile.ReadArgument([LiveTestProfile.Argument, path, LiveTestProfile.Argument, path]));
    }

    [TestMethod]
    public async Task NamespacedSecretStoreNeverReadsOrDeletesInstalledAccount()
    {
        var installed = new PreviewSecretStore();
        var first = new ProfileSecretStore(installed, "live-test:first:");
        var second = new ProfileSecretStore(installed, "live-test:second:");
        var token = CancellationToken.None;
        await installed.SetAsync("credential", "installed", token);
        Assert.IsNull(await first.GetAsync("credential", token));
        await first.SetAsync("credential", "test", token);
        Assert.IsNull(await second.GetAsync("credential", token));
        Assert.AreEqual("test", await first.GetAsync("credential", token));
        await first.DeleteAsync("credential", token);
        Assert.IsNull(await first.GetAsync("credential", token));
        Assert.AreEqual("installed", await installed.GetAsync("credential", token));
    }

    [TestMethod]
    public void ProfileRequiresExplicitPrivateMarkerAndExclusiveLease()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Assert.Inconclusive("The live test profile is supported only on macOS.");
            return;
        }
        using var fixture = new Fixture();
        var root = fixture.Root;
        Assert.ThrowsExactly<IOException>(() => LiveTestProfile.Open(root));
        fixture.Enroll(Guid.NewGuid());
        string prefix;
        using (var first = LiveTestProfile.Open(fixture.Root))
        {
            prefix = first.CredentialPrefix;
            Assert.AreEqual(fixture.Root, first.DirectoryPath);
            Assert.AreEqual(Path.Combine(fixture.Root, ".parley"), first.GlobalDirectory);
            Assert.ThrowsExactly<IOException>(() => LiveTestProfile.Open(root));
        }
        using var reopened = LiveTestProfile.Open(fixture.Root);
        Assert.AreEqual(prefix, reopened.CredentialPrefix);
    }

    [TestMethod]
    public void SameMarkerCopiedToDifferentDirectoryCannotShareKeychainPrefix()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Assert.Inconclusive("The live test profile is supported only on macOS.");
            return;
        }
        using var first = new Fixture();
        using var second = new Fixture();
        var id = Guid.NewGuid();
        first.Enroll(id);
        second.Enroll(id);
        using var one = LiveTestProfile.Open(first.Root);
        using var two = LiveTestProfile.Open(second.Root);
        Assert.AreNotEqual(one.CredentialPrefix, two.CredentialPrefix);
    }

    [TestMethod]
    public void UnsafeMarkerModeAndLinkedProfileEntriesAreRejected()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Assert.Inconclusive("The live test profile is supported only on macOS.");
            return;
        }
        using var fixture = new Fixture();
        var root = fixture.Root;
        using var outside = new Fixture();
        fixture.Enroll(Guid.NewGuid());
        File.SetUnixFileMode(fixture.Marker, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
        Assert.ThrowsExactly<IOException>(() => LiveTestProfile.Open(root));
        File.SetUnixFileMode(fixture.Marker, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var foreign = Path.Combine(outside.Root, "outside.txt");
        File.WriteAllText(foreign, "unchanged");
        var linked = Path.Combine(fixture.Root, "workspace.json");
        File.CreateSymbolicLink(linked, foreign);
        Assert.ThrowsExactly<IOException>(() => LiveTestProfile.Open(root));
        Assert.AreEqual("unchanged", File.ReadAllText(foreign));
        File.Delete(linked);
        using var opened = LiveTestProfile.Open(fixture.Root);
    }

    [TestMethod]
    public void NonPrivateProfileRootCannotBeOpened()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Assert.Inconclusive("The live test profile is supported only on macOS.");
            return;
        }
        using var fixture = new Fixture();
        var root = fixture.Root;
        fixture.Enroll(Guid.NewGuid());
        File.SetUnixFileMode(fixture.Root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupWrite);
        Assert.ThrowsExactly<IOException>(() => LiveTestProfile.Open(root));
        File.SetUnixFileMode(fixture.Root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    [TestMethod]
    public async Task RenamedAndSubstitutedRootCannotReadOrOverwriteReplacementWorkspace()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Assert.Inconclusive("The live test profile is supported only on macOS.");
            return;
        }
        using var fixture = new Fixture();
        fixture.Enroll(Guid.NewGuid());
        using var profile = LiveTestProfile.Open(fixture.Root);
        var locks = new OperatingSystemSessionFileLocks();
        var dot = new DotWorkspaceStore(fixture.Root, locks, profile.RequireSame);
        var workspace = new WorkspaceStore(fixture.Root, locks, profile.RequireSame);
        var old = fixture.Root + "-renamed";
        Directory.Move(fixture.Root, old);
        try
        {
            Directory.CreateDirectory(fixture.Root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var replacement = Path.Combine(fixture.Root, "workspace.json");
            File.WriteAllText(replacement, "unchanged");
            Assert.ThrowsExactly<IOException>(profile.RequireSame);
            await Assert.ThrowsExactlyAsync<IOException>(() => workspace.UpdateAsync(state => state, CancellationToken.None));
            await Assert.ThrowsExactlyAsync<IOException>(() => dot.ReadAsync(CancellationToken.None));
            Assert.AreEqual("unchanged", File.ReadAllText(replacement));
        }
        finally
        {
            Directory.Delete(fixture.Root, recursive: true);
            Directory.Move(old, fixture.Root);
        }
    }

    [TestMethod]
    public void ExtendedAclOnPrivateRootOrNestedDirectoryIsRejected()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Assert.Inconclusive("The live test profile is supported only on macOS.");
            return;
        }
        using var fixture = new Fixture();
        var root = fixture.Root;
        fixture.Enroll(Guid.NewGuid());
        var directory = Directory.CreateDirectory(Path.Combine(fixture.Root, "nested"),
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute).FullName;
        foreach (var path in new[] { fixture.Root, directory })
        {
            Chmod("+a", "everyone allow list,search", path);
            try { Assert.ThrowsExactly<IOException>(() => LiveTestProfile.Open(root)); }
            finally { Chmod("-N", path); }
        }
        using var reopened = LiveTestProfile.Open(fixture.Root);
    }

    [TestMethod]
    public void SubstitutedProfileCacheChildrenAreRejectedBeforeUse()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Assert.Inconclusive("The live test profile is supported only on macOS.");
            return;
        }
        using var fixture = new Fixture();
        using var outside = new Fixture();
        fixture.Enroll(Guid.NewGuid());
        using var profile = LiveTestProfile.Open(fixture.Root);
        var sentinel = Path.Combine(outside.Root, "sentinel");
        File.WriteAllText(sentinel, "unchanged");
        foreach (var name in new[] { "logs", "codex" })
        {
            var link = Path.Combine(fixture.Root, name);
            Directory.CreateSymbolicLink(link, outside.Root);
            try { Assert.ThrowsExactly<IOException>(profile.RequireSame); }
            finally { Directory.Delete(link); }
        }
        var codex = Directory.CreateDirectory(Path.Combine(fixture.Root, "codex"),
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute).FullName;
        var home = Path.Combine(codex, "profile-id");
        Directory.CreateSymbolicLink(home, outside.Root);
        try { Assert.ThrowsExactly<IOException>(profile.RequireDefaultCodexTree); }
        finally { Directory.Delete(home); }
        Assert.AreEqual("unchanged", File.ReadAllText(sentinel));
    }

    private static void Chmod(params string[] arguments)
    {
        var start = new ProcessStartInfo("/bin/chmod") { UseShellExecute = false, RedirectStandardError = true };
        for (var index = 0; index < arguments.Length; index++)
            start.ArgumentList.Add(arguments[index]);
        using var command = Process.Start(start) ?? throw new InvalidOperationException("Could not run chmod for a synthetic fixture.");
        Assert.IsTrue(command.WaitForExit(5000));
        Assert.AreEqual(0, command.ExitCode, command.StandardError.ReadToEnd());
    }

    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    private sealed class Fixture : IDisposable
    {
        internal string Root { get; } = Path.Combine("/private/tmp", "parley-profile-test-" + Guid.NewGuid().ToString("N"));
        internal string Marker => Path.Combine(Root, LiveTestProfile.MarkerName);

        internal Fixture() => Directory.CreateDirectory(Root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        internal void Enroll(Guid id)
        {
            File.WriteAllText(Marker, LiveTestProfile.MarkerPrefix + id.ToString("N") + "\n");
            File.SetUnixFileMode(Marker, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
