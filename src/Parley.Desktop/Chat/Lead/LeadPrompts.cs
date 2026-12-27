using System.Text.Json;
using System.Text.RegularExpressions;

namespace Parley.Desktop.Chat.Lead;

internal static partial class LeadPrompts
{
    private static readonly Lazy<string> SupervisorTemplate = new(() => Load("supervisor"));
    private static readonly Lazy<string> WorkerTemplate = new(() => Load("worker"));
    private static readonly Lazy<string> ReviewTemplate = new(() => Load("review"));

    internal static string Supervisor(string request, IReadOnlyList<LeadTaskEntry> existing, bool delegationAllowed = true)
    {
        var prior = existing.Select(row => new { row.Id, row.Title, row.Status, row.Files, row.ReadOnly, row.Result });
        return Render(SupervisorTemplate.Value, new Dictionary<string, string>
        {
            ["permission"] = delegationAllowed ? "" : "\nThis permission mode cannot delegate. Respond or act directly only within its normal permissions; do not call submit_lead_plan.",
            ["ledger"] = JsonSerializer.Serialize(prior),
            ["request"] = request
        });
    }

    internal static string Worker(LeadTaskEntry task, IReadOnlyList<LeadTaskEntry> dependencies)
    {
        var context = dependencies.Select(row => new { row.Title, row.Result });
        return Render(WorkerTemplate.Value, new Dictionary<string, string>
        {
            ["role"] = task.Role,
            ["title"] = task.Title,
            ["access"] = task.ReadOnly ? "read-only; do not edit files" : "may edit only declared scope, subject to normal permissions",
            ["files"] = task.Files.Count == 0 ? "*" : string.Join(", ", task.Files),
            ["brief"] = task.Brief,
            ["dependencies"] = JsonSerializer.Serialize(context),
            ["result"] = task.Result ?? "-",
            ["feedback"] = task.Feedback ?? "-"
        });
    }

    internal static string Review(LeadTaskEntry task) => Render(ReviewTemplate.Value, new Dictionary<string, string>
    {
        ["title"] = task.Title,
        ["brief"] = task.Brief,
        ["files"] = string.Join(", ", task.Files),
        ["result"] = task.Result ?? ""
    });

    private static string Load(string name)
    {
        var resource = $"Parley.Desktop.Chat.Lead.Prompts.{name}.md";
        using var stream = typeof(LeadPrompts).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Missing embedded Lead Agent prompt: {resource}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');
    }

    // Replace only template placeholders. Untrusted request and worker text is inserted once and never interpreted as a template.
    private static string Render(string template, IReadOnlyDictionary<string, string> values) =>
        Placeholder().Replace(template, match => values.TryGetValue(match.Groups[1].Value, out var value)
            ? value : throw new InvalidOperationException($"Unknown Lead Agent prompt placeholder: {match.Value}"));

    [GeneratedRegex(@"\{\{([a-z]+)\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();
}
