using System.Text;
using Parley.Core;
using Parley.Desktop.Chat;

namespace Parley.Desktop.Infrastructure;

internal sealed class GitCommands(IProcessRunner processes)
{
    private const int MaxOutputCharacters = 1024 * 1024;

    private static readonly IReadOnlyDictionary<string, string?> RepositoryEnvironment = new Dictionary<string, string?>
    {
        ["GIT_DIR"] = null,
        ["GIT_COMMON_DIR"] = null,
        ["GIT_WORK_TREE"] = null,
        ["GIT_INDEX_FILE"] = null,
        ["GIT_OBJECT_DIRECTORY"] = null,
        ["GIT_ALTERNATE_OBJECT_DIRECTORIES"] = null,
        ["GIT_CONFIG_COUNT"] = null,
        ["GIT_CONFIG_PARAMETERS"] = null,
        ["GIT_OPTIONAL_LOCKS"] = "0",
        ["GIT_TERMINAL_PROMPT"] = "0"
    };

    internal async Task<string?> ReadAsync(string cwd, string[] arguments, CancellationToken token)
    {
        var result = await RunAsync(cwd, (arguments, null), token);
        return result is { ExitCode: 0 } ? result.Value.Output : null;
    }

    internal async Task<(int ExitCode, string? Output)?> RunAsync(
        string cwd, (string[] Arguments, string? Index) invocation, CancellationToken token)
    {
        string executable;
        try
        {
            executable = CliLocator.Find(null, "git");
        }
        catch (AgentBackendException error) when (error.Code == "git_cli_not_found")
        {
            return null;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var hooks = OperatingSystem.IsWindows() ? "core.hooksPath=NUL" : "core.hooksPath=/dev/null";
        string[] command = ["-c", hooks, .. invocation.Arguments];
        var request = new ProcessRequest(executable, command, cwd);
        var environment = invocation.Index is null ? RepositoryEnvironment
            : new Dictionary<string, string?>(RepositoryEnvironment) { ["GIT_INDEX_FILE"] = invocation.Index };
        request = request.WithEnvironment(environment);
        try
        {
            await using var process = await processes.StartAsync(request, deadline.Token);
            await process.StandardInput.DisposeAsync();
            using var output = new StreamReader(process.StandardOutput, Encoding.UTF8);
            var reading = ReadOutputAsync(output, deadline.Token);
            var draining = process.StandardError.CopyToAsync(Stream.Null, deadline.Token);
            var exiting = process.WaitForExitAsync(deadline.Token).AsTask();
            await Task.WhenAll(reading, draining, exiting);
            return (await exiting, await reading);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new AgentBackendException("worktree_git_timeout", "Git did not finish in time.");
        }
    }

    private static async Task<string?> ReadOutputAsync(StreamReader output, CancellationToken token)
    {
        StringBuilder? result = new();
        var buffer = new char[4096];
        var chunk = buffer.AsMemory();
        int count;
        while ((count = await output.ReadAsync(chunk, token)) != 0)
        {
            if (result is not null && count <= MaxOutputCharacters - result.Length)
            {
                result.Append(buffer, 0, count);
            }
            else
            {
                result = null;
            }
        }

        return result?.ToString();
    }
}
