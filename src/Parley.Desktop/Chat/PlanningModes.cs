using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal static class PlanningModes
{
    internal static readonly PlanningStyle[] Styles = [PlanningStyle.None, PlanningStyle.GuidedInterview, PlanningStyle.ProposalReview];

    internal static string Key(PlanningStyle style) => style == PlanningStyle.None ? "Plan" : style.ToString();

    internal static Geometry Icon(PlanningStyle style) => style switch
    {
        PlanningStyle.GuidedInterview => IconGeometry.MessageSquareText,
        PlanningStyle.ProposalReview => IconGeometry.ListTodo,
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
        PlanningStyle.ProposalReview => """
            Proposal Review. Stay read-only. Research the project first. Rank unresolved decisions by impact.
            Present each round through the provider's normal plan review mechanism. Its plan body must be
            exactly one fenced parley-proposals block, containing a JSON array of 1 to 12 proposals, e.g.
            ```parley-proposals
            [{"title":"Choice to make","why":"Rationale and trade-offs","a":"Recommendation","b":"Alternative","c":"Another option"}]
            ```
            Use concise strings in the user's language. Keep titles and choices stable unless revised.
            Retain open decisions and respect accepted choices and feedback across rounds.
            After the user asks for the final plan, return ordinary Markdown without a proposals block,
            including the agreed decisions, implementation steps and tests. Wait for separate approval.
            """,
        _ => null
    };
}
