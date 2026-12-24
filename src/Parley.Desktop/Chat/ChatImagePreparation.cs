using System.Text.Json;
using Parley.Core;
using Parley.Desktop.Chat.Presentation;

namespace Parley.Desktop.Chat;

internal sealed class ChatImagePreparation(ChatImageStore storage, Func<ChatImageStore>? legacy = null)
{
    internal async Task<AttachmentPreview[]> PrepareUserAsync(IReadOnlyList<ChatAttachment> files, CancellationToken token)
    {
        var result = new AttachmentPreview[files.Count];
        for (var index = 0; index < files.Count; index++)
        {
            var preview = AttachmentPreview.FromAttachment(files[index]);
            result[index] = await storage.SaveAsync(preview, token).ConfigureAwait(false);
        }

        return result;
    }

    internal Task<ToolImagePresentation> PrepareToolAsync((string Name, string Arguments) tool, ToolCompleted completed,
        (string? Root, CancellationToken Token) context) => Task.Run(async () =>
    {
        var content = ToolResultContent.Parse(completed.Result);
        var path = ChatImageCapture.ImagePath(tool.Name, tool.Arguments, completed.Result);
        var origin = ToolClassifier.DisplayName(tool.Name);
        var images = new List<AttachmentPreview>();
        for (var index = 0; index < content.Images.Count; index++)
        {
            context.Token.ThrowIfCancellationRequested();
            var name = path is not null && content.Images.Count == 1 ? Path.GetFileName(path) : string.Empty;
            var data = AttachmentPreview.Decode(content.Images[index].Data);
            var attachment = new AttachmentPreview(name) { ImageData = data, Origin = origin, Unavailable = data is null };
            var prepared = await PrepareAsync(attachment, context.Token).ConfigureAwait(false);
            images.Add(prepared);
        }

        if (images.Count == 0 && path is not null && !completed.IsError)
        {
            var captured = context.Root is not null ? await ChatImageCapture.ReadAsync(path, context.Root, context.Token).ConfigureAwait(false) : null;
            var attachment = captured is null
                ? new AttachmentPreview(Path.GetFileName(path)) { Origin = origin, Unavailable = true }
                : captured with { Origin = origin };
            var prepared = await PrepareAsync(attachment, context.Token).ConfigureAwait(false);
            images.Add(prepared);
        }

        return new ToolImagePresentation(content.Images.Count > 0 ? content.Text : completed.Result, images);
    }, context.Token);

    internal Task<IReadOnlyList<AttachmentPreview>> RestoreAsync(SessionRecord record, CancellationToken token) => Task.Run<IReadOnlyList<AttachmentPreview>>(async () =>
    {
        if (record.Text is not { Length: <= 48_000_000 } payload)
        {
            return [];
        }

        try
        {
            var files = record.Code == "desktop_captured_image"
                ? JsonSerializer.Deserialize<AttachmentPreview>(payload) is { } single ? new[] { single } : []
                : JsonSerializer.Deserialize<AttachmentPreview[]>(payload) ?? [];
            if (record.Code == "desktop_attachments" && files.Length > 8)
            {
                return [];
            }

            var result = new List<AttachmentPreview>(files.Length);
            for (var index = 0; index < files.Length; index++)
            {
                token.ThrowIfCancellationRequested();
                if (files[index] is not { } attachment)
                {
                    continue;
                }

                var prepared = await PrepareAsync(attachment, token).ConfigureAwait(false);
                result.Add(prepared);
            }

            return result;
        }
        catch (JsonException)
        {
            return [];
        }
    }, token);

    private async Task<AttachmentPreview> PrepareAsync(AttachmentPreview attachment, CancellationToken token)
    {
        if (attachment.AssetId is not null)
        {
            return attachment with { Storage = storage, ImageData = null, Thumbnail = null };
        }

        if (attachment.ImageData is null)
        {
            return attachment;
        }

        if (legacy is not null)
        {
            var existing = await storage.BindExistingAsync(attachment, token).ConfigureAwait(false);
            return existing ?? await legacy().SaveAsync(attachment, token).ConfigureAwait(false);
        }

        return await storage.SaveAsync(attachment, token).ConfigureAwait(false);
    }
}
