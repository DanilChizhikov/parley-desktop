using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Parley.Desktop.Configuration;

internal static class McpServerDocument
{
    private const string Empty = "{\"mcpServers\":{}}";

    internal static IReadOnlyList<string> Names(string? json) =>
        Servers(json)?.Properties().Select(property => property.Name).ToArray() ?? [];

    internal static McpServerDraft? Read(string? json, string name)
    {
        if (Servers(json)?[name] is not JObject server)
        {
            return null;
        }

        var remote = (string?)server["transport"] == "http";
        var address = (string?)server[remote ? "url" : "command"] ?? string.Empty;
        var arguments = (server["args"] as JArray)?.Select(item => (string?)item ?? string.Empty).ToArray() ?? [];
        var variables = new List<McpVariable>();
        if (server[remote ? "headers" : "env"] is JObject values)
        {
            foreach (var property in values.Properties())
            {
                var reference = property.Value is JObject secret ? (string?)secret["secretRef"] : null;
                var value = reference is null ? (string?)property.Value ?? string.Empty : string.Empty;
                variables.Add(new McpVariable(property.Name, value, reference is not null) { SecretReference = reference });
            }
        }

        return new McpServerDraft(name, remote, address) { Arguments = CommandLineSplitter.Join(arguments), Variables = variables };
    }

    internal static string Detail(string? json, string name)
    {
        if (Read(json, name) is not { } draft)
        {
            return string.Empty;
        }

        return draft.Remote || draft.Arguments.Length == 0 ? draft.Address : draft.Address + " " + draft.Arguments;
    }

    internal static string Write(string? json, (string? Previous, McpServerDraft Draft) change)
    {
        var document = Parse(json);
        if (document["mcpServers"] is not JObject servers)
        {
            servers = new JObject();
            document["mcpServers"] = servers;
        }

        Put(servers, change);
        return document.ToString(Formatting.Indented);
    }

    internal static string Merge(string json, IReadOnlyList<McpServerDraft> drafts)
    {
        var document = Parse(json);
        if (document.Count != 1 || document["mcpServers"] is not JObject servers)
        {
            throw new InvalidDataException();
        }

        for (var index = 0; index < drafts.Count; index++)
        {
            Put(servers, (null, drafts[index]));
        }

        return document.ToString(Formatting.Indented);
    }

    private static void Put(JObject servers, (string? Previous, McpServerDraft Draft) change)
    {
        var draft = change.Draft;
        var server = new JObject
        {
            ["transport"] = draft.Remote ? "http" : "stdio",
            [draft.Remote ? "url" : "command"] = draft.Address.Trim()
        };
        var arguments = CommandLineSplitter.Split(draft.Arguments);
        if (!draft.Remote && arguments.Count > 0)
        {
            server["args"] = new JArray(arguments);
        }

        if (draft.Variables.Count > 0)
        {
            var values = new JObject();
            for (var index = 0; index < draft.Variables.Count; index++)
            {
                var variable = draft.Variables[index];
                JToken value = variable.SecretReference is { } reference ? new JObject { ["secretRef"] = reference } : variable.Value;
                values[variable.Name.Trim()] = value;
            }

            server[draft.Remote ? "headers" : "env"] = values;
        }

        if (change.Previous is { } previous && previous != draft.Name)
        {
            servers.Remove(previous);
        }

        servers[draft.Name] = server;
    }

    internal static string Remove(string? json, string name)
    {
        var document = Parse(json);
        (document["mcpServers"] as JObject)?.Remove(name);
        return document.ToString(Formatting.Indented);
    }

    internal static IReadOnlyList<string> SecretReferences(string? json, string name) =>
        Read(json, name)?.Variables.Select(variable => variable.SecretReference).OfType<string>().ToArray() ?? [];

    private static JObject? Servers(string? json)
    {
        try
        {
            return Parse(json)["mcpServers"] as JObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JObject Parse(string? json) => JObject.Parse(string.IsNullOrWhiteSpace(json) ? Empty : json);
}
