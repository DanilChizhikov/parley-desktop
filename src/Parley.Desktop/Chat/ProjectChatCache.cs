using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed class ProjectChatCache
{
    private const int InactiveLimit = 3;

    private readonly Dictionary<Guid, ProjectChat> _chats = [];
    private readonly List<Guid> _recent = [];

    internal IEnumerable<ProjectChat> Values => _chats.Values;

    internal ProjectChat? Find(Guid id) => _chats.GetValueOrDefault(id);

    internal ProjectChat? Find(string root) => _recent.Select(id => _chats[id])
        .FirstOrDefault(chat => WorkspacePaths.Equal(root, chat.Root));

    internal void Add(ProjectChat chat)
    {
        var id = chat.Session.Id;
        _chats.Add(id, chat);
        Touch(id);
    }

    internal void Touch(string root)
    {
        if (Find(root) is { } chat)
        {
            Touch(chat.Session.Id);
        }
    }

    internal void Touch(Guid id)
    {
        _recent.Remove(id);
        _recent.Insert(0, id);
    }

    internal ProjectChat? Remove(Guid id)
    {
        if (!_chats.Remove(id, out var chat))
        {
            return null;
        }

        _recent.Remove(id);
        return chat;
    }

    internal IReadOnlyList<ProjectChat> TakeEvictions(string? selected) =>
        TakeEvictions(selected is null ? null : Find(selected)?.Session.Id);

    internal IReadOnlyList<ProjectChat> TakeEvictions(Guid? selected)
    {
        return TakeEvictions((selected, null));
    }

    internal IReadOnlyList<ProjectChat> TakeEvictions((Guid? Selected, Guid? Other) visible)
    {
        var inactive = 0;
        var evicted = new List<ProjectChat>();
        for (var index = 0; index < _recent.Count; index++)
        {
            var id = _recent[index];
            var chat = _chats[id];
            // Evicting a chat stops its Claude process, so chats with background tasks stay.
            if (id == visible.Selected || id == visible.Other || chat.IsRunning || chat.PreventRetirement || chat.Outbox.Items.Count != 0 || chat.HasBackgroundWork || ++inactive <= InactiveLimit)
            {
                continue;
            }

            evicted.Add(chat);
        }

        for (var index = 0; index < evicted.Count; index++)
        {
            Remove(evicted[index].Session.Id);
        }

        return evicted;
    }
}
