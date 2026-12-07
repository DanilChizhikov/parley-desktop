using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed record ContextHandoffChoice(Guid? Target, BackendProfile Profile, string Snapshot);
