using System.Text.RegularExpressions;

namespace Parley.Desktop.Configuration;

internal static partial class McpServerValidation
{
    internal static string? Validate(McpServerDraft draft, IReadOnlyCollection<string> otherNames)
    {
        if (!NamePattern().IsMatch(draft.Name))
        {
            return "McpNameInvalid";
        }

        if (otherNames.Contains(draft.Name, StringComparer.Ordinal))
        {
            return "McpNameTaken";
        }

        if (draft.Remote)
        {
            if (!Uri.TryCreate(draft.Address.Trim(), UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
            {
                return "McpUrlRequired";
            }
        }
        else if (string.IsNullOrWhiteSpace(draft.Address))
        {
            return "McpCommandRequired";
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < draft.Variables.Count; index++)
        {
            var name = draft.Variables[index].Name.Trim();
            if (name.Length == 0)
            {
                return "McpVariableNameRequired";
            }

            if (!names.Add(name))
            {
                return "McpVariableDuplicate";
            }
        }

        return null;
    }

    internal static bool IsCredential(string name) => CredentialPattern().IsMatch(name);

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_-]{0,47}$")]
    private static partial Regex NamePattern();

    [GeneratedRegex("authorization|password|secret|token|api[-_]?key|credential", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CredentialPattern();
}
