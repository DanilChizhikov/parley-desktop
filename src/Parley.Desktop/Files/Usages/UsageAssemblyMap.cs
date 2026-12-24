using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Files.Usages;

internal sealed class UsageAssemblyMap
{
    private const string DefaultId = "";
    private const int MaximumMetadataCharacters = 8 * 1024 * 1024;

    internal async Task<IReadOnlyList<UsageSource>> AssignAsync(ProjectFiles files,
        (IReadOnlyList<UsageSource> Sources, IReadOnlyList<string> Descriptors) input, CancellationToken token)
    {
        if (input.Descriptors.Count == 0)
        {
            return input.Sources;
        }

        var descriptors = new List<Descriptor>();
        var characters = 0;
        for (var i = 0; i < input.Descriptors.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var path = input.Descriptors[i];
            var preview = await files.ReadAsync(path, token).ConfigureAwait(false);
            if (preview is not { State: FilePreviewState.Text, Text: { } text })
            {
                continue;
            }

            characters += text.Length;
            if (characters > MaximumMetadataCharacters)
            {
                throw new InvalidOperationException("The workspace assembly definitions exceed the analysis limit.");
            }

            var directory = Path.GetDirectoryName(path) ?? string.Empty;
            if (string.Equals(Path.GetExtension(path), ".asmdef", StringComparison.OrdinalIgnoreCase))
            {
                var assembly = ReadUnity(path, directory, text);
                if (assembly is not null)
                {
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
            }
            else
            {
                var project = ReadProject(files.Root, (path, directory, text));
                if (project is not null)
                {
                    descriptors.Add(project);
                }
            }
        }

        var assemblies = CreateAssemblies(descriptors);
        var result = new UsageSource[input.Sources.Count];
        for (var i = 0; i < input.Sources.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var source = input.Sources[i];
            var match = SelectDescriptor(source.Path, descriptors);
            if (match.Ambiguous)
            {
                result[i] = source with { AmbiguousAssembly = true };
            }
            else if (match.Descriptor is { } descriptor)
            {
                result[i] = source with { Assembly = assemblies[descriptor.Id] };
            }
            else
            {
                result[i] = source with { Assembly = assemblies[DefaultId] };
            }
        }

        return result;
    }

    private static (Descriptor? Descriptor, bool Ambiguous) SelectDescriptor(string source, IReadOnlyList<Descriptor> descriptors)
    {
        Descriptor? best = null;
        var ambiguous = false;
        for (var i = 0; i < descriptors.Count; i++)
        {
            var descriptor = descriptors[i];
            if (!InDirectory(source, descriptor.Directory) ||
                !descriptor.Unity && (!descriptor.DefaultCompile && !descriptor.Includes.Contains(source) || descriptor.Excludes.Contains(source)))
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
                var explicitSource = descriptor.Includes.Contains(source);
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

        return (best, ambiguous);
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

    private static Dictionary<string, UsageAssembly> CreateAssemblies(IReadOnlyList<Descriptor> descriptors)
    {
        var assemblies = new Dictionary<string, UsageAssembly>(WorkspacePaths.Comparer);
        var projects = descriptors.ToDictionary(item => item.Id, WorkspacePaths.Comparer);
        var unityNames = descriptors.Where(item => item.Unity).GroupBy(item => item.Name, StringComparer.Ordinal)
            .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.First().Id, StringComparer.Ordinal);
        var unityGuids = descriptors.Where(item => item.Unity && item.Guid is not null).GroupBy(item => item.Guid!, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.First().Id, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < descriptors.Count; i++)
        {
            var descriptor = descriptors[i];
            var references = new HashSet<string>(WorkspacePaths.Comparer);
            for (var j = 0; j < descriptor.References.Count; j++)
            {
                var reference = descriptor.References[j];
                string? resolved = null;
                if (descriptor.Unity)
                {
                    resolved = reference.StartsWith("GUID:", StringComparison.OrdinalIgnoreCase)
                        ? unityGuids.GetValueOrDefault(reference[5..]) : unityNames.GetValueOrDefault(reference);
                }
                else if (projects.ContainsKey(reference))
                {
                    resolved = reference;
                }

                if (resolved is not null && !WorkspacePaths.Equal(resolved, descriptor.Id))
                {
                    references.Add(resolved);
                }
            }

            assemblies.Add(descriptor.Id, new UsageAssembly(descriptor.Id, references.ToArray())
            {
                Defines = descriptor.Defines,
                ImplicitUsings = descriptor.ImplicitUsings,
            });
        }

        var defaults = descriptors.Where(item => item.Unity && item.AutoReferenced).Select(item => item.Id).ToArray();
        assemblies.Add(DefaultId, new UsageAssembly(DefaultId, defaults));
        return assemblies;
    }

    private static Descriptor? ReadProject(string root, (string Path, string Directory, string Text) input)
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

            var descriptor = new Descriptor(input.Path, input.Directory, Path.GetFileNameWithoutExtension(input.Path), false);
            var elements = document.Root.Descendants().Where(Unconditional);
            foreach (var element in elements)
            {
                switch (element.Name.LocalName)
                {
                    case "ProjectReference":
                        var reference = Normalize(root, input.Directory, element.Attribute("Include")?.Value);
                        if (reference is not null)
                        {
                            descriptor.References.Add(reference);
                        }
                        break;
                    case "Compile":
                        var include = Normalize(root, input.Directory, element.Attribute("Include")?.Value);
                        var exclude = Normalize(root, input.Directory, element.Attribute("Remove")?.Value);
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

    private static string? Normalize(string root, string directory, string? value)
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

        var basePath = Path.GetFullPath(Path.Combine(root, directory));
        var full = Path.GetFullPath(portable, basePath);
        var relative = Path.GetRelativePath(root, full);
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
                descriptor.Defines.Add("UNITY_EDITOR");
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
