using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Files;
using Parley.Desktop.Files.Usages;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class CodeUsageTests
{
    [TestMethod]
    public void ResolvesOverloadsAndScopesWithoutMatchingCommentsOrStrings()
    {
        var first = new UsageSource("A.cs", """
            class A
            {
                private int value;
                public int Value => value;
                public void Run(int arg)
                {
                    int count = arg;
                    value = count;
                    Other(count);
                }
                public void Run(string arg)
                {
                    string count = arg;
                    Other(count);
                }
                void Other(int arg) {}
                void Other(string arg) {}
            }
            """);
        var second = new UsageSource("B.cs", """
            class B
            {
                void Use(A a)
                {
                    a.Run(1);
                    a.Run("Run");
                    // a.Run(2);
                    var text = a.Value;
                }
            }
            """);
        var analysis = new CodeUsageAnalysis();
        var index = analysis.Build([first, second], CancellationToken.None);
        var method = index.Find(first.Path, first.Text.IndexOf("Run(int", StringComparison.Ordinal));
        var overload = index.Find(first.Path, first.Text.IndexOf("Run(string", StringComparison.Ordinal));
        Assert.IsNotNull(method);
        Assert.IsNotNull(overload);
        Assert.AreNotEqual(method.Id, overload.Id);
        Assert.HasCount(1, method.References);
        Assert.HasCount(1, overload.References);
        Assert.AreEqual(second.Text.IndexOf("Run(1)", StringComparison.Ordinal), method.References[0].Offset);
        Assert.AreEqual(second.Text.IndexOf("Run(\"Run\")", StringComparison.Ordinal), overload.References[0].Offset);
        var local = index.Find(first.Path, first.Text.IndexOf("count = arg", StringComparison.Ordinal));
        var otherLocal = index.Find(first.Path, first.Text.LastIndexOf("count = arg", StringComparison.Ordinal));
        Assert.IsNotNull(local);
        Assert.IsNotNull(otherLocal);
        Assert.AreNotEqual(local.Id, otherLocal.Id);
        Assert.HasCount(2, local.References);
        Assert.HasCount(1, otherLocal.References);
        var field = index.Find(first.Path, first.Text.IndexOf("value;", StringComparison.Ordinal));
        var property = index.Find(first.Path, first.Text.IndexOf("Value =>", StringComparison.Ordinal));
        var parameter = index.Find(first.Path, first.Text.IndexOf("arg)", StringComparison.Ordinal));
        Assert.IsNotNull(field);
        Assert.IsNotNull(property);
        Assert.IsNotNull(parameter);
        Assert.HasCount(2, field.References);
        Assert.HasCount(1, property.References);
        Assert.HasCount(1, parameter.References);
        Assert.IsNull(index.Find(second.Path, second.Text.IndexOf("Run(2)", StringComparison.Ordinal)));
        Assert.IsNull(index.Find(second.Path, second.Text.IndexOf("\"Run\"", StringComparison.Ordinal) + 1));
        var document = index.Document(first.Path);
        Assert.IsNotNull(document);
        Assert.IsTrue(document.Declarations.Any(lens => lens.SymbolId == method.Id));
    }

    [TestMethod]
    public void ResolvesGenericAndConstructorReferencesAndExactColumns()
    {
        var source = new UsageSource("A.cs", """
            class Box<T>
            {
                public Box() {}
                public T Read(T value) => value;
            }
            class B
            {
                void Use()
                {
                    var box = new Box<int>();
                    var x = box.Read(42);
                }
            }
            """);
        var index = new CodeUsageAnalysis().Build([source], CancellationToken.None);
        var type = index.Find(source.Path, source.Text.IndexOf("Box<T>", StringComparison.Ordinal));
        var ctor = index.Find(source.Path, source.Text.IndexOf("Box()", StringComparison.Ordinal));
        var method = index.Find(source.Path, source.Text.IndexOf("Read(T", StringComparison.Ordinal));
        Assert.IsNotNull(type);
        Assert.IsNotNull(ctor);
        Assert.IsNotNull(method);
        Assert.HasCount(1, type.References);
        Assert.HasCount(1, ctor.References);
        Assert.HasCount(1, method.References);
        Assert.AreEqual("Read", source.Text.Substring(method.References[0].Offset, method.References[0].Length));
        Assert.AreEqual(11, method.References[0].Line);
        Assert.AreEqual(21, method.References[0].Column);
    }

    [TestMethod]
    public async Task ReadsOnlyCSharpInWorktreeAndUsesLiveEditorText()
    {
        using var temporary = new TemporaryDirectory();
        var root = Path.Combine(temporary.Path, "project");
        Directory.CreateDirectory(root);
        var excluded = Path.Combine(root, "obj");
        Directory.CreateDirectory(excluded);
        await File.WriteAllTextAsync(Path.Combine(root, "A.cs"), "class Old {}");
        await File.WriteAllTextAsync(Path.Combine(excluded, "Generated.cs"), "class Generated {}");
        await File.WriteAllTextAsync(Path.Combine(root, "note.txt"), "class NotCode {}");
        var outside = Path.Combine(temporary.Path, "Outside.cs");
        await File.WriteAllTextAsync(outside, "class Outside {}");
        if (!OperatingSystem.IsWindows())
        {
            File.CreateSymbolicLink(Path.Combine(root, "Link.cs"), outside);
        }

        var files = new ProjectFiles(root);
        var current = new UsageSource("A.cs", "class Live {}");
        var reader = new UsageSourceReader();
        var sources = await reader.ReadAsync(files, current, CancellationToken.None);
        Assert.HasCount(1, sources);
        Assert.AreEqual(current, sources[0]);
        var index = new CodeUsageAnalysis().Build(sources, CancellationToken.None);
        Assert.IsNotNull(index.Find("A.cs", 6));
    }
}
