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
        var options = new CSharpParseOptions(LanguageVersion.Preview);
        for (var i = 0; i < sources.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var source = sources[i];
            texts[i] = SourceText.From(source.Text);
            trees[i] = CSharpSyntaxTree.ParseText(texts[i], options, source.Path, cancellationToken: token);
        }

        var compilationOptions = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, concurrentBuild: false, allowUnsafe: true);
        var compilation = CSharpCompilation.Create("ParleyUsageAnalysis", trees, References.Value, compilationOptions);
        var symbols = new Dictionary<ISymbol, SymbolEntry>(SymbolEqualityComparer.Default);
        var entries = new List<SymbolEntry>();
        var documents = new Dictionary<string, UsageDocument>(WorkspacePaths.Comparer);
        var occurrences = 0;
        for (var i = 0; i < trees.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var tree = trees[i];
            var text = texts[i];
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
                        var entry = Entry(symbol!, symbols, entries);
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
                        var entry = Entry(symbol!, symbols, entries);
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
                        var entry = Entry(symbol!, symbols, entries);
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

    private static SymbolEntry Entry(ISymbol symbol, Dictionary<ISymbol, SymbolEntry> symbols, List<SymbolEntry> entries)
    {
        var normalized = symbol is IMethodSymbol { ReducedFrom: { } method } ? method.OriginalDefinition : symbol.OriginalDefinition;
        if (symbols.TryGetValue(normalized, out var entry))
        {
            return entry;
        }

        var name = normalized is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor
            ? constructor.ContainingType.Name : normalized.Name;
        var kind = normalized is IMethodSymbol { MethodKind: MethodKind.Constructor } ? "Constructor" : normalized.Kind.ToString();
        entry = new SymbolEntry(entries.Count, name, kind);
        symbols.Add(normalized, entry);
        entries.Add(entry);
        return entry;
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

    private sealed class SymbolEntry(int id, string name, string kind)
    {
        internal int Id { get; } = id;
        internal string Name { get; } = name;
        internal string Kind { get; } = kind;
        internal UsageLocation? Declaration { get; set; }
        internal HashSet<UsageLocation> References { get; } = [];
    }
}
