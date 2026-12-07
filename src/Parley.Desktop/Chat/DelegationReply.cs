using Parley.Core;

namespace Parley.Desktop.Chat;

internal sealed record DelegationReply(string Context, Func<TurnStatus, Task> Complete);
