using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal static class PlanningModes
{
    internal static readonly PlanningStyle[] Styles = [PlanningStyle.None, PlanningStyle.GuidedInterview];

    internal static string Key(PlanningStyle style) => style == PlanningStyle.None ? "Plan" : style.ToString();

    internal static Geometry Icon(PlanningStyle style) => style switch
    {
        PlanningStyle.GuidedInterview => IconGeometry.MessageSquareText,
        _ => IconGeometry.ClipboardList
    };

    internal static string? Instructions(PlanningStyle style) => style switch
    {
        PlanningStyle.GuidedInterview => """
            Guided Interview. Stay read-only until the final plan is explicitly approved.
            Inspect the project, existing glossary, decision records and tests first. Resolve factual questions
            from the files. Interview the user in short rounds using the available question tool (ask_user,
            AskUserQuestion or request_user_input). Ask upstream decisions first. Give a recommended answer
            and trade-offs for each question. Check contradictory requirements and agree on domain terminology.
            Build on earlier answers, skipping already settled questions. Never request approval mid-interview.
            Present the final implementation plan for review. Include a Documents section with draft Markdown
            for GLOSSARY.md and relevant docs/adr/ records (context, decision, consequences), using existing
            project conventions and unused ADR numbers. Include saving the agreed drafts as implementation
            steps only after approval, respecting the chosen permissions. Preserve existing documents.
            """,
        _ => null
    };
}
