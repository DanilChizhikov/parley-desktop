using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Files.Usages;

internal sealed class UsageAssemblyMap
{
    private const string DefaultId = "";
    private const string UnityRuntimeId = ".unity/runtime";
    private const string UnityEditorId = ".unity/editor";
    private const int MaximumMetadataCharacters = 8 * 1024 * 1024;

    internal async Task<IReadOnlyList<UsageSource>> AssignAsync(ProjectFiles files,
        (IReadOnlyList<UsageSource> Sources, IReadOnlyList<string> Descriptors) input, CancellationToken token)
    {
        var scopes = files.Folders.Count == 0
            ? new[] { new RootScope(string.Empty, files.Root, UsageSourceReader.IsUnityRoot(files.Root)) }
            : files.Folders.Select(folder => new RootScope(folder.Alias, folder.Path, UsageSourceReader.IsUnityRoot(folder.Path))).ToArray();
        if (scopes.Length == 1 && scopes[0].Alias.Length == 0 && input.Descriptors.Count == 0 && !scopes[0].Unity)
        {
            return input.Sources;
        }

        var descriptors = new List<Descriptor>();
        var characters = 0;
        for (var i = 0; i < input.Descriptors.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var path = input.Descriptors[i];
            var directory = Path.GetDirectoryName(path) ?? string.Empty;
            var extension = Path.GetExtension(path);
            var unity = extension.Equals(".asmdef", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".asmref", StringComparison.OrdinalIgnoreCase);
            var preview = await files.ReadAsync(path, token).ConfigureAwait(false);
            if (preview is not { State: FilePreviewState.Text, Text: { } text })
            {
                descriptors.Add(InvalidDescriptor(path, directory, unity));
                continue;
            }

            characters += text.Length;
            if (characters > MaximumMetadataCharacters)
            {
                throw new InvalidOperationException("The workspace assembly definitions exceed the analysis limit.");
            }

            if (extension.Equals(".asmref", StringComparison.OrdinalIgnoreCase))
            {
                var reference = ReadUnityReference(path, directory, text);
                descriptors.Add(reference ?? InvalidDescriptor(path, directory, true));
            }
            else if (unity)
            {
                var assembly = ReadUnity(path, directory, text);
                if (assembly is null)
                {
                    descriptors.Add(InvalidDescriptor(path, directory, true));
                    continue;
                }

                var meta = path + ".meta";
                try
                {
                    var metadata = await files.ReadAsync(meta, token).ConfigureAwait(false);
                    assembly.Guid = ReadGuid(metadata.Text);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                }

                descriptors.Add(assembly);
            }
            else
            {
                var project = ReadProject(files, ScopeOf(scopes, path), (path, directory, text));
                descriptors.Add(project ?? InvalidDescriptor(path, directory, false));
            }
        }

        var assemblies = CreateAssemblies(descriptors, scopes);
        var result = new UsageSource[input.Sources.Count];
        for (var i = 0; i < input.Sources.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var source = input.Sources[i];
            var scope = ScopeOf(scopes, source.Path);
            var localPath = scope.Local(source.Path);
            var unitySource = scope.Unity && (InDirectory(localPath, "Assets") || InDirectory(localPath, "Packages"));
            var match = SelectDescriptor(source.Path, descriptors, unitySource);
            if (match.Ambiguous || match.Descriptor is { Invalid: true })
            {
                result[i] = source with { AmbiguousAssembly = true };
            }
            else if (match.Descriptor is { } descriptor)
            {
                result[i] = source with { Assembly = assemblies[descriptor.AliasId ?? descriptor.Id] };
            }
            else
            {
                var id = scope.Qualify(unitySource ? UnityDefault(localPath) : DefaultId);
                result[i] = source with { Assembly = assemblies[id] };
            }
        }

        return result;
    }

