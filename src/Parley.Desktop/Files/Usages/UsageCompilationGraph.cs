using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Files.Usages;

internal sealed class UsageCompilationGraph(
    IReadOnlyDictionary<string, List<SyntaxTree>> groups,
    IReadOnlyDictionary<string, UsageAssembly> definitions,
    IReadOnlyList<MetadataReference> platformReferences)
{
    private const string ImplicitUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Net.Http;
        global using System.Threading;
        global using System.Threading.Tasks;
        """;

    private readonly Dictionary<string, CSharpCompilation> _completed = new(WorkspacePaths.Comparer);
    private readonly HashSet<string> _building = new(WorkspacePaths.Comparer);

    internal CSharpCompilation Get(string id, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_completed.TryGetValue(id, out var existing))
        {
            return existing;
        }

        if (!_building.Add(id))
        {
            throw new InvalidOperationException("The workspace contains cyclic assembly references.");
        }

        try
        {
            var definition = definitions[id];
            var references = new List<MetadataReference>(platformReferences);
            for (var i = 0; i < definition.References.Count; i++)
            {
                var reference = definition.References[i];
                if (groups.ContainsKey(reference))
                {
                    var compilation = Get(reference, token);
                    references.Add(compilation.ToMetadataReference());
                }
            }

            var trees = new List<SyntaxTree>(groups[id]);
            if (definition.ImplicitUsings)
            {
                var options = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: definition.Defines);
                trees.Add(CSharpSyntaxTree.ParseText(ImplicitUsings, options, cancellationToken: token));
            }

            var compilationOptions = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, concurrentBuild: false, allowUnsafe: true);
            var name = $"ParleyUsageAssembly{_completed.Count}";
            var result = CSharpCompilation.Create(name, trees, references, compilationOptions);
            _completed.Add(id, result);
            return result;
        }
        finally
        {
            _building.Remove(id);
        }
    }
}
