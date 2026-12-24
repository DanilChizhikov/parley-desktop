using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Files;
using Parley.Desktop.Files.Usages;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class UsageAssemblyTests
{
    [TestMethod]
    public async Task KeepsIdenticallyNamedTypesSeparateAndResolvesProjectReferences()
    {
        using var folder = new TemporaryDirectory();
        var token = CancellationToken.None;
        var first = Path.Combine(folder.Path, "First");
        var second = Path.Combine(folder.Path, "Second");
        var caller = Path.Combine(folder.Path, "Caller");
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(second);
        Directory.CreateDirectory(caller);
        const string declaration = "namespace Shared; public class Service { public void Run() {} }";
        const string use = "class Consumer { void Use(Shared.Service service) { service.Run(); } }";
        const string project = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>";
        await File.WriteAllTextAsync(Path.Combine(first, "First.csproj"), project, token);
        await File.WriteAllTextAsync(Path.Combine(second, "Second.csproj"), project, token);
        await File.WriteAllTextAsync(Path.Combine(caller, "Caller.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup><ProjectReference Include="../First/First.csproj" /></ItemGroup>
            </Project>
            """, token);
        await File.WriteAllTextAsync(Path.Combine(first, "Service.cs"), declaration, token);
        await File.WriteAllTextAsync(Path.Combine(second, "Service.cs"), declaration, token);
        await File.WriteAllTextAsync(Path.Combine(caller, "Consumer.cs"), use, token);
        var firstPath = Path.Combine("First", "Service.cs");
        var secondPath = Path.Combine("Second", "Service.cs");
        var callerPath = Path.Combine("Caller", "Consumer.cs");
        var files = new ProjectFiles(folder.Path);
        var current = new UsageSource(firstPath, declaration);
        var reader = new UsageSourceReader();
        var sources = await reader.ReadAsync(files, current, token);
        var analysis = new CodeUsageAnalysis();
        var index = analysis.Build(sources, token);
        var offset = declaration.IndexOf("Run", StringComparison.Ordinal);
        var firstSymbol = index.Find(firstPath, offset);
        var secondSymbol = index.Find(secondPath, offset);
        var calledSymbol = index.Find(callerPath, use.IndexOf("Run", StringComparison.Ordinal));
        Assert.IsNotNull(firstSymbol);
        Assert.IsNotNull(secondSymbol);
        Assert.IsNotNull(calledSymbol);
        Assert.AreNotEqual(firstSymbol.Id, secondSymbol.Id);
        Assert.AreEqual(firstSymbol.Id, calledSymbol.Id);
        Assert.HasCount(1, firstSymbol.References);
        Assert.HasCount(0, secondSymbol.References);
        Assert.AreEqual(callerPath, firstSymbol.References[0].Path);
    }

    [TestMethod]
    public async Task ResolvesUnityAssemblyReferencesAndIncludesNestedLibrarySource()
    {
        using var folder = new TemporaryDirectory();
        var token = CancellationToken.None;
        var assets = Path.Combine(folder.Path, "Assets");
        var first = Path.Combine(assets, "Library");
        var second = Path.Combine(assets, "Consumer");
        var settings = Path.Combine(folder.Path, "ProjectSettings");
        var generated = Path.Combine(folder.Path, "Library");
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(second);
        Directory.CreateDirectory(settings);
        Directory.CreateDirectory(generated);
        await File.WriteAllTextAsync(Path.Combine(settings, "ProjectVersion.txt"), "m_EditorVersion: 6000.0", token);
        await File.WriteAllTextAsync(Path.Combine(first, "Library.asmdef"), """{"name":"Test.Library"}""", token);
        await File.WriteAllTextAsync(Path.Combine(first, "Library.asmdef.meta"), "guid: abc123", token);
        await File.WriteAllTextAsync(Path.Combine(second, "Consumer.asmdef"), """{"name":"Test.Consumer","references":["GUID:abc123"]}""", token);
        const string declaration = "public class LibraryService { public int Value => 1; }";
        const string use = "class Consumer { int Use(LibraryService service) => service.Value; }";
        await File.WriteAllTextAsync(Path.Combine(first, "Service.cs"), declaration, token);
        await File.WriteAllTextAsync(Path.Combine(second, "Consumer.cs"), use, token);
        await File.WriteAllTextAsync(Path.Combine(generated, "Generated.cs"), "class Generated {}", token);
        var firstPath = Path.Combine("Assets", "Library", "Service.cs");
        var secondPath = Path.Combine("Assets", "Consumer", "Consumer.cs");
        var reader = new UsageSourceReader();
        var files = new ProjectFiles(folder.Path);
        var source = new UsageSource(firstPath, declaration);
        var sources = await reader.ReadAsync(files, source, token);
        Assert.HasCount(2, sources);
        var index = new CodeUsageAnalysis().Build(sources, token);
        var property = index.Find(firstPath, declaration.IndexOf("Value", StringComparison.Ordinal));
        Assert.IsNotNull(property);
        Assert.HasCount(1, property.References);
        Assert.AreEqual(secondPath, property.References[0].Path);
    }
}
