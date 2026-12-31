using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Files;
using Parley.Desktop.Files.Usages;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class UsageUnityAuthorityTests
{
    [TestMethod]
    public async Task MultiFolderUnityWithoutDescriptorsKeepsRuntimeEditorDefaults()
    {
        using var temp = new TemporaryDirectory();
        var unity = Directory.CreateDirectory(Path.Combine(temp.Path, "unity")).FullName;
        var dotnet = Directory.CreateDirectory(Path.Combine(temp.Path, "dotnet")).FullName;
        Directory.CreateDirectory(Path.Combine(unity, "ProjectSettings"));
        Directory.CreateDirectory(Path.Combine(unity, "Assets", "Editor"));
        const string declared = "public class Service { public void Execute() {} }";
        const string referenced = "#if UNITY_EDITOR\nclass Use { void Run(Service s) { s.Execute(); } }\n#endif";
        await File.WriteAllTextAsync(Path.Combine(unity, "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: 6000.0");
        await File.WriteAllTextAsync(Path.Combine(unity, "Assets", "Service.cs"), declared);
        await File.WriteAllTextAsync(Path.Combine(unity, "Assets", "Editor", "Use.cs"), referenced);
        await File.WriteAllTextAsync(Path.Combine(dotnet, "Use.cs"), "class Use { void Run(Service s) { s.Execute(); } }");
        var roots = ProjectFolder.Add(ProjectFolder.Add([], unity), dotnet);
        var synthetic = Directory.CreateDirectory(Path.Combine(temp.Path, "synthetic")).FullName;
        var token = CancellationToken.None;
        var sources = await new UsageSourceReader().ReadAsync(new ProjectFiles(synthetic, roots), null, token);
        var source = Path.Combine(roots[0].Alias, "Assets", "Service.cs");
        var editor = Path.Combine(roots[0].Alias, "Assets", "Editor", "Use.cs");
        var other = Path.Combine(roots[1].Alias, "Use.cs");
        var symbol = new CodeUsageAnalysis().Build(sources, token).Find(source, declared.IndexOf("Execute", StringComparison.Ordinal));
        Assert.IsNotNull(symbol);
        Assert.AreEqual(editor, symbol.References.Single().Path);
        Assert.AreNotEqual(sources.Single(item => item.Path == source).Assembly?.Id, sources.Single(item => item.Path == other).Assembly?.Id);
    }

    [TestMethod]
    public async Task ConnectedUnityRootsKeepTheirOwnDefaultAndNamedAssemblyBindings()
    {
        using var temp = new TemporaryDirectory();
        var left = Directory.CreateDirectory(Path.Combine(temp.Path, "left")).FullName;
        var right = Directory.CreateDirectory(Path.Combine(temp.Path, "right")).FullName;
        var dotnet = Directory.CreateDirectory(Path.Combine(temp.Path, "dotnet")).FullName;
        var token = CancellationToken.None;
        const string definition = "public class Service { public void Execute() {} }";
        const string named = "public class Named { public void Call() {} }";
        const string runtime = "class Runtime { void Use(Service s) { s.Execute(); } void Use(Named n) { n.Call(); } }";
        const string editor = "#if UNITY_EDITOR\nclass EditorUse { void Use(Service s) { s.Execute(); } }\n#endif";
        const string alias = "class AliasUse { void Use(Named n) { n.Call(); } }";
        const string guid = "000000000000000000000000000000ab";
        foreach (var root in new[] { left, right })
        {
            foreach (var directory in new[] { "ProjectSettings", "Assets/Editor", "Assets/Named", "Assets/Alias", "Assets/ByName" })
                Directory.CreateDirectory(Path.Combine(root, directory));
            await File.WriteAllTextAsync(Path.Combine(root, "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: 6000.0");
            await File.WriteAllTextAsync(Path.Combine(root, "Assets", "Service.cs"), definition);
            await File.WriteAllTextAsync(Path.Combine(root, "Assets", "Runtime.cs"), runtime);
            await File.WriteAllTextAsync(Path.Combine(root, "Assets", "Editor", "Editor.cs"), editor);
            await File.WriteAllTextAsync(Path.Combine(root, "Assets", "Named", "Named.cs"), named);
            await File.WriteAllTextAsync(Path.Combine(root, "Assets", "Named", "Shared.asmdef"), """{"name":"Game.Shared"}""");
            await File.WriteAllTextAsync(Path.Combine(root, "Assets", "Named", "Shared.asmdef.meta"), $"guid: {guid}");
            await File.WriteAllTextAsync(Path.Combine(root, "Assets", "Alias", "Shared.asmref"), $$"""{"reference":"GUID:{{guid}}"}""");
            await File.WriteAllTextAsync(Path.Combine(root, "Assets", "Alias", "Alias.cs"), alias);
            await File.WriteAllTextAsync(Path.Combine(root, "Assets", "ByName", "Named.asmref"), """{"reference":"Game.Shared"}""");
            await File.WriteAllTextAsync(Path.Combine(root, "Assets", "ByName", "ByName.cs"), alias.Replace("AliasUse", "ByNameUse"));
        }
        await File.WriteAllTextAsync(Path.Combine(dotnet, "Standalone.cs"), "class Standalone { void Use(Named n) { n.Call(); } }");
        var roots = ProjectFolder.Add(ProjectFolder.Add(ProjectFolder.Add([], left), right), dotnet);
        var synthetic = Directory.CreateDirectory(Path.Combine(temp.Path, "synthetic")).FullName;
        var sources = await new UsageSourceReader().ReadAsync(new ProjectFiles(synthetic, roots), null, token);
        string At(int i, params string[] path) => Path.Combine(new[] { roots[i].Alias }.Concat(path).ToArray());
        var index = new CodeUsageAnalysis().Build(sources, token);
        for (var i = 0; i < 2; i++)
        {
            var service = At(i, "Assets", "Service.cs");
            var namedPath = At(i, "Assets", "Named", "Named.cs");
            var asmdef = At(i, "Assets", "Named", "Shared.asmdef");
            Assert.AreEqual(asmdef, sources.Single(source => source.Path == At(i, "Assets", "Alias", "Alias.cs")).Assembly?.Id);
            Assert.AreEqual(asmdef, sources.Single(source => source.Path == At(i, "Assets", "ByName", "ByName.cs")).Assembly?.Id);
            var runtimeAssembly = sources.Single(source => source.Path == service).Assembly;
            var editorAssembly = sources.Single(source => source.Path == At(i, "Assets", "Editor", "Editor.cs")).Assembly;
            Assert.IsNotNull(runtimeAssembly);
            Assert.IsNotNull(editorAssembly);
            Assert.AreNotEqual(runtimeAssembly.Id, editorAssembly.Id);
            Assert.IsTrue(editorAssembly.References.Contains(runtimeAssembly.Id));
            var execution = index.Find(service, definition.IndexOf("Execute", StringComparison.Ordinal));
            Assert.IsNotNull(execution);
            CollectionAssert.AreEquivalent(new[] { At(i, "Assets", "Runtime.cs"), At(i, "Assets", "Editor", "Editor.cs") },
                execution.References.Select(reference => reference.Path).ToArray());
            var call = index.Find(namedPath, named.IndexOf("Call", StringComparison.Ordinal));
            Assert.IsNotNull(call);
            CollectionAssert.AreEquivalent(new[] { At(i, "Assets", "Runtime.cs"), At(i, "Assets", "Alias", "Alias.cs"), At(i, "Assets", "ByName", "ByName.cs") },
                call.References.Select(reference => reference.Path).ToArray());
        }
        Assert.AreNotEqual(sources.Single(source => source.Path == At(0, "Assets", "Service.cs")).Assembly?.Id,
            sources.Single(source => source.Path == At(1, "Assets", "Service.cs")).Assembly?.Id);
        var standalone = sources.Single(source => source.Path == At(2, "Standalone.cs"));
        Assert.IsNotNull(standalone.Assembly);
        Assert.IsEmpty(standalone.Assembly.References);
        Assert.IsNull(index.Find(standalone.Path, standalone.Text.IndexOf("Call", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task ExplicitPhysicalProjectReferenceAcrossConnectedRootsStillBinds()
    {
        using var temp = new TemporaryDirectory();
        var client = Directory.CreateDirectory(Path.Combine(temp.Path, "actual-client")).FullName;
        var library = Directory.CreateDirectory(Path.Combine(temp.Path, "actual-library")).FullName;
        var token = CancellationToken.None;
        const string service = "public class Service { public void Execute() {} }";
        const string use = "class Client { void Use(Service s) { s.Execute(); } }";
        await File.WriteAllTextAsync(Path.Combine(client, "Client.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="../actual-library/Library.csproj" /></ItemGroup></Project>
            """);
        await File.WriteAllTextAsync(Path.Combine(library, "Library.csproj"), """<Project Sdk="Microsoft.NET.Sdk" />""");
        await File.WriteAllTextAsync(Path.Combine(client, "Client.cs"), use);
        await File.WriteAllTextAsync(Path.Combine(library, "Service.cs"), service);
        var folders = new ProjectFolder[] { new("client", client), new("library", library) };
        var synthetic = Directory.CreateDirectory(Path.Combine(temp.Path, "synthetic")).FullName;
        var sources = await new UsageSourceReader().ReadAsync(new ProjectFiles(synthetic, folders), null, token);
        var clientPath = Path.Combine("client", "Client.cs");
        var servicePath = Path.Combine("library", "Service.cs");
        Assert.IsTrue(sources.Single(source => source.Path == clientPath).Assembly!.References.Contains(Path.Combine("library", "Library.csproj")));
        var symbol = new CodeUsageAnalysis().Build(sources, token).Find(servicePath, service.IndexOf("Execute", StringComparison.Ordinal));
        Assert.IsNotNull(symbol);
        Assert.AreEqual(clientPath, symbol.References.Single().Path);
    }

    [TestMethod]
    public async Task MultiFolderUsageScanIgnoresOnlyUnityGeneratedRootsAndOverlay()
    {
        using var temp = new TemporaryDirectory();
        var unity = Directory.CreateDirectory(Path.Combine(temp.Path, "unity")).FullName;
        var dotnet = Directory.CreateDirectory(Path.Combine(temp.Path, "Library")).FullName;
        foreach (var directory in new[] { "ProjectSettings", "Library", "Temp", "Assets/Library" })
            Directory.CreateDirectory(Path.Combine(unity, directory));
        Directory.CreateDirectory(Path.Combine(dotnet, "Library"));
        await File.WriteAllTextAsync(Path.Combine(unity, "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: 6000.0");
        await File.WriteAllTextAsync(Path.Combine(unity, "Library", "Generated.cs"), "class Generated {} ");
        await File.WriteAllTextAsync(Path.Combine(unity, "Temp", "Scratch.cs"), "class Scratch {} ");
        await File.WriteAllTextAsync(Path.Combine(unity, "Assets", "Library", "Real.cs"), "class Real {} ");
        await File.WriteAllTextAsync(Path.Combine(dotnet, "Library", "Keep.cs"), "class Keep {} ");
        var folders = ProjectFolder.Add(ProjectFolder.Add([], unity), dotnet);
        var synthetic = Directory.CreateDirectory(Path.Combine(temp.Path, "synthetic")).FullName;
        var files = new ProjectFiles(synthetic, folders);
        var reader = new UsageSourceReader();
        var overlay = new UsageSource(Path.Combine(folders[0].Alias, "Library", "Generated.cs"), "class Overlay {} ");
        var sources = await reader.ReadAsync(files, overlay, CancellationToken.None);
        CollectionAssert.AreEquivalent(new[] { Path.Combine(folders[0].Alias, "Assets", "Library", "Real.cs"),
            Path.Combine(folders[1].Alias, "Library", "Keep.cs") }, sources.Select(source => source.Path).ToArray());
        Assert.IsTrue(UsageSourceReader.IsIgnored(files, overlay.Path));
        Assert.IsFalse(UsageSourceReader.IsIgnored(files, Path.Combine(folders[1].Alias, "Library", "Keep.cs")));
        Assert.IsTrue(UsageSourceReader.IsIgnored(Path.Combine("Library", "Generated.cs"), UsageSourceReader.IsUnityRoot(unity)));
        Assert.IsFalse(UsageSourceReader.IsIgnored(Path.Combine("Library", "Keep.cs"), UsageSourceReader.IsUnityRoot(dotnet)));
    }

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
