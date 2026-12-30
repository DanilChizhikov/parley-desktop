using System.Text.Json;
using System.Text.Json.Serialization;

namespace Parley.Desktop.PersonalDot;

internal static class DotReportParser
{
    internal const string Marker = "```parley-dot-report\n";
    private const int MaximumReport = 32 * 1024;
    private const int MaximumTasks = 64;
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        MaxDepth = 12,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    internal static DotReport? Parse(string body, Guid requestId)
    {
        var normalized = body.Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = normalized.IndexOf(Marker, StringComparison.Ordinal);
        if (start < 0)
            return null;
        start += Marker.Length;
        var end = normalized.IndexOf("\n```", start, StringComparison.Ordinal);
        if (end < 0 || end - start > MaximumReport || normalized.IndexOf(Marker, end, StringComparison.Ordinal) >= 0)
            return null;
        try
        {
            var json = normalized[start..end];
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 12 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out _) ||
                !root.TryGetProperty("requestId", out _) || !root.TryGetProperty("status", out _) || !UniqueFields(root))
                return null;
            var report = JsonSerializer.Deserialize<DotReport>(json, Options);
            return report is not null && Valid(report, requestId) ? report : null;
        }
        catch (JsonException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private static bool UniqueFields(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in value.EnumerateObject())
                if (!names.Add(field.Name) || !UniqueFields(field.Value))
                    return false;
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in value.EnumerateArray())
                if (!UniqueFields(child))
                    return false;
        }
        return true;
    }

    private static bool Valid(DotReport report, Guid requestId)
    {
        if (report.Version != 1 || report.RequestId != requestId || requestId == Guid.Empty ||
            !DotWorkspaceRules.Text(report.Summary, 4096) || report.Question is { } question && !DotWorkspaceRules.Text(question, 4096) ||
            report.Status == DotReportStatus.Question && string.IsNullOrWhiteSpace(report.Question) || report.Tasks is null || report.Tasks.Count > MaximumTasks)
            return false;
        var tasks = new Dictionary<string, DotTaskReport>(StringComparer.Ordinal);
        for (var i = 0; i < report.Tasks.Count; i++)
        {
            var task = report.Tasks[i];
            if (task is null || !DotWorkspaceRules.Text(task.TaskId, 128) || string.IsNullOrWhiteSpace(task.TaskId) || !tasks.TryAdd(task.TaskId, task) ||
                !DotWorkspaceRules.Text(task.Title, 512) || string.IsNullOrWhiteSpace(task.Title) || !DotWorkspaceRules.Text(task.Agent, 256) ||
                task.Model is { } model && !DotWorkspaceRules.Text(model, 256) || task.Notes is { } notes && !DotWorkspaceRules.Text(notes, 4096) ||
                task.State is not ("queued" or "running" or "review" or "completed" or "blocked" or "waiting" or "retired") ||
                task.DependsOn is null || task.DependsOn.Count > MaximumTasks || task.DependsOn.Distinct(StringComparer.Ordinal).Count() != task.DependsOn.Count)
                return false;
        }
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var done = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in tasks.Keys)
            if (!Acyclic(id, tasks, visiting, done))
                return false;
        return true;
    }

    private static bool Acyclic(string id, Dictionary<string, DotTaskReport> tasks, HashSet<string> visiting, HashSet<string> done)
    {
        if (done.Contains(id))
            return true;
        if (!tasks.TryGetValue(id, out var task) || !visiting.Add(id))
            return false;
        for (var i = 0; i < task.DependsOn.Count; i++)
        {
            var dependency = task.DependsOn[i];
            if (dependency is null || !Acyclic(dependency, tasks, visiting, done))
                return false;
        }
        visiting.Remove(id);
        done.Add(id);
        return true;
    }
}
