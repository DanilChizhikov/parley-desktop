using Parley.Core;

namespace Parley.Desktop.Chat.Lead;

internal sealed record LeadWorkerReport(Guid Agent, TurnStatus Status, string Text, decimal? Context);
