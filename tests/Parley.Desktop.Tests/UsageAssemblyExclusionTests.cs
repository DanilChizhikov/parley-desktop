using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Files;
using Parley.Desktop.Files.Usages;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class UsageAssemblyExclusionTests
{
    [TestMethod]
    public async Task ExcludedNestedSourceDoesNotFallBackToOuterAssembly()
    {
        using var folder = new TemporaryDirectory();
        var token = CancellationToken.None;
        var child = Path.Combine(folder.Path, "Nested");
        Directory.CreateDirectory(child);
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "Outer.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />", token);
        await File.WriteAllTextAsync(Path.Combine(child, "Nested.csproj"), """
            <Project>
              <ItemGroup><Compile Include="Included.cs" /></ItemGroup>
            </Project>
            """, token);
        const string included = "class Included {}";
        const string excluded = "class Excluded {}";
        await File.WriteAllTextAsync(Path.Combine(child, "Included.cs"), included, token);
        await File.WriteAllTextAsync(Path.Combine(child, "Excluded.cs"), excluded, token);
        var includedPath = Path.Combine("Nested", "Included.cs");
        var excludedPath = Path.Combine("Nested", "Excluded.cs");
        var files = new ProjectFiles(folder.Path);
        var reader = new UsageSourceReader();
        var sources = await reader.ReadAsync(files, new UsageSource(includedPath, included), token);
        Assert.IsTrue(sources.Single(source => source.Path == excludedPath).AmbiguousAssembly);
        Assert.AreEqual(Path.Combine("Nested", "Nested.csproj"), sources.Single(source => source.Path == includedPath).Assembly?.Id);
        var index = new CodeUsageAnalysis().Build(sources, token);
        Assert.IsNull(index.Find(excludedPath, 6));
        Assert.IsNotNull(index.Find(includedPath, 6));
    }
}
