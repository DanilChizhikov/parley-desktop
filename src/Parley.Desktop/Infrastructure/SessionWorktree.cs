namespace Parley.Desktop.Infrastructure;

internal readonly record struct SessionWorktree(Guid Id, string Cwd, string? Branch = null)
{
    public static implicit operator SessionWorktree((Guid Id, string Cwd) session) => new(session.Id, session.Cwd);
}
