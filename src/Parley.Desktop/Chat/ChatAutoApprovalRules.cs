using System.Text.Json;
using Parley.Core;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal static class ChatAutoApprovalRules
{
    private const int MaximumArguments = 128 * 1024;

    internal static bool Allows(ToolCall call, BackendKind provider, PermissionMode mode,
        ChatAutoApprovalPolicy policy, IReadOnlyList<ToolAllowRule> rules, string root, bool registeredRead)
    {
        if (provider is not (BackendKind.Claude or BackendKind.Codex or BackendKind.OpenAi) ||
            mode is not (PermissionMode.Manual or PermissionMode.AcceptEdits) ||
            call.IsPlanReview || call.IsDeferredQuestion || string.IsNullOrWhiteSpace(call.Id) ||
            string.IsNullOrEmpty(call.ArgumentsJson) || call.ArgumentsJson.Length > MaximumArguments)
            return false;

        try
        {
            using var json = JsonDocument.Parse(call.ArgumentsJson);
            var input = json.RootElement;
            if (input.ValueKind != JsonValueKind.Object || !Unique(input) ||
                input.TryGetProperty("questions", out _) ||
                !Ordinary(call.Name, input, provider, registeredRead))
                return false;

            // Existing project rules remain independent. A broad local approval
            // is only available after an explicit settings opt-in and chat opt-in.
            return policy switch
            {
                ChatAutoApprovalPolicy.ExistingRules => ToolAllowRuleMatcher.Matches(rules, (call.Name, call.ArgumentsJson), root),
                ChatAutoApprovalPolicy.AllowAllOrdinary => true,
                _ => false,
            };
        }
        catch (Exception error) when (error is JsonException or ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool Ordinary(string name, JsonElement input, BackendKind provider, bool registeredRead)
    {
        if (registeredRead)
        {
            if (name == DesktopSessionTools.DescribeSession)
                return !input.EnumerateObject().Any();
            if (name == ConfiguredSessionTools.LoadSkill)
                return Keys(input, "name", "arguments") && Nonempty(input, "name") &&
                    (!input.TryGetProperty("arguments", out var arguments) || arguments.ValueKind == JsonValueKind.String);
        }

        return provider switch
        {
            BackendKind.Claude => ClaudeOrdinary(name, input),
            BackendKind.Codex => CodexOrdinary(name, input),
            _ => false,
        };
    }

    // These are recognized ordinary provider tool requests, not assertions
    // that their contents are safe. Unknown or policy-changing shapes stay manual.
    private static bool ClaudeOrdinary(string name, JsonElement input) => name switch
    {
        "Bash" => Keys(input, "command", "description", "timeout", "run_in_background", "dangerouslyDisableSandbox") &&
            Nonempty(input, "command") && Optional(input, "description", JsonValueKind.String) &&
            OptionalInteger(input, "timeout") && OptionalBoolean(input, "run_in_background") &&
            (!input.TryGetProperty("dangerouslyDisableSandbox", out var disable) || disable.ValueKind == JsonValueKind.False),
        "Read" => Keys(input, "file_path", "offset", "limit", "pages") && Nonempty(input, "file_path") &&
            OptionalInteger(input, "offset") && OptionalInteger(input, "limit") && Optional(input, "pages", JsonValueKind.String),
        "Write" => Keys(input, "file_path", "content") && Nonempty(input, "file_path") && Text(input, "content"),
        "Edit" => Keys(input, "file_path", "old_string", "new_string", "replace_all") &&
            Nonempty(input, "file_path") && Nonempty(input, "old_string") && Text(input, "new_string") && OptionalBoolean(input, "replace_all"),
        "MultiEdit" => Keys(input, "file_path", "edits") && Nonempty(input, "file_path") &&
            input.TryGetProperty("edits", out var edits) && edits.ValueKind == JsonValueKind.Array && edits.GetArrayLength() > 0 &&
            edits.EnumerateArray().All(edit => edit.ValueKind == JsonValueKind.Object &&
                Keys(edit, "old_string", "new_string", "replace_all") &&
                Nonempty(edit, "old_string") && Text(edit, "new_string") && OptionalBoolean(edit, "replace_all")),
        "Glob" => Keys(input, "pattern", "path") && Nonempty(input, "pattern") && Optional(input, "path", JsonValueKind.String),
        "Grep" => Keys(input, "pattern", "path", "glob", "output_mode", "-B", "-A", "-C", "-n", "-i", "type", "head_limit", "offset", "multiline") &&
            Nonempty(input, "pattern") && Optional(input, "path", JsonValueKind.String) &&
            Optional(input, "glob", JsonValueKind.String) && Optional(input, "output_mode", JsonValueKind.String) &&
            Optional(input, "type", JsonValueKind.String) && OptionalInteger(input, "-B") && OptionalInteger(input, "-A") &&
            OptionalInteger(input, "-C") && OptionalInteger(input, "head_limit") && OptionalInteger(input, "offset") &&
            OptionalBoolean(input, "-n") && OptionalBoolean(input, "-i") && OptionalBoolean(input, "multiline"),
        "LS" => Keys(input, "path", "ignore") && Nonempty(input, "path") && OptionalStrings(input, "ignore"),
        "WebFetch" => Keys(input, "url", "prompt") && Nonempty(input, "url") && Nonempty(input, "prompt"),
        "WebSearch" => Keys(input, "query", "allowed_domains", "blocked_domains") && Nonempty(input, "query") &&
            OptionalStrings(input, "allowed_domains") && OptionalStrings(input, "blocked_domains"),
        _ => false
    };

    private static bool CodexOrdinary(string name, JsonElement input)
    {
        if (!input.TryGetProperty("itemId", out var item) || item.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(item.GetString()) ||
            !Optional(input, "threadId", JsonValueKind.String) || !Optional(input, "turnId", JsonValueKind.String) ||
            !Optional(input, "reason", JsonValueKind.String, JsonValueKind.Null) ||
            (input.TryGetProperty("availableDecisions", out var decisions) &&
                (decisions.ValueKind != JsonValueKind.Array ||
                    !decisions.EnumerateArray().All(value => value.ValueKind == JsonValueKind.String) ||
                    !decisions.EnumerateArray().Any(value => value.GetString() == "accept"))))
            return false;

        // grantRoot, permissions, sandbox/network escalation, and newly
        // introduced control fields are deliberately not in these allowlists.
        return name switch
        {
            "Bash" => Keys(input, "threadId", "turnId", "itemId", "command", "cwd", "reason", "availableDecisions") &&
                Optional(input, "cwd", JsonValueKind.String, JsonValueKind.Null) &&
                input.TryGetProperty("command", out var command) &&
                (command.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(command.GetString()) ||
                    command.ValueKind == JsonValueKind.Array && command.GetArrayLength() > 0 &&
                    command.EnumerateArray().All(value => value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()))),
            "ApplyPatch" => Keys(input, "threadId", "turnId", "itemId", "changes", "reason", "availableDecisions") &&
                input.TryGetProperty("changes", out var changes) && changes.ValueKind == JsonValueKind.Array &&
                changes.GetArrayLength() > 0 && changes.EnumerateArray().All(change =>
                    change.ValueKind == JsonValueKind.Object && Keys(change, "path", "kind", "diff") &&
                    Nonempty(change, "path") && Text(change, "diff") &&
                    change.TryGetProperty("kind", out var kind) && PatchKind(kind)),
            _ => false
        };
    }

    private static bool PatchKind(JsonElement kind)
    {
        if (kind.ValueKind == JsonValueKind.String)
            return kind.GetString() is "add" or "delete" or "update";
        return kind.ValueKind == JsonValueKind.Object && Keys(kind, "type", "movePath") &&
            kind.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String &&
            type.GetString() is "add" or "delete" or "update" &&
            Optional(kind, "movePath", JsonValueKind.String, JsonValueKind.Null);
    }

    private static bool Keys(JsonElement input, params string[] allowed) =>
        input.EnumerateObject().All(property => allowed.Contains(property.Name, StringComparer.Ordinal));

    private static bool Text(JsonElement input, string name) =>
        input.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String;

    private static bool Nonempty(JsonElement input, string name) =>
        input.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString());

    private static bool Optional(JsonElement input, string name, params JsonValueKind[] kinds) =>
        !input.TryGetProperty(name, out var field) || kinds.Contains(field.ValueKind);

    private static bool OptionalInteger(JsonElement input, string name) =>
        !input.TryGetProperty(name, out var field) || field.ValueKind == JsonValueKind.Number && field.TryGetInt32(out _);

    private static bool OptionalBoolean(JsonElement input, string name) =>
        Optional(input, name, JsonValueKind.True, JsonValueKind.False);

    private static bool OptionalStrings(JsonElement input, string name) =>
        !input.TryGetProperty(name, out var field) || field.ValueKind == JsonValueKind.Array &&
            field.EnumerateArray().All(item => item.ValueKind == JsonValueKind.String);

    private static bool Unique(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
                if (!names.Add(property.Name) || !Unique(property.Value))
                    return false;
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var child in value.EnumerateArray())
                if (!Unique(child))
                    return false;

        return true;
    }
}
