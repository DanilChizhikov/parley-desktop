using Newtonsoft.Json.Linq;

namespace Parley.Desktop.Chat;

internal sealed record ChatDelegation(string Role, string Prompt)
{
    internal static ChatDelegation? Parse(JObject arguments, IReadOnlyList<string> targets)
    {
        return arguments.Count == 2 &&
            arguments["role"] is JValue { Value: string role } && targets.Contains(role, StringComparer.Ordinal) &&
            arguments["prompt"] is JValue { Value: string { Length: > 0 and <= 8192 } prompt } && !string.IsNullOrWhiteSpace(prompt)
            ? new ChatDelegation(role, prompt) : null;
    }
}
