using System.Text;
using System.Text.Json;

namespace Parley.Desktop.Chat.Presentation;

internal sealed record ToolResultContent(string Text, IReadOnlyList<(string MediaType, string Data)> Images)
{
    internal static ToolResultContent Parse(string? result)
    {
        if (string.IsNullOrEmpty(result) || !result.Contains("image", StringComparison.OrdinalIgnoreCase))
        {
            return new ToolResultContent(result ?? string.Empty, []);
        }

        try
        {
            using var document = JsonDocument.Parse(result);
            var items = Items(document.RootElement);
            if (items.ValueKind != JsonValueKind.Array)
            {
                return new ToolResultContent(result, []);
            }

            var text = new StringBuilder();
            var images = new List<(string, string)>();
            foreach (var item in items.EnumerateArray())
            {
                var type = ReadText(item, "type");
                if (type is "text" or "inputText" or "input_text" or "output_text")
                {
                    if (ReadText(item, "text") is { } part)
                    {
                        text.Append(text.Length > 0 ? "\n" : string.Empty).Append(part);
                    }
                }
                else if (type is "image" or "inputImage" or "input_image" or "image_url" && Image(item) is { } image)
                {
                    images.Add(image);
                }
            }

            return new ToolResultContent(text.ToString(), images);
        }
        catch (JsonException)
        {
            return new ToolResultContent(result, []);
        }
    }

    private static JsonElement Items(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            return root;
        }

        if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
            {
                return content;
            }

            if (root.TryGetProperty("contentItems", out var items) && items.ValueKind == JsonValueKind.Array)
            {
                return items;
            }
        }

        return default;
    }

    private static string? ReadText(JsonElement item, string name) => item.ValueKind == JsonValueKind.Object &&
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static (string, string)? Image(JsonElement item)
    {
        if (item.TryGetProperty("source", out var source) && ReadText(source, "data") is { Length: > 0 } encoded)
        {
            return (ReadText(source, "media_type") ?? "image/png", encoded);
        }

        if (ReadText(item, "data") is { Length: > 0 } raw)
        {
            return (ReadText(item, "mimeType") ?? ReadText(item, "media_type") ?? "image/png", raw);
        }

        var url = ReadText(item, "imageUrl") ?? ReadText(item, "image_url");
        if (url is null && item.TryGetProperty("image_url", out var nested))
        {
            url = ReadText(nested, "url");
        }

        if (url is not null && url.StartsWith("data:image/", StringComparison.Ordinal))
        {
            var marker = url.IndexOf(";base64,", StringComparison.Ordinal);
            if (marker > 5)
            {
                var media = url[5..marker];
                return (media, url[(marker + 8)..]);
            }
        }

        return null;
    }
}
