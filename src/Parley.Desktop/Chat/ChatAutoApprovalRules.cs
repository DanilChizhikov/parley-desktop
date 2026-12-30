using System.Text.Json;
using Parley.Core;
using Parley.Core.Mcp;
using Parley.Desktop.Chat.Cards;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal static class ChatAutoApprovalRules
{
    private const int MaximumArguments = 128 * 1024;

    // Consent to an ordinary permission card does not validate the provider's
    // input schema. Its adapter owns that contract. Only reject malformed
    // requests, special decisions and explicit privilege expansion here.
    internal static bool Allows(ToolCall call, BackendKind provider, bool registeredRead, bool registeredMcp = false)
    {
        if (provider is not (BackendKind.Claude or BackendKind.Codex or BackendKind.OpenAi) ||
            RequestCards.Classify(call) != RequestCardKind.Permission ||
            !ValidIdentity(call) || string.IsNullOrEmpty(call.ArgumentsJson) ||
            call.ArgumentsJson.Length > MaximumArguments)
            return false;

        try
        {
            using var json = JsonDocument.Parse(call.ArgumentsJson);
            var input = json.RootElement;
            if (input.ValueKind != JsonValueKind.Object || !Unique(input))
                return false;

            if (registeredMcp)
                return call.Name.StartsWith(McpHub.ToolNamePrefix, StringComparison.Ordinal);

            if (call.Name.StartsWith(McpHub.ToolNamePrefix, StringComparison.Ordinal) ||
                call.Name.StartsWith("mcp__", StringComparison.Ordinal))
                return false;

            if (registeredRead)
                return true;

            // Native provider calls are admitted by the adapter itself.
            // OpenAI-compatible tools must come from the current registry.
            if (provider == BackendKind.OpenAi)
                return false;

            if (RequestsAuthority(input))
                return false;

            if (provider == BackendKind.Codex)
            {
                // Only accept the ordinary single-call decision offered on
                // the provider wire; do not accept a policy amendment.
                if (!input.TryGetProperty("itemId", out var item) || item.ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(item.GetString()) || !OffersAllowOnce(input))
                    return false;

                if (call.Name == "ApplyPatch")
                    return input.TryGetProperty("changes", out var changes) && changes.ValueKind == JsonValueKind.Array &&
                        changes.GetArrayLength() > 0 && changes.EnumerateArray().All(change => change.ValueKind == JsonValueKind.Object);

                if (call.Name != "Bash" ||
                    input.TryGetProperty("kind", out var kind) &&
                    (kind.ValueKind != JsonValueKind.String || kind.GetString() is not ("command" or "writeStdin")))
                    return false;

                // A normal command or input to an existing terminal is a
                // typed approval request. Codex may omit the display-only
                // command text; the item ID identifies the actual action.
                return !HasAuthorityField(input, "allowed_domains") &&
                    (!input.TryGetProperty("command", out var command) || command.ValueKind == JsonValueKind.Null ||
                     ShellCommand(input));
            }

            return ToolClassifier.Classify(call.Name) != ToolKind.Shell ||
                !HasAuthorityField(input, "allowed_domains") && ShellCommand(input);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool ValidIdentity(ToolCall call) =>
        !string.IsNullOrWhiteSpace(call.Id) && call.Name is { Length: > 0 and <= 128 } &&
        call.Name.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-') &&
        !string.Equals(call.Name, "unknown", StringComparison.OrdinalIgnoreCase);

    private static bool RequestsAuthority(JsonElement input)
    {
        foreach (var flag in new[] { "dangerouslyDisableSandbox", "wantsUnfiltered", "wantsLocalPorts" })
            if (input.TryGetProperty(flag, out var value) && value.ValueKind is not (JsonValueKind.False or JsonValueKind.Null))
                return true;

        // These fields explicitly request broader sandbox/network authority.
        return HasAuthorityField(input, "grantRoot") || HasAuthorityField(input, "permissions") ||
            HasAuthorityField(input, "additionalPermissions") || HasAuthorityField(input, "networkApprovalContext") ||
            HasAuthorityField(input, "sandboxPermissions") || HasAuthorityField(input, "sandboxPolicy");
    }

    private static bool HasAuthorityField(JsonElement input, string name) =>
        input.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null;

    internal static bool OffersAllowOnce(JsonElement input) =>
        !input.TryGetProperty("availableDecisions", out var decisions) ||
        decisions.ValueKind == JsonValueKind.Array &&
        decisions.EnumerateArray().Any(value => value.ValueKind == JsonValueKind.String && value.GetString() == "accept");

    private static bool ShellCommand(JsonElement input)
    {
        if (!input.TryGetProperty("command", out var command) && !input.TryGetProperty("cmd", out command))
            return false;
        return command.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(command.GetString()) ||
            command.ValueKind == JsonValueKind.Array && command.GetArrayLength() > 0 &&
            command.EnumerateArray().All(value => value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()));
    }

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
