using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Files;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class FileEditingTests
{
    [TestMethod]
    public async Task SavePreservesEncodingAndLineBreaksInTheOpenedWorktree()
    {
        using var temp = new TemporaryDirectory();
        var worktree = Directory.CreateDirectory(Path.Combine(temp.Path, "worktree"));
        var mainFile = Path.Combine(temp.Path, "file.txt");
        var worktreeFile = Path.Combine(worktree.FullName, "file.txt");
        var encoding = new UnicodeEncoding(false, true, true);
        await File.WriteAllTextAsync(mainFile, "leave alone");
        await File.WriteAllTextAsync(worktreeFile, "first\r\nsecond\r\n", encoding);
        var files = new ProjectFiles(worktree.FullName);
        var preview = await files.ReadAsync("file.txt", default);

        Assert.IsNotNull(preview.Format);
        var changed = ("changed\nsecond\n", preview.Format, preview.Revision);
        var saved = await files.SaveAsync("file.txt", changed, default);

        Assert.IsTrue(saved.Saved);
        Assert.AreEqual("leave alone", await File.ReadAllTextAsync(mainFile));
        var expected = encoding.Preamble.ToArray().Concat(encoding.GetBytes("changed\r\nsecond\r\n")).ToArray();
        CollectionAssert.AreEqual(expected, await File.ReadAllBytesAsync(worktreeFile));
        Assert.AreEqual(saved.Current, await files.ReadRevisionAsync("file.txt", default));
    }

    [TestMethod]
    public async Task AnOverwriteDecisionAppliesOnlyToTheObservedDiskRevision()
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "file.txt");
        await File.WriteAllTextAsync(path, "first");
        var files = new ProjectFiles(temp.Path);
        var preview = await files.ReadAsync("file.txt", default);
        Assert.IsNotNull(preview.Format);
        await File.WriteAllTextAsync(path, "external1");

        var stale = await files.SaveAsync("file.txt", ("edit", preview.Format, preview.Revision), default);
        Assert.IsFalse(stale.Saved);
        Assert.AreEqual("external1", await File.ReadAllTextAsync(path));

        await File.WriteAllTextAsync(path, "external2");
        var changedAgain = await files.SaveAsync("file.txt", ("edit", preview.Format, stale.Current), default);
        Assert.IsFalse(changedAgain.Saved);
        Assert.AreEqual("external2", await File.ReadAllTextAsync(path));

        var accepted = await files.SaveAsync("file.txt", ("edit", preview.Format, changedAgain.Current), default);
        Assert.IsTrue(accepted.Saved);
        Assert.AreEqual("edit", await File.ReadAllTextAsync(path));
    }
}
