using System.Text.Json;

namespace Parley.Desktop.Chat.Lead;

internal static class LeadPlan
{
    private sealed record PlanTask(string? Key, string? Title, string? Brief, string? Role, bool? ReadOnly,
        string[]? Files, string[]? DependsOn);

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, MaxDepth = 16 };

    internal static IReadOnlyList<LeadTaskEntry> Parse(string content, (Guid Request, IReadOnlyList<LeadTaskEntry> Existing) scope)
    {
        var plan = JsonSerializer.Deserialize<PlanTask[]>(Unwrap(content), Json);
        if (plan is not { Length: > 0 and <= 12 })
        {
            throw Invalid();
        }

        var ids = new Dictionary<string, Guid>(StringComparer.Ordinal);
        for (var i = 0; i < scope.Existing.Count; i++)
        {
            var existing = scope.Existing[i];
            ids.Add(existing.Id.ToString("D"), existing.Id);
        }

        for (var i = 0; i < plan.Length; i++)
        {
            var item = plan[i];
            if (item is null || !Valid(item.Key, 64) || !ids.TryAdd(item.Key!, Guid.NewGuid()) ||
                !Valid(item.Title, 240) || !Valid(item.Brief, 16000) || !Valid(item.Role, 100) || item.ReadOnly is null ||
                item.DependsOn is not { Length: <= 32 } || item.Files is not { Length: <= 64 })
            {
                throw Invalid();
            }
        }

        var result = new List<LeadTaskEntry>();
        for (var i = 0; i < plan.Length; i++)
        {
            var item = plan[i];
            var id = ids[item.Key!];
            var dependencies = new List<Guid>();
            for (var j = 0; j < item.DependsOn!.Length; j++)
            {
                if (item.DependsOn[j] is not { } dependency || !ids.TryGetValue(dependency, out var dep) || dep == id)
                {
                    throw Invalid();
                }
                dependencies.Add(dep);
            }

            var paths = item.Files!.Select(Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var row = new LeadTaskEntry(id, item.Title!, item.Brief!)
            {
                RequestId = scope.Request, Role = item.Role!, ReadOnly = item.ReadOnly!.Value,
                Files = paths, Dependencies = dependencies.Distinct().ToArray()
            };
            result.Add(row);
        }

        var known = scope.Existing.Select(row => row.Id).ToHashSet();
        var remaining = result.ToList();
        while (remaining.Count > 0)
        {
            var ready = remaining.Where(row => row.Dependencies.All(known.Contains)).ToArray();
            if (ready.Length == 0)
            {
                throw Invalid();
            }

            for (var i = 0; i < ready.Length; i++)
            {
                known.Add(ready[i].Id);
                remaining.Remove(ready[i]);
            }
        }

        return result;
    }

    internal static bool Conflicts(LeadTaskEntry first, LeadTaskEntry second, string? workingDirectory = null)
    {
        if (first.ReadOnly && second.ReadOnly)
        {
            return false;
        }
        if (first.Files.Count == 0 || second.Files.Count == 0)
        {
            return true;
        }
        return first.Files.Any(path => second.Files.Any(other => Overlaps(Scope(path, workingDirectory), Scope(other, workingDirectory))));
    }

    private static string Scope(string path, string? workingDirectory)
    {
        if (workingDirectory is null || path == "*")
        {
            return path;
        }
        try
        {
            var current = workingDirectory;
            foreach (var part in path.Split('/'))
            {
                current = Path.Combine(current, part);
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    return "*";
                }
            }
            return path;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return "*";
        }
    }

    internal static string Unwrap(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.StartsWith("```json", StringComparison.OrdinalIgnoreCase) && trimmed.EndsWith("```", StringComparison.Ordinal))
        {
            return trimmed[7..^3].Trim();
        }
        if (trimmed.StartsWith("```", StringComparison.Ordinal) && trimmed.EndsWith("```", StringComparison.Ordinal))
        {
            return trimmed[3..^3].Trim();
        }
        return trimmed;
    }

    private static bool Valid(string? text, int max) => !string.IsNullOrWhiteSpace(text) && text.Length <= max;

    private static string Normalize(string path)
    {
        if (!Valid(path, 512))
        {
            throw Invalid();
        }
        var value = path.Replace('\\', '/').TrimEnd('/');
        if (value == "*" || value == ".")
        {
            return "*";
        }
        if (value.StartsWith('/') || value.Contains(':') || value.Contains('*') ||
            value.Split('/').Any(part => part is "" or "." or ".."))
        {
            throw Invalid();
        }
        return value;
    }

    private static bool Overlaps(string left, string right) =>
        left == "*" || right == "*" || string.Equals(left, right, StringComparison.OrdinalIgnoreCase) ||
        left.StartsWith(right + "/", StringComparison.OrdinalIgnoreCase) ||
        right.StartsWith(left + "/", StringComparison.OrdinalIgnoreCase);

    private static InvalidDataException Invalid() => new("The supervisor returned an invalid task plan.");
}
