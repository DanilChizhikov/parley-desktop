using System.Text;
using System.Text.Json;

namespace Parley.Desktop.Chat.Presentation;

internal sealed record ToolResultContent(string Text, IReadOnlyList<(string MediaType, string Data)> Images)
{
    private const int MaximumImages = 6;

    internal static ToolResultContent Parse(string? result)
    {
        if (string.IsNullOrEmpty(result) || !result.Contains("\"image\"", StringComparison.Ordinal))
        {
            return new ToolResultContent(result ?? string.Empty, []);
        }

        try
        {
            using var document = JsonDocument.Parse(result);
            var root = document.RootElement;
            var items = root.ValueKind == JsonValueKind.Array ? root
                : root.ValueKind == JsonValueKind.Object && root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array
                    ? content : default;
            if (items.ValueKind != JsonValueKind.Array)
            {
                return new ToolResultContent(result, []);
            }

            var text = new StringBuilder();
            var images = new List<(string, string)>();
            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("type", out var type))
                {
                    continue;
                }

                if (type.GetString() == "text" && item.TryGetProperty("text", out var value) && value.GetString() is { } part)
                {
                    text.Append(text.Length > 0 ? "\n" : string.Empty).Append(part);
                }
                else if (type.GetString() == "image" && images.Count < MaximumImages && Image(item) is { } image)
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

    private static (string, string)? Image(JsonElement item)
    {
        if (item.TryGetProperty("source", out var source) && source.ValueKind == JsonValueKind.Object &&
            source.TryGetProperty("data", out var data) && data.GetString() is { Length: > 0 } encoded)
        {
            var media = source.TryGetProperty("media_type", out var type) ? type.GetString() ?? "image/png" : "image/png";
            return (media, encoded);
        }

        if (item.TryGetProperty("data", out var inline) && inline.GetString() is { Length: > 0 } raw)
        {
            var media = item.TryGetProperty("mimeType", out var mime) ? mime.GetString() ?? "image/png" : "image/png";
            return (media, raw);
        }

        return null;
    }
}
