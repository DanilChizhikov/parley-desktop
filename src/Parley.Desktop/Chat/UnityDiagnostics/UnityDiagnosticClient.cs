using System.Globalization;
using System.Text.Json.Nodes;

namespace Parley.Desktop.Chat.UnityDiagnostics;

internal sealed class UnityDiagnosticClient(UnityCliProcess cli, string cliPath)
{
    internal async Task<UnityEditorTarget?> DiscoverAsync(string workingDirectory, CancellationToken token)
    {
        var root = UnityDiagnosticPaths.ProjectRoot(workingDirectory);
        if (root is null)
        {
            return null;
        }

        var executable = await UnityDiagnosticPaths.IdentifyCliAsync(cliPath, token);
        if (executable is null)
        {
            return null;
        }

        var editor = await ReadEditorAsync(executable, root, token);
        if (editor is not { } selected)
        {
            return null;
        }

        var target = new UnityEditorTarget(executable, root, selected.Pid, selected.Port, 0);
        var script = UnityDiagnosticScript.Identity(root, selected.Pid);
        var identity = await CommandAsync((target, script), null, token);
        if (identity is null || !TryValue(identity, "pid", out int pid) || pid != selected.Pid ||
            !TryValue(identity, "dataPath", out string? dataPath) || dataPath != Path.Combine(root, "Assets") ||
            !TryValue(identity, "startTicks", out long ticks) || ticks <= 0)
        {
            return null;
        }

        return target with { StartTicks = ticks };
    }

    internal async Task<JsonObject?> ExecuteAsync(UnityDiagnosticAccess access,
        (UnityDiagnosticCall Call, (Func<CancellationToken, ValueTask<bool>> Confirm, Func<bool> IsCurrent) Authorize) invocation, CancellationToken token)
    {
        var target = access.Target;
        if (!access.IsActive)
        {
            return null;
        }

        if (!await IsCurrentAsync(target, token))
        {
            access.Revoke();
            return null;
        }

        var script = UnityDiagnosticScript.Build(target, invocation.Call);
        return await CommandAsync((target, script), invocation.Authorize, token);
    }

    internal async Task<bool> IsCurrentAsync(UnityEditorTarget target, CancellationToken token)
    {
        var editor = await ReadEditorAsync(target.Cli, target.Root, token);
        if (editor != (target.Pid, target.Port))
        {
            return false;
        }

        var script = UnityDiagnosticScript.Identity(target.Root, target.Pid);
        var identity = await CommandAsync((target, script), null, token);
        return identity is not null && TryValue(identity, "pid", out int pid) && pid == target.Pid &&
            TryValue(identity, "dataPath", out string? path) && path == Path.Combine(target.Root, "Assets") &&
            TryValue(identity, "startTicks", out long ticks) && ticks == target.StartTicks;
    }

    private async Task<(int Pid, int Port)?> ReadEditorAsync(UnityCliIdentity executable, string root, CancellationToken token)
    {
        string[] arguments = ["status", "--project-path", root];
        var response = await cli.RunAsync((executable, root, arguments), null, token);
        try
        {
            if (response is null || !TryValue(response, "success", out bool success) || !success ||
                response["data"] is not JsonObject data || !TryValue(data, "partial", out bool partial) || partial ||
                !TryValue(data, "count", out int count) || count != 1 ||
                data["instances"] is not JsonArray { Count: 1 } instances ||
                instances[0] is not JsonObject instance || !TryValue(instance, "projectPath", out string? project) ||
                project is null || UnityDiagnosticPaths.ProjectRoot(project) != root ||
                !TryValue(instance, "state", out string? state) || state != "ready" ||
                !TryValue(instance, "pid", out int pid) || pid <= 0 || !TryValue(instance, "port", out int port) ||
                port is <= 0 or > 65535)
            {
                return null;
            }

            return (pid, port);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private async Task<JsonObject?> CommandAsync((UnityEditorTarget Target, string Script) command,
        (Func<CancellationToken, ValueTask<bool>> Confirm, Func<bool> IsCurrent)? authorize, CancellationToken token)
    {
        var (target, script) = command;
        var pid = target.Pid.ToString(CultureInfo.InvariantCulture);
        var port = target.Port.ToString(CultureInfo.InvariantCulture);
        string[] arguments = ["command", "--project-path", target.Root, "--pid", pid, "--port", port, "--timeout", "7", "eval", script];
        var response = await cli.RunAsync((target.Cli, target.Root, arguments), authorize, token);
        try
        {
            if (response is null || !TryValue(response, "success", out bool success) || !success ||
                response["data"] is not JsonObject data || !TryValue(data, "command", out string? commandName) || commandName != "eval" ||
                data["target"] is not JsonObject addressed || !TryValue(addressed, "host", out string? host) || host != "127.0.0.1" ||
                !TryValue(addressed, "port", out int addressedPort) || addressedPort != target.Port ||
                !TryValue(addressed, "projectPath", out string? project) || project is null ||
                UnityDiagnosticPaths.ProjectRoot(project) != target.Root || data["result"] is not JsonObject result ||
                !TryValue(result, "success", out bool evaluated) || !evaluated || result["result"] is not JsonObject payload)
            {
                return null;
            }

            return payload;
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static bool TryValue<T>(JsonObject item, string name, out T? value)
    {
        try
        {
            if (item[name] is JsonValue field && field.TryGetValue(out T? typed))
            {
                value = typed;
                return true;
            }
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
        }

        value = default;
        return false;
    }
}
