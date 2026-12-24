using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Files;
using Parley.Desktop.Files.Usages;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class UsageAssemblyReferenceTests
{
    [TestMethod]
    public async Task ResolvesTransitiveSdkReferencesAndExplicitLinkedSource()
    {
        using var folder = new TemporaryDirectory();
        var token = CancellationToken.None;
        var root = folder.Path;
        foreach (var name in new[] { "App", "Middle", "Domain", "Shared" })
        {
            Directory.CreateDirectory(Path.Combine(root, name));
        }

        await File.WriteAllTextAsync(Path.Combine(root, "App", "App.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="../Middle/Middle.csproj" /></ItemGroup></Project>
            """, token);
        await File.WriteAllTextAsync(Path.Combine(root, "Middle", "Middle.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="../Domain/Domain.csproj" /></ItemGroup></Project>
            """, token);
        await File.WriteAllTextAsync(Path.Combine(root, "Domain", "Domain.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk"><ItemGroup><Compile Include="../Shared/Service.cs" /></ItemGroup></Project>
            """, token);
        const string declaration = "public class Service { public void Execute() {} }";
        const string caller = "class App { void Run(Service service) { service.Execute(); } }";
        await File.WriteAllTextAsync(Path.Combine(root, "Shared", "Service.cs"), declaration, token);
        await File.WriteAllTextAsync(Path.Combine(root, "App", "App.cs"), caller, token);
        var servicePath = Path.Combine("Shared", "Service.cs");
        var callerPath = Path.Combine("App", "App.cs");
        var files = new ProjectFiles(root);
        var current = new UsageSource(callerPath, caller);
        var reader = new UsageSourceReader();
        var sources = await reader.ReadAsync(files, current, token);
        var source = sources.Single(item => item.Path == servicePath);
        Assert.AreEqual(Path.Combine("Domain", "Domain.csproj"), source.Assembly?.Id);
        var index = new CodeUsageAnalysis().Build(sources, token);
        var symbol = index.Find(servicePath, declaration.IndexOf("Execute", StringComparison.Ordinal));
        var reference = index.Find(callerPath, caller.IndexOf("Execute", StringComparison.Ordinal));
        Assert.IsNotNull(symbol);
        Assert.IsNotNull(reference);
        Assert.AreEqual(symbol.Id, reference.Id);
        Assert.HasCount(1, symbol.References);
    }

    [TestMethod]
    public async Task ResolvesAsmrefByGuidAndRejectsUnknownAssemblyMembership()
    {
        using var folder = new TemporaryDirectory();
        var token = CancellationToken.None;
        var root = folder.Path;
        foreach (var name in new[] { "Core", "Linked", "Unknown" })
        {
            Directory.CreateDirectory(Path.Combine(root, name));
        }

        await File.WriteAllTextAsync(Path.Combine(root, "Core", "Core.asmdef"), """{"name":"Project.Core"}""", token);
        await File.WriteAllTextAsync(Path.Combine(root, "Core", "Core.asmdef.meta"), "guid: core-guid", token);
        await File.WriteAllTextAsync(Path.Combine(root, "Linked", "Core.asmref"), """{"reference":"GUID:core-guid"}""", token);
        await File.WriteAllTextAsync(Path.Combine(root, "Unknown", "Missing.asmref"), """{"reference":"GUID:unknown"}""", token);
        const string declaration = "internal class CoreService { internal void Execute() {} }";
        const string caller = "class Caller { void Run(CoreService service) { service.Execute(); } }";
        await File.WriteAllTextAsync(Path.Combine(root, "Core", "Service.cs"), declaration, token);
        await File.WriteAllTextAsync(Path.Combine(root, "Linked", "Caller.cs"), caller, token);
        await File.WriteAllTextAsync(Path.Combine(root, "Unknown", "Other.cs"), caller, token);
        var servicePath = Path.Combine("Core", "Service.cs");
        var callerPath = Path.Combine("Linked", "Caller.cs");
        var unknownPath = Path.Combine("Unknown", "Other.cs");
        var files = new ProjectFiles(root);
        var reader = new UsageSourceReader();
        var sources = await reader.ReadAsync(files, new UsageSource(callerPath, caller), token);
        Assert.AreEqual(Path.Combine("Core", "Core.asmdef"), sources.Single(item => item.Path == callerPath).Assembly?.Id);
        Assert.IsTrue(sources.Single(item => item.Path == unknownPath).AmbiguousAssembly);
        var index = new CodeUsageAnalysis().Build(sources, token);
        var symbol = index.Find(servicePath, declaration.IndexOf("Execute", StringComparison.Ordinal));
        var reference = index.Find(callerPath, caller.IndexOf("Execute", StringComparison.Ordinal));
        Assert.IsNotNull(symbol);
        Assert.IsNotNull(reference);
        Assert.AreEqual(symbol.Id, reference.Id);
        Assert.HasCount(1, symbol.References);
        Assert.IsNull(index.Find(unknownPath, caller.IndexOf("Execute", StringComparison.Ordinal)));
    }
}
