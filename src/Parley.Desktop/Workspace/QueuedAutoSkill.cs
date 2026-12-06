namespace Parley.Desktop.Workspace;

internal sealed record QueuedAutoSkill(Guid Id, string Invocation)
{
    internal string Name => AutoSkillQueue.SkillName(Invocation);
}