    private static (Descriptor? Descriptor, bool Ambiguous) SelectDescriptor(string source, IReadOnlyList<Descriptor> descriptors, bool unitySource)
    {
        var unityBoundary = unitySource || descriptors.Any(item => item.Unity && InDirectory(source, item.Directory));
        Descriptor? best = null;
        Descriptor? explicitOwner = null;
        var ambiguous = false;
        var explicitAmbiguous = false;
        var nearestBoundary = -1;
        for (var index = 0; index < descriptors.Count; index++)
        {
            var candidate = descriptors[index];
            if ((!unityBoundary || candidate.Unity) && InDirectory(source, candidate.Directory))
            {
                nearestBoundary = Math.Max(nearestBoundary, candidate.Directory.Length);
            }
        }

        for (var i = 0; i < descriptors.Count; i++)
        {
            var descriptor = descriptors[i];
            if (unityBoundary && !descriptor.Unity)
            {
                continue;
            }

            var inside = InDirectory(source, descriptor.Directory);
            var explicitSource = !descriptor.Unity && descriptor.Includes.Contains(source) && !descriptor.Excludes.Contains(source);
            if (explicitSource)
            {
                explicitAmbiguous |= explicitOwner is not null;
                explicitOwner = descriptor;
            }

            if (!inside || descriptor.Directory.Length != nearestBoundary ||
                !descriptor.Unity && (!descriptor.DefaultCompile && !explicitSource || descriptor.Excludes.Contains(source)))
            {
                continue;
            }

            if (best is null || descriptor.Directory.Length > best.Directory.Length ||
                descriptor.Directory.Length == best.Directory.Length && descriptor.Unity && !best.Unity)
            {
                best = descriptor;
                ambiguous = false;
                continue;
            }

            if (descriptor.Directory.Length == best.Directory.Length && descriptor.Unity == best.Unity)
            {
                var explicitBest = best.Includes.Contains(source);
                if (explicitSource && !explicitBest)
                {
                    best = descriptor;
                    ambiguous = false;
                }
                else if (explicitSource == explicitBest)
                {
                    ambiguous = true;
                }
            }
        }

        if (explicitAmbiguous || explicitOwner is not null && best is not null && !ReferenceEquals(explicitOwner, best))
        {
            return (null, true);
        }

        if (explicitOwner is not null)
        {
            return (explicitOwner, false);
        }

        return (best, ambiguous || best is null && nearestBoundary >= 0);
    }

    private static bool InDirectory(string source, string directory)
    {
        if (directory.Length == 0)
        {
            return true;
        }

        var prefix = directory + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return source.StartsWith(prefix, comparison);
    }

    private static string UnityDefault(string source)
    {
        var parts = source.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (parts[i].Equals("Editor", StringComparison.OrdinalIgnoreCase))
            {
                return UnityEditorId;
            }
        }

