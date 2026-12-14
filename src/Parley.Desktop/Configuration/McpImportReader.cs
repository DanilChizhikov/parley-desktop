using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Parley.Desktop.Infrastructure;
using Tomlyn;

namespace Parley.Desktop.Configuration;

internal static partial class McpImportReader
{
    internal static async Task<IReadOnlyList<McpImportEntry>> ReadAsync(string path, string? project, CancellationToken token)
    {
        var bytes = await RegularFileRead.ReadAsync(path, 16 * 1024 * 1024, token).ConfigureAwait(false)
            ?? throw new InvalidDataException();
        var text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        var toml = path.EndsWith(".toml", StringComparison.OrdinalIgnoreCase);
        return Parse(text, toml, project);
    }

    internal static IReadOnlyList<McpImportEntry> Parse(string text, bool toml, string? project)
    {
        JObject document;
        if (toml)
        {
            var model = Toml.ToModel(text);
            document = JObject.FromObject(model);
        }
        else
        {
            var settings = new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error };
            using var input = new StringReader(text);
            using var reader = new JsonTextReader(input) { DateParseHandling = DateParseHandling.None };
            document = JObject.Load(reader, settings);
            if (reader.Read())
            {
                throw new InvalidDataException();
            }
        }

        var key = toml ? "mcp_servers" : "mcpServers";
        var servers = document[key] as JObject ?? new JObject();
        if (!toml && project != null && document["projects"] is JObject projects)
        {
            var local = projects.GetValue(project, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            if (local is JObject section && section[key] is JObject entries)
            {
                foreach (var entry in entries)
                {
                    servers[entry.Key] = entry.Value;
                }
            }
        }

        var result = new List<McpImportEntry>();
        foreach (var server in servers)
        {
            var entry = ReadEntry(server.Key, server.Value);
            result.Add(entry);
        }

        return result;
    }

    private static McpImportEntry ReadEntry(string name, JToken? token)
    {
        var unavailable = new McpImportEntry(name, null, "ImportUnsupported");
        if (token is not JObject server)
        {
            return unavailable;
        }

        try
        {
            var type = server["type"] ?? server["transport"];
            var transport = type == null ? server["url"] != null ? "http" : "stdio" : Value(type);
            var remote = transport is "http" or "streamable-http";
            if (!remote && transport != "stdio")
            {
                return unavailable;
            }

            foreach (var field in server)
            {
                if (field.Key is not ("type" or "transport" or "enabled" or "disabled") &&
                    !(remote ? field.Key is "url" or "headers" or "http_headers" or "env_http_headers" or "bearer_token_env_var"
                        : field.Key is "command" or "args" or "env" or "env_vars"))
                {
                    return unavailable;
                }
            }

            var address = Value(server[remote ? "url" : "command"]);
            var args = Strings(server["args"]);
            if (address.Contains("${", StringComparison.Ordinal) || args.Any(UnsafeArgument) || (!remote && UnsafeArgument(address)))
            {
                return new McpImportEntry(name, null, "ImportUnsafeArguments");
            }

            var variables = new List<McpVariable>();
            var environment = new HashSet<string>(StringComparer.Ordinal);
            var literal = server["headers"] ?? server["http_headers"] ?? server["env"];
            if (literal != null)
            {
                if (literal is not JObject values || server["headers"] != null && server["http_headers"] != null)
                {
                    return unavailable;
                }

                foreach (var pair in values)
                {
                    var value = Value(pair.Value);
                    value = Expansion().Replace(value, match => EnvironmentValue(match.Groups[1].Value, environment));
                    AddVariable(variables, pair.Key, value);
                }
            }

            if (server["env_http_headers"] is { } headers)
            {
                if (headers is not JObject names)
                {
                    return unavailable;
                }

                foreach (var header in names)
                {
                    var variable = Value(header.Value);
                    var value = EnvironmentValue(variable, environment);
                    AddVariable(variables, header.Key, value);
                }
            }

            if (server["bearer_token_env_var"] is { } bearer)
            {
                var variable = Value(bearer);
                var value = "Bearer " + EnvironmentValue(variable, environment);
                AddVariable(variables, "Authorization", value);
            }

            var forwarded = Strings(server["env_vars"]);
            for (var index = 0; index < forwarded.Length; index++)
            {
                var value = EnvironmentValue(forwarded[index], environment);
                AddVariable(variables, forwarded[index], value);
            }

            if (remote && !ValidEndpoint(address, variables))
            {
                return unavailable;
            }

            var arguments = CommandLineSplitter.Join(args);
            var draft = new McpServerDraft(name, remote, address)
            {
                Arguments = arguments, Variables = variables, EnableInNewChats = false
            };
            var error = McpServerValidation.Validate(draft, []);
            return error == null
                ? new McpImportEntry(name, draft, null) { EnvironmentNames = environment.ToArray() }
                : new McpImportEntry(name, null, error);
        }
        catch (InvalidDataException)
        {
            return unavailable;
        }
        catch (KeyNotFoundException)
        {
            return new McpImportEntry(name, null, "ImportMissingEnvironment");
        }
    }

    private static bool ValidEndpoint(string address, List<McpVariable> headers)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https") ||
            url.UserInfo.Length != 0 || url.Query.Length != 0 || url.Fragment.Length != 0 ||
            headers.Count != 0 && !url.IsLoopback && url.Scheme != "https")
        {
            return false;
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Accept", "Content-Type", "Host", "Mcp-Session-Id", "Mcp-Protocol-Version" };
        return headers.All(header => names.Add(header.Name) && HeaderName().IsMatch(header.Name)
            && header.Value.IndexOfAny(['\r', '\n']) < 0);
    }

    private static void AddVariable(List<McpVariable> variables, string name, string value)
    {
        if (name.IndexOfAny(['=', '\0']) >= 0 || name != name.Trim() || value.Length == 0 || value.Contains("${", StringComparison.Ordinal))
        {
            throw new InvalidDataException();
        }

        var variable = new McpVariable(name, value, true);
        variables.Add(variable);
    }

    private static string EnvironmentValue(string name, HashSet<string> environment)
    {
        if (!EnvironmentName().IsMatch(name))
        {
            throw new InvalidDataException();
        }

        environment.Add(name);
        return Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : throw new KeyNotFoundException();
    }

    private static string Value(JToken? value) =>
        value?.Type == JTokenType.String && (string?)value is { } text && !text.Contains('\0') ? text : throw new InvalidDataException();

    private static string[] Strings(JToken? token) => token switch
    {
        null => [],
        JArray values => values.Select(Value).ToArray(),
        _ => throw new InvalidDataException()
    };

    private static bool UnsafeArgument(string argument) =>
        argument.Contains("${", StringComparison.Ordinal) || argument.Contains('"') || CredentialArgument().IsMatch(argument);

    [GeneratedRegex(@"\$\{([a-zA-Z_][a-zA-Z0-9_]*)\}")]
    private static partial Regex Expansion();

    [GeneratedRegex(@"^[a-zA-Z_][a-zA-Z0-9_]*$")]
    private static partial Regex EnvironmentName();

    [GeneratedRegex(@"^[a-zA-Z0-9_-]+$")]
    private static partial Regex HeaderName();

    [GeneratedRegex(@"(?:^|[-_?&\s])(authorization|bearer|password|token|secret|api[-_]?key|cookie|credential)(?:$|[=:\s])|://[^/\s]+@|^(sk-|gh[pousr]_|github_pat_)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CredentialArgument();
}
