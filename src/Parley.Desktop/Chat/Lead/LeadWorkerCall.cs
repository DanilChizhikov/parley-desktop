using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat.Lead;

internal sealed record LeadWorkerCall(LeadTaskEntry Task, BackendProfile Profile, string Prompt, bool Reviewer, Guid? Resume, IDisposable Lease);
