using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed class ProjectChatCache
{
    private const int InactiveLimit = 3;

    private readonly Dictionary<string, ProjectChat> _chats = new(WorkspacePaths.Comparer);
    private readonly List<string> _recent = [];

    internal IEnumerable<ProjectChat> Values => _chats.Values;

    internal ProjectChat? Find(string root) => _chats.GetValueOrDefault(root);

    internal void Add(ProjectChat chat)
    {
        _chats.Add(chat.Root, chat);
        Touch(chat.Root);
    }

    internal void Touch(string root)
    {
        var index = _recent.FindIndex(item => WorkspacePaths.Equal(item, root));
        if (index >= 0)
        {
            _recent.RemoveAt(index);
        }

        _recent.Insert(0, root);
    }

    internal ProjectChat? Remove(string root)
    {
        if (!_chats.Remove(root, out var chat))
        {
            return null;
        }

        _recent.Remove(chat.Root);
        return chat;
    }

    internal IReadOnlyList<ProjectChat> TakeEvictions(string? selected)
    {
        var inactive = 0;
        var evicted = new List<ProjectChat>();
        for (var index = 0; index < _recent.Count; index++)
        {
            var root = _recent[index];
            var chat = _chats[root];
            if (WorkspacePaths.Equal(root, selected) || chat.IsRunning || ++inactive <= InactiveLimit)
            {
                continue;
            }

            evicted.Add(chat);
        }

        for (var index = 0; index < evicted.Count; index++)
        {
            Remove(evicted[index].Root);
        }

        return evicted;
    }
}
