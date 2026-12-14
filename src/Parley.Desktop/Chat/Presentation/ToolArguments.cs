using System.Text.Json;

namespace Parley.Desktop.Chat.Presentation;

internal sealed class ToolArguments
{
    private readonly JsonElement _root;

    private ToolArguments(JsonElement root)
    {
        _root = root;
    }

    internal bool IsEmpty => _root.ValueKind != JsonValueKind.Object || !_root.EnumerateObject().Any();

    internal static ToolArguments? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement.Clone();
            return root.ValueKind == JsonValueKind.Object ? new ToolArguments(root) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal string? Text(params string[] names)
    {
        for (var index = 0; index < names.Length; index++)
        {
            if (!_root.TryGetProperty(names[index], out var value))
            {
                continue;
            }

            var text = value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Array => Join(value),
                JsonValueKind.Null or JsonValueKind.Undefined => null,
                _ => value.GetRawText(),
            };
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text;
            }
        }

        return null;
    }

    internal IReadOnlyList<ToolArguments> Items(string name)
    {
        if (!_root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var items = new List<ToolArguments>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object)
            {
                items.Add(new ToolArguments(item));
            }
        }

        return items;
    }

    internal int Count(string name) =>
        _root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? value.GetArrayLength() : 0;

    internal string? FirstText()
    {
        foreach (var property in _root.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(property.Value.GetString()))
            {
                return property.Value.GetString();
            }
        }

        return null;
    }

    internal string Pretty()
    {
        var options = new JsonSerializerOptions { WriteIndented = true };
        return JsonSerializer.Serialize(_root, options);
    }

    private static string? Join(JsonElement array)
    {
        var parts = new List<string>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { } part)
            {
                parts.Add(part.Contains(' ', StringComparison.Ordinal) ? $"\"{part}\"" : part);
            }
        }

        return parts.Count == 0 ? null : string.Join(' ', parts);
    }
}
