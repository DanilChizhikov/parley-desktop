using System.Collections;
using System.Text.Json;
using System.Text.Json.Nodes;
using Parley.Core;

namespace Parley.Desktop.Chat.UnityDiagnostics;

internal sealed class UnityCliProcess(IProcessRunner processes)
{
    private const int MaximumOutputBytes = 1024 * 1024;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(9);
    private static readonly string[] Options =
    [
        "--json", "--no-banner", "--non-interactive", "--no-pager", "--no-color", "--proxy-disable", "--no-log-proxy"
    ];

    internal async Task<JsonObject?> RunAsync(
        (UnityCliIdentity Cli, string Root, string[] Arguments) invocation,
        (Func<CancellationToken, ValueTask<bool>> Confirm, Func<bool> IsCurrent)? authorize, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(Timeout);
        try
        {
            var current = await UnityDiagnosticPaths.IdentifyCliAsync(invocation.Cli.Path, deadline.Token);
            if (current != invocation.Cli || UnityDiagnosticPaths.ProjectRoot(invocation.Root) != invocation.Root)
            {
                return null;
            }

            string[] arguments = [.. Options, .. invocation.Arguments];
            var request = new ProcessRequest(invocation.Cli.Path, arguments, invocation.Root);
            request = request.WithEnvironment(EnvironmentFor(invocation.Root));
            if (authorize is { } admission && !await admission.Confirm(deadline.Token))
            {
                return null;
            }

            if (!UnityDiagnosticPaths.IsSameExecutable(invocation.Cli) ||
                UnityDiagnosticPaths.ProjectRoot(invocation.Root) != invocation.Root ||
                authorize is { } currentAdmission && !currentAdmission.IsCurrent())
            {
                return null;
            }

            token.ThrowIfCancellationRequested();
            deadline.Token.ThrowIfCancellationRequested();
            await using var process = await processes.StartAsync(request, deadline.Token);
            await process.StandardInput.DisposeAsync();
            var output = ReadOutputAsync(process.StandardOutput, deadline.Token);
            var draining = process.StandardError.CopyToAsync(Stream.Null, deadline.Token);
            var exiting = process.WaitForExitAsync(deadline.Token).AsTask();
            await Task.WhenAll(output, draining, exiting);
            token.ThrowIfCancellationRequested();
            deadline.Token.ThrowIfCancellationRequested();
            var bytes = await output;
            return await exiting == 0 && bytes is not null ? JsonNode.Parse(bytes) as JsonObject : null;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or
            System.ComponentModel.Win32Exception or JsonException or ArgumentException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    private static IReadOnlyDictionary<string, string?> EnvironmentFor(string root)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var variables = new Dictionary<string, string?>(comparer);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string name && (name.StartsWith("UNITY_", StringComparison.OrdinalIgnoreCase) ||
                name is "NODE_OPTIONS" or "NODE_PATH" or "LD_PRELOAD" or "DYLD_INSERT_LIBRARIES"))
            {
                variables[name] = null;
            }
        }

        variables["UNITY_PROJECT_PATH"] = root;
        return variables;
    }

    private static async Task<byte[]?> ReadOutputAsync(Stream stream, CancellationToken token)
    {
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        var oversized = false;
        int count;
        while ((count = await stream.ReadAsync(buffer, token)) != 0)
        {
            if (!oversized && count <= MaximumOutputBytes - output.Length)
            {
                output.Write(buffer, 0, count);
            }
            else
            {
                oversized = true;
            }
        }

        return oversized ? null : output.ToArray();
    }
}
