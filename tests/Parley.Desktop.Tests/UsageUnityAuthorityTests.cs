using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Files;
using Parley.Desktop.Files.Usages;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class UsageUnityAuthorityTests
{
    [TestMethod]
    public async Task UnityAssemblyMetadataTakesPrecedenceOverGeneratedProjects()
    {
        using var folder = new TemporaryDirectory();
        var token = CancellationToken.None;
        var root = folder.Path;
        foreach (var name in new[] { "Assets/Core", "Assets/Linked", "Assets/Editor", "ProjectSettings" })
        {
            Directory.CreateDirectory(Path.Combine(root, name));
        }

        await File.WriteAllTextAsync(Path.Combine(root, "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: 6000.0", token);
        await File.WriteAllTextAsync(Path.Combine(root, "Assets", "Core", "Core.asmdef"), """{"name":"Game.Core"}""", token);
        await File.WriteAllTextAsync(Path.Combine(root, "Assets", "Linked", "Core.asmref"), """{"reference":"Game.Core"}""", token);
        await File.WriteAllTextAsync(Path.Combine(root, "Game.Core.csproj"), """
            <Project>
              <ItemGroup>
                <Compile Include="Assets/Core/Service.cs" />
                <Compile Include="Assets/Linked/Linked.cs" />
              </ItemGroup>
            </Project>
            """, token);
        await File.WriteAllTextAsync(Path.Combine(root, "Assembly-CSharp.csproj"), """
            <Project><ItemGroup><Compile Include="Assets/Runtime.cs" /></ItemGroup></Project>
            """, token);
        const string declaration = "public class Service { public void Execute() {} }";
        const string linked = "class Linked { void Run(Service service) { service.Execute(); } }";
        const string runtime = "public class Runtime { public void Run(Service service) { service.Execute(); } }";
        const string editor = """
            #if UNITY_EDITOR
            class EditorTool { void Use(Runtime runtime, Service service) { runtime.Run(service); service.Execute(); } }
            #endif
            """;
        var servicePath = Path.Combine("Assets", "Core", "Service.cs");
        var linkedPath = Path.Combine("Assets", "Linked", "Linked.cs");
        var runtimePath = Path.Combine("Assets", "Runtime.cs");
        var editorPath = Path.Combine("Assets", "Editor", "EditorTool.cs");
        await File.WriteAllTextAsync(Path.Combine(root, servicePath), declaration, token);
        await File.WriteAllTextAsync(Path.Combine(root, linkedPath), linked, token);
        await File.WriteAllTextAsync(Path.Combine(root, runtimePath), runtime, token);
        await File.WriteAllTextAsync(Path.Combine(root, editorPath), editor, token);
        var reader = new UsageSourceReader();
        var sources = await reader.ReadAsync(new ProjectFiles(root), new UsageSource(servicePath, declaration), token);
        var definition = sources.Single(source => source.Path == servicePath);
        Assert.AreEqual(Path.Combine("Assets", "Core", "Core.asmdef"), definition.Assembly?.Id);
        Assert.AreEqual(definition.Assembly?.Id, sources.Single(source => source.Path == linkedPath).Assembly?.Id);
        Assert.AreNotEqual(sources.Single(source => source.Path == runtimePath).Assembly?.Id, sources.Single(source => source.Path == editorPath).Assembly?.Id);
        var index = new CodeUsageAnalysis().Build(sources, token);
        var symbol = index.Find(servicePath, declaration.IndexOf("Execute", StringComparison.Ordinal));
        Assert.IsNotNull(symbol);
        Assert.HasCount(3, symbol.References);
        var runtimeMethod = index.Find(runtimePath, runtime.IndexOf("Run", StringComparison.Ordinal));
        Assert.IsNotNull(runtimeMethod);
        Assert.HasCount(1, runtimeMethod.References);
    }
}
