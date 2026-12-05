using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Files;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ProjectFileTests
{
    [TestMethod]
    public async Task ListingReadsOnlyTheRequestedFolderAndExcludesMetadata()
    {
        using var temp = new TemporaryDirectory();
        var nested = Directory.CreateDirectory(Path.Combine(temp.Path, "nested"));
        Directory.CreateDirectory(Path.Combine(temp.Path, ".parley"));
        await File.WriteAllTextAsync(Path.Combine(temp.Path, ".git"), "private");
        await File.WriteAllTextAsync(Path.Combine(nested.FullName, "code.cs"), "int i;");
        var files = new ProjectFiles(temp.Path);

        var roots = await files.ListAsync(string.Empty, default);
        var root = roots.Single();
        Assert.AreEqual("nested", root.Name);
        Assert.IsTrue(root.IsDirectory);
        var children = await files.ListAsync(root.RelativePath, default);
        Assert.AreEqual("code.cs", children.Single().Name);
    }

    [TestMethod]
    public async Task PreviewRejectsEscapesAndBoundsNonTextReads()
    {
        using var temp = new TemporaryDirectory();
        var root = Directory.CreateDirectory(Path.Combine(temp.Path, "project"));
        var outside = Path.Combine(temp.Path, "outside.txt");
        await File.WriteAllTextAsync(outside, "outside");
        await File.WriteAllBytesAsync(Path.Combine(root.FullName, "binary"), [0, 1, 2]);
        await using (var large = File.Create(Path.Combine(root.FullName, "large.txt")))
        {
            large.SetLength(ProjectFiles.MaximumPreviewBytes + 1L);
        }

        var files = new ProjectFiles(root.FullName);
        await Assert.ThrowsExactlyAsync<IOException>(() => files.ReadAsync("../outside.txt", default));
        Assert.AreEqual(FilePreviewState.Binary, (await files.ReadAsync("binary", default)).State);
        Assert.AreEqual(FilePreviewState.TooLarge, (await files.ReadAsync("large.txt", default)).State);
        if (!OperatingSystem.IsWindows())
        {
            File.CreateSymbolicLink(Path.Combine(root.FullName, "link"), outside);
            await Assert.ThrowsExactlyAsync<IOException>(() => files.ReadAsync("link", default));
        }
    }
}
