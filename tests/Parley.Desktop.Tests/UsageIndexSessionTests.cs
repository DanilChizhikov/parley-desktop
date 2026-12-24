using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Files;
using Parley.Desktop.Files.Usages;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class UsageIndexSessionTests
{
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
