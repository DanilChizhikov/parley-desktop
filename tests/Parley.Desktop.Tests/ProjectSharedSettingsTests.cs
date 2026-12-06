using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Configuration;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ProjectSharedSettingsTests
{
    [TestMethod]
    public void RoundTripsSettingsWithStableFingerprint()
    {
        using var folder = new TemporaryDirectory();
        var settings = new ProjectSharedSettings { ExtraDirectories = ["../lib"], UseInstructionFiles = true, Instructions = "Be careful." };

        var written = ProjectSharedSettingsFile.Write(folder.Path, settings);
        var read = ProjectSharedSettingsFile.Read(folder.Path);

        Assert.IsNotNull(read);
        Assert.AreEqual(written, read.Value.Fingerprint);
        CollectionAssert.AreEqual(new[] { "../lib" }, read.Value.Settings.ExtraDirectories.ToArray());
        Assert.IsTrue(read.Value.Settings.UseInstructionFiles);
    }

    [TestMethod]
    public void ChangesFingerprintWhenFileChanges()
    {
        using var folder = new TemporaryDirectory();
        var first = ProjectSharedSettingsFile.Write(folder.Path, new ProjectSharedSettings { Instructions = "A" });
        File.WriteAllText(ProjectSharedSettingsFile.PathFor(folder.Path), "{\"instructions\":\"B\"}");

        var read = ProjectSharedSettingsFile.Read(folder.Path);

        Assert.AreNotEqual(first, read!.Value.Fingerprint);
        Assert.AreEqual("B", read.Value.Settings.Instructions);
    }

    [TestMethod]
    public void CollectsExistingDirectoriesAndInstructionFiles()
    {
        using var folder = new TemporaryDirectory();
        Directory.CreateDirectory(Path.Combine(folder.Path, "lib"));
        File.WriteAllText(Path.Combine(folder.Path, "AGENTS.md"), "Use tabs.");
        File.WriteAllText(Path.Combine(folder.Path, "notes.md"), "Run tests first.");
        var settings = new ProjectSharedSettings
        {
            ExtraDirectories = ["lib", "missing"], UseInstructionFiles = true, InstructionFiles = ["notes.md"], Instructions = "Be brief."
        };

        var directories = ProjectSharedContext.Directories(folder.Path, settings);
        var instructions = ProjectSharedContext.Instructions(folder.Path, settings);

        Assert.AreEqual(1, directories.Count);
        StringAssert.Contains(instructions, "From AGENTS.md:\nUse tabs.");
        StringAssert.Contains(instructions, "From notes.md:\nRun tests first.");
        StringAssert.EndsWith(instructions, "Be brief.");
    }
}
