using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Files.Usages;

internal sealed class CodeUsageAnalysis
{
    private const int MaximumOccurrences = 300_000;

    private static readonly Lazy<MetadataReference[]> References = new(PlatformReferences);

    internal UsageIndex Build(IReadOnlyList<UsageSource> sources, CancellationToken token)
    {
        var trees = new SyntaxTree[sources.Count];
        var texts = new SourceText[sources.Count];
        var groups = new Dictionary<string, List<SyntaxTree>>(WorkspacePaths.Comparer);
        var definitions = new Dictionary<string, UsageAssembly>(WorkspacePaths.Comparer);
        for (var i = 0; i < sources.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var source = sources[i];
            texts[i] = SourceText.From(source.Text);
            var definition = source.Assembly ?? new UsageAssembly(string.Empty, []);
            var options = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: definition.Defines);
            trees[i] = CSharpSyntaxTree.ParseText(texts[i], options, source.Path, cancellationToken: token);
            if (source.AmbiguousAssembly)
            {
                continue;
            }

            if (!groups.TryGetValue(definition.Id, out var group))
            {
                group = [];
                groups.Add(definition.Id, group);
                definitions.Add(definition.Id, definition);
            }

            group.Add(trees[i]);
        }

        var graph = new UsageCompilationGraph(groups, definitions, References.Value);
        var symbols = new Dictionary<ISymbol, SymbolEntry>(SymbolEqualityComparer.Default);
        var sourceSymbols = new Dictionary<SourceSymbolKey, SymbolEntry>();
        var entries = new List<SymbolEntry>();
        var documents = new Dictionary<string, UsageDocument>(WorkspacePaths.Comparer);
        var occurrences = 0;
        for (var i = 0; i < trees.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            if (sources[i].AmbiguousAssembly)
            {
                documents.Add(sources[i].Path, new UsageDocument(sources[i].Text, [], []));
                continue;
            }

            var tree = trees[i];
            var text = texts[i];
            var compilation = graph.Get(sources[i].Assembly?.Id ?? string.Empty, token);
            var model = compilation.GetSemanticModel(tree, ignoreAccessibility: false);
            var root = tree.GetRoot(token);
            var bindings = new Dictionary<int, UsageBinding>();
            var declarations = new List<UsageBinding>();
            foreach (var node in root.DescendantNodes())
            {
                token.ThrowIfCancellationRequested();
                var declaration = DeclarationToken(node);
                if (declaration.RawKind != 0)
                {
                    var symbol = model.GetDeclaredSymbol(node, token);
                    if (Usable(symbol))
                    {
                        var location = Location(declaration, text);
                        var entry = Entry(symbol!, (symbols, sourceSymbols), entries);
                        entry.Declaration ??= location;
                        var binding = new UsageBinding(entry.Id, location);
                        declarations.Add(binding);
                        bindings.TryAdd(location.Offset, binding);
                        CheckLimit(++occurrences);
                    }
                }

                if (node is SimpleNameSyntax name)
                {
                    var symbol = ResolveName(model, name, token);
                    if (Usable(symbol) && (name.Identifier.ValueText != "var" || symbol!.Name == "var"))
                    {
                        var location = Location(name.Identifier, text);
                        var entry = Entry(symbol!, (symbols, sourceSymbols), entries);
                        entry.References.Add(location);
                        bindings.TryAdd(location.Offset, new UsageBinding(entry.Id, location));
                        CheckLimit(++occurrences);
                    }
                }
                else if (node is ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax or ConstructorInitializerSyntax)
                {
                    var symbol = model.GetSymbolInfo(node, token).Symbol;
                    if (Usable(symbol))
                    {
                        var syntaxToken = ConstructorToken(node);
                        if (syntaxToken.RawKind == 0)
                        {
                            continue;
                        }

                        var location = Location(syntaxToken, text);
                        var entry = Entry(symbol!, (symbols, sourceSymbols), entries);
                        entry.References.Add(location);
                        if (node is not ObjectCreationExpressionSyntax)
                        {
                            bindings.TryAdd(location.Offset, new UsageBinding(entry.Id, location));
                        }

                        CheckLimit(++occurrences);
                    }
                }
            }

            var sorted = bindings.Values.OrderBy(binding => binding.Location.Offset).ToArray();
            var sortedDeclarations = declarations.OrderBy(binding => binding.Location.Offset).ToArray();
            documents.Add(sources[i].Path, new UsageDocument(sources[i].Text, sorted, sortedDeclarations));
        }

        var results = new UsageSymbol[entries.Count];
        for (var i = 0; i < entries.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var entry = entries[i];
            var sites = entry.References.OrderBy(location => location.Path, WorkspacePaths.Comparer)
                .ThenBy(location => location.Offset).ToArray();
            results[i] = new UsageSymbol(entry.Id, entry.Name, entry.Kind, entry.Declaration, sites);
        }

