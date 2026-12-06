using Newtonsoft.Json.Linq;

namespace Parley.Desktop.Chat;

internal sealed record ChatDelegation(string Role, string Prompt)
{
    internal static ChatDelegation? Parse(JObject arguments)
    {
        var role = (string?)arguments["role"];
        var prompt = (string?)arguments["prompt"];
        return arguments.Count == 2 && role is "worker" or "reviewer" &&
            prompt is { Length: > 0 and <= 8192 } && !string.IsNullOrWhiteSpace(prompt)
            ? new ChatDelegation(role, prompt) : null;
    }
}
