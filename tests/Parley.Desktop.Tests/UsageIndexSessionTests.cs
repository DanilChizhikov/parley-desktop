using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Files;
using Parley.Desktop.Files.Usages;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class UsageIndexSessionTests
{
    [TestMethod]
    public async Task MultiFolderWatcherIgnoresOnlyPhysicalUnityGeneratedPaths()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        await DialogTests.RunAsync(async () =>
        {
            using var temp = new TemporaryDirectory();
            var unity = Directory.CreateDirectory(Path.Combine(temp.Path, "unity")).FullName;
            var dotnet = Directory.CreateDirectory(Path.Combine(temp.Path, "Library")).FullName;
            Directory.CreateDirectory(Path.Combine(unity, "ProjectSettings"));
            Directory.CreateDirectory(Path.Combine(unity, "Library"));
            Directory.CreateDirectory(Path.Combine(dotnet, "Library"));
            await File.WriteAllTextAsync(Path.Combine(unity, "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: 6000.0", token);
            var generated = Path.Combine(unity, "Library", "Generated.cs");
            var keep = Path.Combine(dotnet, "Library", "Keep.cs");
            await File.WriteAllTextAsync(generated, "class Generated {}", token);
            await File.WriteAllTextAsync(keep, "class Keep {}", token);
            var folders = ProjectFolder.Add(ProjectFolder.Add([], unity), dotnet);
            var projectRoot = Directory.CreateDirectory(Path.Combine(temp.Path, "synthetic")).FullName;
            var path = Path.Combine(folders[1].Alias, "Library", "Keep.cs");
            using var session = new UsageIndexSession(new UsageSourceReader(), new CodeUsageAnalysis());
            session.SetRoot(new ProjectFiles(projectRoot, folders), token);
            session.Refresh();
            while (session.State == UsageIndexState.Indexing) await Task.Delay(30, token);
            Assert.AreEqual(UsageIndexState.Ready, session.State);
            var initial = session.Index;
            Assert.IsNotNull(initial);
            await File.WriteAllTextAsync(generated, "class UpdatedGenerated {}", token);
            await Task.Delay(1000, token);
            Assert.AreSame(initial, session.Index);
            await File.WriteAllTextAsync(keep, "class UpdatedKeep {}", token);
            // With no editor overlay, a real relevant watcher event invalidates
            // the index; refreshing then reads the actual updated source.
            while (session.State != UsageIndexState.None) await Task.Delay(30, token);
            session.Refresh();
            while (session.State == UsageIndexState.Indexing) await Task.Delay(30, token);
            Assert.AreEqual("class UpdatedKeep {}", session.Index?.Document(path)?.Text);
            return true;
        }, token);
    }

    [TestMethod]
    public async Task DiscardInvalidatesLiveOverlayBeforeSwitchingFiles()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        await DialogTests.RunAsync(async () =>
        {
            using var folder = new TemporaryDirectory();
            const string first = "class A { void Use(B b) { b.Run(); } }";
            const string dirty = "class A { void Use(B b) { b.Run(); b.Run(); } }";
            const string second = "class B { public void Run() {} }";
            await File.WriteAllTextAsync(Path.Combine(folder.Path, "A.cs"), first, token);
            await File.WriteAllTextAsync(Path.Combine(folder.Path, "B.cs"), second, token);
            var files = new ProjectFiles(folder.Path);
            using var session = new UsageIndexSession(new UsageSourceReader(), new CodeUsageAnalysis());
            session.SetRoot(files, token);
            var overlay = new UsageSource("A.cs", dirty);
            session.Update(overlay);
            while (session.State == UsageIndexState.Indexing)
            {
                await Task.Delay(30, token);
            }

            var offset = second.IndexOf("Run", StringComparison.Ordinal);
            Assert.AreEqual(2, session.Index?.Find("B.cs", offset)?.References.Count);
            session.ClearCurrent(invalidate: true);
            Assert.IsNull(session.Index);
            var current = new UsageSource("B.cs", second);
            session.Update(current);
            while (session.State == UsageIndexState.Indexing)
            {
                await Task.Delay(30, token);
            }

            Assert.AreEqual(1, session.Index?.Find("B.cs", offset)?.References.Count);
            return true;
        }, token);
    }
}