        return new UsageIndex(documents, results);
    }

    private static ISymbol? ResolveName(SemanticModel model, SimpleNameSyntax name, CancellationToken token)
    {
        if (name.Parent is InvocationExpressionSyntax invocation && invocation.Expression == name)
        {
            return model.GetSymbolInfo(invocation, token).Symbol;
        }

        if (name.Parent is MemberAccessExpressionSyntax member && member.Name == name &&
            member.Parent is InvocationExpressionSyntax call && call.Expression == member)
        {
            return model.GetSymbolInfo(call, token).Symbol;
        }

        if (name.Parent is MemberBindingExpressionSyntax binding && binding.Name == name &&
            binding.Parent is InvocationExpressionSyntax conditional && conditional.Expression == binding)
        {
            return model.GetSymbolInfo(conditional, token).Symbol;
        }

        return model.GetSymbolInfo(name, token).Symbol;
    }

    private static SyntaxToken DeclarationToken(SyntaxNode node) => node switch
    {
        BaseTypeDeclarationSyntax type => type.Identifier,
        DelegateDeclarationSyntax type => type.Identifier,
        MethodDeclarationSyntax method => method.Identifier,
        ConstructorDeclarationSyntax constructor => constructor.Identifier,
        LocalFunctionStatementSyntax function => function.Identifier,
        PropertyDeclarationSyntax property => property.Identifier,
        EventDeclarationSyntax @event => @event.Identifier,
        VariableDeclaratorSyntax variable => variable.Identifier,
        ParameterSyntax parameter => parameter.Identifier,
        TypeParameterSyntax parameter => parameter.Identifier,
        EnumMemberDeclarationSyntax member => member.Identifier,
        ForEachStatementSyntax loop => loop.Identifier,
        SingleVariableDesignationSyntax designation => designation.Identifier,
        CatchDeclarationSyntax declaration => declaration.Identifier,
        _ => default,
    };

    private static SyntaxToken ConstructorToken(SyntaxNode node) => node switch
    {
        ObjectCreationExpressionSyntax { Type: SimpleNameSyntax name } => name.Identifier,
        ObjectCreationExpressionSyntax { Type: QualifiedNameSyntax name } => name.Right.Identifier,
        ObjectCreationExpressionSyntax { Type: AliasQualifiedNameSyntax name } => name.Name.Identifier,
        ImplicitObjectCreationExpressionSyntax creation => creation.NewKeyword,
        ConstructorInitializerSyntax initializer => initializer.ThisOrBaseKeyword,
        _ => default,
    };

    private static bool Usable(ISymbol? symbol) =>
        symbol is not null && symbol.Kind is not (SymbolKind.Namespace or SymbolKind.ErrorType) &&
        symbol is not ITypeSymbol { TypeKind: TypeKind.Error };

    private static SymbolEntry Entry(ISymbol symbol,
        (Dictionary<ISymbol, SymbolEntry> Metadata, Dictionary<SourceSymbolKey, SymbolEntry> Source) maps,
        List<SymbolEntry> entries)
    {
        var method = symbol as IMethodSymbol;
        var normalized = method?.ReducedFrom?.OriginalDefinition ?? method?.PartialDefinitionPart?.OriginalDefinition ?? symbol.OriginalDefinition;
        var key = SourceKey(normalized);
        if (key is { } sourceKey && maps.Source.TryGetValue(sourceKey, out var sourceEntry))
        {
            return sourceEntry;
        }

        if (key is null && maps.Metadata.TryGetValue(normalized, out var metadataEntry))
        {
            return metadataEntry;
        }

        var name = normalized is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor
            ? constructor.ContainingType.Name : normalized.Name;
        var kind = normalized is IMethodSymbol { MethodKind: MethodKind.Constructor } ? "Constructor" : normalized.Kind.ToString();
        var entry = new SymbolEntry(entries.Count, name, kind);
        if (key is { } defined)
        {
            maps.Source.Add(defined, entry);
        }
        else
        {
            maps.Metadata.Add(normalized, entry);
        }

        entries.Add(entry);
        return entry;
    }

    private static SourceSymbolKey? SourceKey(ISymbol symbol)
    {
        SourceSymbolKey? selected = null;
        var locations = symbol.Locations;
        for (var i = 0; i < locations.Length; i++)
        {
            var location = locations[i];
            if (!location.IsInSource || location.SourceTree is not { } tree)
            {
                continue;
            }

            var span = location.SourceSpan;
            var candidate = new SourceSymbolKey(tree.FilePath, span.Start, span.Length, symbol.Kind);
            if (selected is null || string.CompareOrdinal(candidate.Path, selected.Value.Path) < 0 ||
                candidate.Path == selected.Value.Path && candidate.Offset < selected.Value.Offset)
            {
                selected = candidate;
            }
        }

        return selected;
    }

    private static UsageLocation Location(SyntaxToken token, SourceText text)
    {
        var span = token.Span;
        var position = text.Lines.GetLinePosition(span.Start);
        return new UsageLocation(token.SyntaxTree!.FilePath, span.Start, span.Length, position.Line + 1, position.Character + 1);
    }

    private static void CheckLimit(int occurrences)
    {
        if (occurrences > MaximumOccurrences)
        {
            throw new InvalidOperationException("The workspace has too many symbols for code usage analysis.");
        }
    }

    private static MetadataReference[] PlatformReferences()
    {
        var paths = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string)?.Split(Path.PathSeparator) ?? [];
        var references = new List<MetadataReference>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < paths.Length; i++)
        {
            var path = paths[i];
            var name = Path.GetFileNameWithoutExtension(path);
            if ((name.StartsWith("System.", StringComparison.Ordinal) || name is "System" or "netstandard" or "Microsoft.CSharp") &&
                names.Add(name))
            {
                references.Add(MetadataReference.CreateFromFile(path));
            }
        }

        return references.ToArray();
    }

    private readonly record struct SourceSymbolKey(string Path, int Offset, int Length, SymbolKind Kind);

    private sealed class SymbolEntry(int id, string name, string kind)
    {
        internal int Id { get; } = id;
        internal string Name { get; } = name;
        internal string Kind { get; } = kind;
        internal UsageLocation? Declaration { get; set; }
        internal HashSet<UsageLocation> References { get; } = [];
    }
}