        return UnityRuntimeId;
    }

    private static RootScope ScopeOf(IReadOnlyList<RootScope> scopes, string path)
    {
        foreach (var scope in scopes)
        {
            if (scope.Alias.Length == 0 || WorkspacePaths.Equal(path, scope.Alias) || InDirectory(path, scope.Alias))
                return scope;
        }
        throw new InvalidOperationException("The code usage source is outside the selected roots.");
    }

    private sealed record RootScope(string Alias, string Physical, bool Unity)
    {
        internal string Local(string path) => Alias.Length == 0 ? path :
            WorkspacePaths.Equal(path, Alias) ? string.Empty : path[(Alias.Length + 1)..];
        internal string Qualify(string id) => Alias.Length == 0 ? id :
            Path.Combine(Alias, id.Length == 0 ? ".default" : id);
    }

    private static Dictionary<string, UsageAssembly> CreateAssemblies(IReadOnlyList<Descriptor> descriptors, IReadOnlyList<RootScope> scopes)
    {
        var assemblies = new Dictionary<string, UsageAssembly>(WorkspacePaths.Comparer);
        var definitions = descriptors.Where(item => !item.Invalid && item.AliasTarget is null).ToArray();
        var projects = definitions.ToDictionary(item => item.Id, WorkspacePaths.Comparer);
        var lookups = new Dictionary<string, UnityLookup>(WorkspacePaths.Comparer);
        foreach (var scope in scopes)
        {
            var local = definitions.Where(item => item.Unity && WorkspacePaths.Equal(ScopeOf(scopes, item.Id).Alias, scope.Alias)).ToArray();
            var names = local.GroupBy(item => item.Name, StringComparer.Ordinal)
                .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.First().Id, StringComparer.Ordinal);
            var guids = local.Where(item => item.Guid is not null).GroupBy(item => item.Guid!, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.First().Id, StringComparer.OrdinalIgnoreCase);
            lookups.Add(scope.Alias, new UnityLookup(names, guids));
        }
        for (var i = 0; i < descriptors.Count; i++)
        {
            var descriptor = descriptors[i];
            if (descriptor.AliasTarget is { } target)
            {
                descriptor.AliasId = lookups[ScopeOf(scopes, descriptor.Id).Alias].Resolve(target);
                descriptor.Invalid = descriptor.AliasId is null;
            }
        }

        var direct = new Dictionary<string, HashSet<string>>(WorkspacePaths.Comparer);
        for (var i = 0; i < definitions.Length; i++)
        {
            var descriptor = definitions[i];
            var references = new HashSet<string>(WorkspacePaths.Comparer);
            for (var j = 0; j < descriptor.References.Count; j++)
            {
                var reference = descriptor.References[j];
                var resolved = descriptor.Unity ? lookups[ScopeOf(scopes, descriptor.Id).Alias].Resolve(reference) :
                    projects.ContainsKey(reference) ? reference : null;
                if (resolved is not null && !WorkspacePaths.Equal(resolved, descriptor.Id))
                {
                    references.Add(resolved);
                }
            }

            direct.Add(descriptor.Id, references);
        }

        for (var i = 0; i < definitions.Length; i++)
        {
            var descriptor = definitions[i];
            var references = descriptor.Sdk ? Transitive(descriptor.Id, direct, projects) : direct[descriptor.Id].ToArray();
            assemblies.Add(descriptor.Id, new UsageAssembly(descriptor.Id, references)
            {
                Defines = descriptor.Unity ? descriptor.Defines.Append("UNITY_EDITOR").Distinct(StringComparer.Ordinal).ToArray() : descriptor.Defines,
                ImplicitUsings = descriptor.ImplicitUsings,
            });
        }

        foreach (var scope in scopes)
        {
            var defaults = definitions.Where(item => item.Unity && item.AutoReferenced && WorkspacePaths.Equal(ScopeOf(scopes, item.Id).Alias, scope.Alias)).ToArray();
            var defaultId = scope.Qualify(DefaultId);
            assemblies.Add(defaultId, new UsageAssembly(defaultId, scope.Unity ? [] : defaults.Select(item => item.Id).ToArray()));
            if (scope.Unity)
            {
                var runtimeId = scope.Qualify(UnityRuntimeId);
                var editorId = scope.Qualify(UnityEditorId);
                var runtime = defaults.Where(item => !item.EditorOnly).Select(item => item.Id).ToArray();
                assemblies.Add(runtimeId, new UsageAssembly(runtimeId, runtime) { Defines = ["UNITY_EDITOR"] });
                assemblies.Add(editorId, new UsageAssembly(editorId, defaults.Select(item => item.Id).Append(runtimeId).ToArray()) { Defines = ["UNITY_EDITOR"] });
            }
        }

        return assemblies;
    }

    private static string[] Transitive(string origin, Dictionary<string, HashSet<string>> direct, Dictionary<string, Descriptor> projects)
    {
        var visited = new HashSet<string>(WorkspacePaths.Comparer) { origin };
        var pending = new Stack<string>(direct[origin]);
        var result = new List<string>();
        while (pending.TryPop(out var id))
        {
            if (!visited.Add(id))
            {
                continue;
            }

            result.Add(id);
            if (projects[id].Sdk)
            {
                foreach (var reference in direct[id])
                {
                    pending.Push(reference);
                }
            }
        }

        return result.ToArray();
    }

    private sealed record UnityLookup(Dictionary<string, string> Names, Dictionary<string, string> Guids)
    {
        internal string? Resolve(string reference) => reference.StartsWith("GUID:", StringComparison.OrdinalIgnoreCase)
            ? Guids.GetValueOrDefault(reference[5..]) : Names.GetValueOrDefault(reference);
    }

    private static Descriptor InvalidDescriptor(string path, string directory, bool unity) =>
        new(path, directory, Path.GetFileNameWithoutExtension(path), unity) { Invalid = true };

    private static Descriptor? ReadUnityReference(string path, string directory, string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("reference", out var reference) ||
                reference.ValueKind != JsonValueKind.String || reference.GetString() is not { Length: > 0 } target)
            {
                return null;
            }

            return new Descriptor(path, directory, Path.GetFileNameWithoutExtension(path), true) { AliasTarget = target };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Descriptor? ReadProject(ProjectFiles files, RootScope scope, (string Path, string Directory, string Text) input)
    {
        try
        {
            using var reader = new StringReader(input.Text);
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using var xml = XmlReader.Create(reader, settings);
            var document = XDocument.Load(xml);
            if (document.Root?.Name.LocalName != "Project")
            {
                return null;
            }

            var sdk = document.Root.Attribute("Sdk") is not null || document.Root.Elements().Any(element => element.Name.LocalName == "Sdk");
            var descriptor = new Descriptor(input.Path, input.Directory, Path.GetFileNameWithoutExtension(input.Path), false)
            {
                Sdk = sdk,
                DefaultCompile = sdk,
            };
            var elements = document.Root.Descendants().Where(Unconditional);
            foreach (var element in elements)
            {
                switch (element.Name.LocalName)
                {
                    case "ProjectReference":
                        var reference = Normalize(files, scope, input.Directory, element.Attribute("Include")?.Value);
                        var output = element.Attribute("ReferenceOutputAssembly")?.Value ??
                            element.Elements().FirstOrDefault(child => child.Name.LocalName == "ReferenceOutputAssembly")?.Value;
                        if (reference is not null && !string.Equals(output?.Trim(), "false", StringComparison.OrdinalIgnoreCase))
                        {
                            descriptor.References.Add(reference);
                        }
                        break;
                    case "Compile":
                        var include = Normalize(files, scope, input.Directory, element.Attribute("Include")?.Value);
                        var exclude = Normalize(files, scope, input.Directory, element.Attribute("Remove")?.Value);
                        if (include is not null)
                        {
                            descriptor.Includes.Add(include);
                        }

                        if (exclude is not null)
                        {
                            descriptor.Excludes.Add(exclude);
                        }
                        break;
                    case "EnableDefaultCompileItems":
                        descriptor.DefaultCompile = !element.Value.Trim().Equals("false", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "ImplicitUsings":
                        descriptor.ImplicitUsings = element.Value.Trim().Equals("enable", StringComparison.OrdinalIgnoreCase)
                            || element.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "DefineConstants":
                        var defines = element.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        for (var j = 0; j < defines.Length; j++)
                        {
                            if (SyntaxFacts.IsValidIdentifier(defines[j]))
                            {
                                descriptor.Defines.Add(defines[j]);
                            }
                        }
                        break;
                }
            }

            return descriptor;
        }
        catch (Exception error) when (error is XmlException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static bool Unconditional(XElement element) => !element.AncestorsAndSelf().Any(node => node.Attribute("Condition") is not null);

    private static string? Normalize(ProjectFiles files, RootScope scope, string directory, string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.IndexOfAny(['$', '@', '%', '*', '?', ';', ':']) >= 0)
        {
            return null;
        }

        var portable = value.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(portable))
        {
            return null;
        }

        var basePath = Path.GetFullPath(Path.Combine(scope.Physical, scope.Local(directory)));
        var full = Path.GetFullPath(portable, basePath);
        if (files.Folders.Count > 0)
        {
            // Resolve actual relative MSBuild references, not virtual alias
            // siblings. Only selected physical roots can contribute sources.
            try { return files.RelativePath(full); }
            catch (IOException) { return null; }
        }
        var relative = Path.GetRelativePath(scope.Physical, full);
        return relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathRooted(relative)
            ? null : relative;
    }

    private static Descriptor? ReadUnity(string path, string directory, string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("name", out var name) ||
                name.ValueKind != JsonValueKind.String || name.GetString() is not { Length: > 0 } assemblyName)
            {
                return null;
            }

            var descriptor = new Descriptor(path, directory, assemblyName, true);
            if (root.TryGetProperty("autoReferenced", out var autoReferenced) && autoReferenced.ValueKind == JsonValueKind.False)
            {
                descriptor.AutoReferenced = false;
            }

            if (root.TryGetProperty("references", out var references) && references.ValueKind == JsonValueKind.Array)
            {
                foreach (var reference in references.EnumerateArray())
                {
                    if (reference.ValueKind == JsonValueKind.String && reference.GetString() is { Length: > 0 } textReference)
                    {
                        descriptor.References.Add(textReference);
                    }
                }
            }

            if (root.TryGetProperty("includePlatforms", out var platforms) && platforms.ValueKind == JsonValueKind.Array &&
                platforms.EnumerateArray().Any(platform => platform.ValueKind == JsonValueKind.String && platform.GetString() == "Editor"))
            {
                descriptor.EditorOnly = platforms.EnumerateArray().All(platform => platform.ValueKind == JsonValueKind.String && platform.GetString() == "Editor");
            }

            return descriptor;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ReadGuid(string? text)
    {
        if (text is null)
        {
            return null;
        }

        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith("guid:", StringComparison.Ordinal))
            {
                return line[5..].Trim();
            }
        }

        return null;
    }

    private sealed class Descriptor(string id, string directory, string name, bool unity)
    {
        internal string Id { get; } = id;
        internal string Directory { get; } = directory;
        internal string Name { get; } = name;
        internal bool Unity { get; } = unity;
        internal bool Sdk { get; set; }
        internal bool EditorOnly { get; set; }
        internal bool Invalid { get; set; }
        internal string? AliasTarget { get; set; }
        internal string? AliasId { get; set; }
        internal List<string> References { get; } = [];
        internal List<string> Defines { get; } = [];
        internal HashSet<string> Includes { get; } = new(WorkspacePaths.Comparer);
        internal HashSet<string> Excludes { get; } = new(WorkspacePaths.Comparer);
        internal string? Guid { get; set; }
        internal bool AutoReferenced { get; set; } = true;
        internal bool DefaultCompile { get; set; } = true;
        internal bool ImplicitUsings { get; set; }
    }
}
