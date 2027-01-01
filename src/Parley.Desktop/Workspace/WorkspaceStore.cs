using System.Text.Json;
using System.Text.Json.Serialization;
using Parley.Core;

namespace Parley.Desktop.Workspace;

internal sealed class WorkspaceStore(string directory, ISessionFileLocks locks, Action? requireAuthority = null)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    private readonly string _path = Path.Combine(directory, "workspace.json");
    private readonly string _lockPath = Path.Combine(directory, "workspace.lock");
    private readonly ProjectMembershipLocks _memberships = new(directory);

    internal async Task<WorkspaceState> ReadAsync(CancellationToken token)
    {
        requireAuthority?.Invoke();
        try
        {
            using var gate = await AcquireAsync(token);
            requireAuthority?.Invoke();
            return await ReadStateAsync(token);
        }
        catch (DirectoryNotFoundException)
        {
            return NewWorkspace();
        }
    }

    internal async Task<IDisposable> AcquireFolderUseAsync(WorkspaceProject expected, CancellationToken token)
    {
        using var gate = await AcquireAsync(token);
        requireAuthority?.Invoke();
        var state = await ReadStateAsync(token);
        if (!expected.IsMultiFolder || state.Find(expected.Root) is not { } current || !current.Folders.SequenceEqual(expected.Folders))
            throw new IOException("The shared folders changed. Reopen this chat.");
        token.ThrowIfCancellationRequested();
        requireAuthority?.Invoke();
        return _memberships.AcquireUse(expected.Root);
    }

    internal async Task<bool> AuthorizeApprovalAsync(Func<WorkspaceState, bool> admit,
        Func<CancellationToken, ValueTask> verify, CancellationToken token)
    {
        using var gate = await AcquireAsync(token);
        requireAuthority?.Invoke();
        var state = await ReadStateAsync(token);
        await verify(token);
        token.ThrowIfCancellationRequested();
        requireAuthority?.Invoke();
        return admit(state);
    }

    private async Task<WorkspaceState> ReadStateAsync(CancellationToken token)
    {
        try
        {
            await using var input = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                4096, useAsync: true);
            return await JsonSerializer.DeserializeAsync<WorkspaceState>(input, Options, token)
                ?? throw new InvalidDataException("The workspace settings are empty.");
        }
        catch (FileNotFoundException)
        {
            return NewWorkspace();
        }
        catch (DirectoryNotFoundException)
        {
            return NewWorkspace();
        }
    }

    private static WorkspaceState NewWorkspace() => new() { Preferences = new WorkspacePreferences { Theme = DesktopTheme.Dark } };

    internal Task<WorkspaceState> UpdateAsync(Func<WorkspaceState, WorkspaceState> update, CancellationToken token) =>
        UpdateCheckedAsync(update, null, token);

    internal async Task<WorkspaceState> UpdateCheckedAsync(Func<WorkspaceState, WorkspaceState> update,
        Func<CancellationToken, ValueTask>? verify, CancellationToken token)
    {
        requireAuthority?.Invoke();
        Directory.CreateDirectory(directory);
        using var gate = await AcquireAsync(token);
        requireAuthority?.Invoke();
        var current = await ReadStateAsync(token);
        if (verify is not null)
        {
            await verify(token);
        }
        var changed = update(current);
        using var memberships = _memberships.AcquireChanges(current, changed);
        requireAuthority?.Invoke();
        var temporary = _path + "." + Guid.NewGuid().ToString("N");
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(output, changed, Options, token);
                output.Flush(flushToDisk: true);
            }

            token.ThrowIfCancellationRequested();
            requireAuthority?.Invoke();
            File.Move(temporary, _path, overwrite: true);
            return changed;
        }
        finally
        {
            requireAuthority?.Invoke();
            File.Delete(temporary);
        }
    }

    private async Task<IDisposable> AcquireAsync(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            while (true)
            {
                timeout.Token.ThrowIfCancellationRequested();
                requireAuthority?.Invoke();
                var gate = locks.TryAcquire(_lockPath);
                if (gate is not null)
                {
                    return gate;
                }

                await Task.Delay(30, timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new IOException("The workspace settings are locked.");
        }
    }
}
