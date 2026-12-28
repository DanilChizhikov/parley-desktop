namespace Parley.Desktop.Chat.UnityDiagnostics;

internal sealed record UnityDiagnosticCall(string Name, int Frame = 0, int Thread = 0, int Limit = 0);
