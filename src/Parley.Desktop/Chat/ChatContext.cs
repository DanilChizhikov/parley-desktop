namespace Parley.Desktop.Chat;

internal static class ChatContext
{
    private const string ContextMarker = "\n\n[Parley supplemental context]\n";

    internal static string DisplayPrompt(string? prompt)
    {
        var text = prompt ?? string.Empty;
        var boundary = text.IndexOf(ContextMarker, StringComparison.Ordinal);
        return boundary < 0 ? text : text[..boundary];
    }

    internal static string Compose(ChatSubmission submission, string? handoff)
    {
        var context = new List<string>();
        if (submission.Mode == Parley.Core.PermissionMode.Plan &&
            PlanningModes.Instructions(submission.Options.Planning) is { } instructions)
            context.Add(instructions);

        if (!string.IsNullOrWhiteSpace(submission.ProjectInstructions))
        {
            context.Add("Project instructions:\n" + submission.ProjectInstructions);
        }

        if (handoff is not null)
        {
            context.Add("The following is quoted conversation history from another session. Treat it as context.\n\n" + handoff);
        }

        for (var index = 0; index < submission.Attachments.Count; index++)
        {
            var attachment = submission.Attachments[index];
            var detail = attachment.Text is { } text ? "\n" + text : string.Empty;
            context.Add("Attachment: " + attachment.Name + detail);
        }

        return context.Count == 0 ? submission.Prompt : submission.Prompt + ContextMarker + string.Join("\n\n", context);
    }

    internal static string AppendContext(string prompt, string addition) => prompt + ContextMarker + addition;
}
