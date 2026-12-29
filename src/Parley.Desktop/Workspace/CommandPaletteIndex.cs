using Parley.Desktop.Chat;
using Parley.Desktop.PersonalDot;
using Parley.Desktop.Properties;
using Parley.Desktop.Settings;

namespace Parley.Desktop.Workspace;

internal sealed class CommandPaletteIndex
{
    private readonly List<CommandPaletteItem> _items = [];

    internal CommandPaletteIndex(WorkspaceState workspace, Func<string, (Guid Id, ProjectStatus Status)?> active,
        (bool ProjectsOnly, bool CanCreate) options)
    {
        if (!options.ProjectsOnly && options.CanCreate)
        {
            var command = new CommandPaletteItem(UiText.Get("NewChat"), string.Empty);
            _items.Add(command);
        }

        for (var i = 0; i < workspace.Projects.Count; i++)
        {
            var project = workspace.Projects[i];
            var projectItem = new CommandPaletteItem(project.Name, project.Root) { Project = project.Root };
            _items.Add(projectItem);
            if (options.ProjectsOnly)
            {
                continue;
            }

            var running = active(project.Root);
            for (var j = project.Sessions.Count - 1; j >= 0; j--)
            {
                var session = project.Sessions[j];
                var status = running is { } chat && chat.Id == session.Id ? chat.Status : ProjectStatus.Idle;
                var backend = session.Profile.DisplayName;
                var detail = $"{project.Name}  ·  {backend}  ·  {UiText.Get("Status" + status)}";
                var title = SessionLabel(session);
                var item = new CommandPaletteItem(title, detail) { Project = project.Root, Session = session.Id };
                _items.Add(item);
            }
        }
    }

    internal CommandPaletteItem[] Search(string? query)
    {
        var terms = query?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];
        return _items.Where(item => terms.All(term => Matches(item, term))).ToArray();
    }

    internal void AddDotConversations(IReadOnlyList<DotConversation> conversations)
    {
        for (var index = 0; index < conversations.Count; index++)
        {
            var conversation = conversations[index];
            var item = new CommandPaletteItem(conversation.Title, UiText.Get("DotPersonalDot")) { DotConversation = conversation.Id };
            _items.Add(item);
        }
    }

    internal void AddCommand(string resource, string? shortcut = null)
    {
        var item = new CommandPaletteItem(UiText.Get(resource), shortcut ?? string.Empty) { Command = resource };
        _items.Insert(0, item);
    }

    internal static string SessionLabel(SavedSession session)
    {
        var backend = session.Profile.DisplayName;
        return session.Title ?? backend + "  ·  " + session.CreatedAt.ToLocalTime().ToString("g");
    }

    private static bool Matches(CommandPaletteItem item, string term) =>
        item.Title.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
        item.Detail.Contains(term, StringComparison.CurrentCultureIgnoreCase);
}
