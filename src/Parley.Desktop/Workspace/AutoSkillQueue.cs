namespace Parley.Desktop.Workspace;

internal static class AutoSkillQueue
{
    internal static string SkillName(string invocation)
    {
        var space = invocation.IndexOf(' ');
        return space < 0 ? invocation : invocation[..space];
    }

    internal static IReadOnlyList<QueuedAutoSkill> FromOptions(ChatOptions options) =>
        options.AutoSkills.Where(item => !string.IsNullOrWhiteSpace(item))
            .GroupBy(SkillName, StringComparer.Ordinal).Select(group => NewRun(group.Last())).ToArray();

    internal static SavedSession Enqueue(SavedSession session, string invocation)
    {
        var configured = Edit(session, invocation);
        var pending = configured.PendingAutoSkills?.ToList() ?? [];
        var name = SkillName(invocation);
        if (pending.All(skill => skill.Name != name))
        {
            pending.Add(NewRun(invocation));
        }

        return configured with { PendingAutoSkills = pending.ToArray() };
    }

    internal static SavedSession Edit(SavedSession session, string invocation)
    {
        var name = SkillName(invocation);
        var configured = new List<string>();
        var replaced = false;
        var original = session.Options.AutoSkills;
        for (var index = 0; index < original.Count; index++)
        {
            var item = original[index];
            if (SkillName(item) != name)
            {
                configured.Add(item);
            }
            else if (!replaced)
            {
                configured.Add(invocation);
                replaced = true;
            }
        }

        if (!replaced)
        {
            configured.Add(invocation);
        }

        var next = session.PendingAutoSkills ?? FromOptions(session.Options);
        var pending = next.Select(skill => skill.Name == name && skill.Invocation != invocation ? NewRun(invocation) : skill).ToArray();
        return session with { Options = session.Options with { AutoSkills = configured.ToArray() }, PendingAutoSkills = pending };
    }

    internal static SavedSession Skip(SavedSession session, string name)
    {
        var pending = session.PendingAutoSkills ?? FromOptions(session.Options);
        return session with { PendingAutoSkills = pending.Where(skill => skill.Name != name).ToArray() };
    }

    internal static SavedSession Remove(SavedSession session, string name)
    {
        var skipped = Skip(session, name);
        var remaining = skipped.Options.AutoSkills.Where(skill => SkillName(skill) != name).ToArray();
        return skipped with { Options = skipped.Options with { AutoSkills = remaining } };
    }

    internal static IReadOnlyList<QueuedAutoSkill> RemoveDelivered(IReadOnlyList<QueuedAutoSkill>? pending, IReadOnlySet<Guid> delivered) =>
        pending is null ? [] : pending.Where(skill => !delivered.Contains(skill.Id)).ToArray();

    private static QueuedAutoSkill NewRun(string invocation) => new(Guid.NewGuid(), invocation);
}
