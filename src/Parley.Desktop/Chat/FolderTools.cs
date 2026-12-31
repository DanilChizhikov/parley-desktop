using System.Text;
using Newtonsoft.Json.Linq;
using Parley.Core;
using Parley.Desktop.Files;

namespace Parley.Desktop.Chat;

internal sealed class FolderTools(ProjectFolderAccess access)
{
    private const string List = "project_list";
    private const string Read = "project_read";
    private const string Write = "project_write";
    private const string PathSchema = """{"type":"object","properties":{"path":{"type":"string"}},"required":["path"],"additionalProperties":false}""";
    private const string EditSchema = """{"type":"object","properties":{"path":{"type":"string"},"text":{"type":"string"},"revision":{"type":"string"}},"required":["path","text","revision"],"additionalProperties":false}""";

    internal static readonly ToolDefinition[] Definitions =
    [
        new(List, "List a project directory by alias/path. Use an empty path for connected folders.", PathSchema) { Effect = ToolEffect.Read },
        new(Read, "Read a text file by alias/path and return its revision.", PathSchema) { Effect = ToolEffect.Read },
        new(Write, "Save text by alias/path with the revision from project_read. Use an empty revision to create a new file.", EditSchema) { Effect = ToolEffect.Edit }
    ];

    internal static bool Owns(string name) => name is List or Read or Write;

    internal static bool Valid(ToolCall call)
    {
        var args = JObject.Parse(call.ArgumentsJson);
        if (args["path"] is not JValue { Value: string { Length: <= 4096 } path } ||
            path.Length == 0 && call.Name != List || Path.IsPathRooted(path))
            return false;
        return call.Name == Write
            ? args.Count == 3 && args["revision"] is JValue { Value: string { Length: 0 or 64 } } &&
                args["text"] is JValue { Value: string { Length: <= 524288 } }
            : args.Count == 1 && call.Name is List or Read;
    }

    internal async ValueTask<ToolCompleted> RunAsync(ToolCall call, PermissionMode mode, CancellationToken token)
    {
        if (!Valid(call) || call.Name == Write && mode is not (PermissionMode.Manual or PermissionMode.AcceptEdits))
            return new ToolCompleted(call.Id, "Invalid call or permission mode.", true);

        using var lease = await access.AcquireUseAsync(token);
        var files = access.Files;
        var args = JObject.Parse(call.ArgumentsJson);
        var path = (string)args["path"]!;
        if (call.Name == List)
        {
            var entries = await files.ListAsync(path, token);
            var listing = string.Join("\n", entries.Take(500).Select(entry => entry.RelativePath + (entry.IsDirectory ? "/" : "")));
            return new ToolCompleted(call.Id, listing);
        }
        if (call.Name == Read)
        {
            var preview = await files.ReadAsync(path, token);
            if (preview.Text is not { } content)
                return new ToolCompleted(call.Id, "The file is unavailable for text preview.", true);
            return new ToolCompleted(call.Id, $"Revision: {preview.Revision.Digest}\n{content}");
        }
        var digest = (string)args["revision"]!;
        var expected = new FileRevision(digest.Length == 0 ? null : digest);
        var encoding = new UTF8Encoding(false, true);
        var format = new FileFormat(encoding, null);
        if (expected.Exists)
        {
            var preview = await files.ReadAsync(path, token);
            if (preview.Format is null || preview.Revision != expected)
                return new ToolCompleted(call.Id, "Read the current file before editing.", true);
            format = preview.Format;
        }
        var update = ((string)args["text"]!, format, expected);
        var result = await files.SaveAsync(path, update, token);
        return new ToolCompleted(call.Id, result.Saved ? "Saved." : "File changed. Read it again.", !result.Saved);
    }
}
