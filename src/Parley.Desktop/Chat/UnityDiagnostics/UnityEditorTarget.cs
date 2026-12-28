namespace Parley.Desktop.Chat.UnityDiagnostics;

internal sealed record UnityEditorTarget(UnityCliIdentity Cli, string Root, int Pid, int Port, long StartTicks);
