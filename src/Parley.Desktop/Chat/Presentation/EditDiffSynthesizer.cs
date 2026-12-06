namespace Parley.Desktop.Chat.Presentation;

internal static class EditDiffSynthesizer
{
    internal static IReadOnlyList<(string? Path, DiffDocument Diff)> Synthesize(string? name, string? arguments)
    {
        if (ToolArguments.Parse(arguments) is not { } input)
        {
            return [];
        }

        var path = input.Text("file_path", "path", "notebook_path");
        var kind = ToolClassifier.Classify(name);
        switch (kind)
        {
            case ToolKind.Edit when input.Text("patch", "diff") is { } patch:
                return [(path, UnifiedDiffParser.Parse(patch))];
            case ToolKind.Edit:
                var before = input.Text("old_string", "old_str", "old_source") ?? string.Empty;
                var after = input.Text("new_string", "new_str", "new_source") ?? string.Empty;
                return before.Length == 0 && after.Length == 0 ? [] : [(path, LineDiff.Compare(before, after))];
            case ToolKind.MultiEdit:
                var edits = input.Items("edits");
                var result = new List<(string?, DiffDocument)>();
                for (var index = 0; index < edits.Count; index++)
                {
                    var edit = edits[index];
                    var diff = LineDiff.Compare(edit.Text("old_string"), edit.Text("new_string"));
                    result.Add((index == 0 ? path : null, diff));
                }

                return result;
            case ToolKind.Patch:
                var changes = input.Items("changes");
                var patches = new List<(string?, DiffDocument)>();
                for (var index = 0; index < changes.Count; index++)
                {
                    var change = changes[index];
                    var text = change.Text("diff", "unified_diff", "patch");
                    if (text is not null)
                    {
                        patches.Add((change.Text("path"), UnifiedDiffParser.Parse(text)));
                    }
                }

                if (patches.Count == 0 && input.Text("patch", "input", "diff") is { } whole && UnifiedDiffParser.LooksLikeDiff(whole))
                {
                    patches.Add((path, UnifiedDiffParser.Parse(whole)));
                }

                return patches;
            default:
                return [];
        }
    }
}
