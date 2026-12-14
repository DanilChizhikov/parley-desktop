using Parley.Desktop.Workspace;

namespace Parley.Desktop.Shell;

internal sealed record ProviderLimitSummary(BackendKind Kind, string Text, double Used);
