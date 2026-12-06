using Parley.Core.Codex;

namespace Parley.Desktop.Chat;

internal sealed class CodexKeyHome : ICodexTemporaryHome
{
    public string DirectoryPath { get; } = Directory.CreateTempSubdirectory("parley-codex-").FullName;

    public ValueTask DisposeAsync()
    {
        if (Directory.Exists(DirectoryPath))
        {
            Directory.Delete(DirectoryPath, recursive: true);
        }

        return ValueTask.CompletedTask;
    }
}
