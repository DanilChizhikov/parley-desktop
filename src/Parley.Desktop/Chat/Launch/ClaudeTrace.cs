using System.Text;
using System.Text.Json;

namespace Parley.Desktop.Chat.Launch;

/// <summary>
/// Writes the raw stream-json traffic of one Claude process to a JSONL file when PARLEY_CLAUDE_TRACE=1.
/// Each line is {"t":seconds,"dir":"in|out","line":"..."}. The file holds prompts and replies, so tracing is opt-in.
/// </summary>
internal sealed class ClaudeTrace : IDisposable
{
    internal const string Variable = "PARLEY_CLAUDE_TRACE";

    private readonly object _gate = new();
    private readonly StreamWriter _writer;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private bool _disposed;

    private ClaudeTrace(string path)
    {
        Path = path;
        _writer = new StreamWriter(path, append: false, new UTF8Encoding(false)) { AutoFlush = true };
    }

    internal string Path { get; }

    internal static ClaudeTrace? Open()
    {
        if (Workspace.WorkspacePaths.TestProfile is not null || Environment.GetEnvironmentVariable(Variable) != "1")
        {
            return null;
        }

        try
        {
            var directory = Directory();
            System.IO.Directory.CreateDirectory(directory);
            var name = $"claude-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}.jsonl";
            return new ClaudeTrace(System.IO.Path.Combine(directory, name));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static string Directory()
    {
        if (Workspace.WorkspacePaths.TestProfile is { } profile)
        {
            profile.RequireSame();
            return System.IO.Path.Combine(profile.DirectoryPath, "logs");
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return OperatingSystem.IsMacOS()
            ? System.IO.Path.Combine(home, "Library", "Logs", "Parley")
            : System.IO.Path.Combine(Workspace.WorkspacePaths.SettingsDirectory(), "logs");
    }

    internal void Record(string direction, string line)
    {
        var entry = JsonSerializer.Serialize(new TraceLine(Math.Round(_clock.Elapsed.TotalSeconds, 3), direction, line));
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                _writer.WriteLine(entry);
            }
            catch (IOException)
            {
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _writer.Dispose();
        }
    }

    private sealed record TraceLine(double t, string dir, string line);
}
