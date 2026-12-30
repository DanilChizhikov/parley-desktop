using System.Text.Json;
using System.Text.Json.Serialization;
using Parley.Core;

namespace Parley.Desktop.PersonalDot;

internal sealed class DotWorkspaceStore(string directory, ISessionFileLocks locks, Action? requireAuthority = null)
{
    private const long MaximumBytes = 64L * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        MaxDepth = 32,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };
    private readonly string _path = Path.Combine(directory, "personal-dot.json");
    private readonly string _lockPath = Path.Combine(directory, "personal-dot.lock");
    private readonly string _operationPath = Path.Combine(directory, "personal-dot-operation.lock");

    internal async Task<DotWorkspaceState> ReadAsync(CancellationToken token)
    {
        requireAuthority?.Invoke();
        Directory.CreateDirectory(directory);
        using var gate = await AcquireAsync(_lockPath, token).ConfigureAwait(false);
        requireAuthority?.Invoke();
        return await ReadStateAsync(token).ConfigureAwait(false);
    }

    internal async Task<DotWorkspaceState> UpdateAsync(Func<DotWorkspaceState, DotWorkspaceState> update, CancellationToken token)
    {
        requireAuthority?.Invoke();
        Directory.CreateDirectory(directory);
        using var gate = await AcquireAsync(_lockPath, token).ConfigureAwait(false);
        requireAuthority?.Invoke();
        var current = await ReadStateAsync(token).ConfigureAwait(false);
        var next = update(current);
        DotWorkspaceRules.RequireState(next);
        requireAuthority?.Invoke();
        var temporary = _path + "." + Guid.NewGuid().ToString("N");
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, Options = FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var created = false;
        try
        {
            await using (var output = new FileStream(temporary, options))
            {
                created = true;
                await JsonSerializer.SerializeAsync(output, next, Options, token).ConfigureAwait(false);
                if (output.Length > MaximumBytes)
                    throw new IOException("The Dot workspace storage limit was reached.");
                output.Flush(flushToDisk: true);
            }
            token.ThrowIfCancellationRequested();
            requireAuthority?.Invoke();
            File.Move(temporary, _path, overwrite: true);
            created = false;
            return next;
        }
        finally
        {
            if (created)
            {
                requireAuthority?.Invoke();
                File.Delete(temporary);
            }
        }
    }

    private async Task<DotWorkspaceState> ReadStateAsync(CancellationToken token)
    {
        try
        {
            await using var input = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
            if (input.Length > MaximumBytes)
                throw new IOException("The Dot workspace storage limit was reached.");
            var state = await JsonSerializer.DeserializeAsync<DotWorkspaceState>(input, Options, token).ConfigureAwait(false);
            if (state is null)
                throw new InvalidDataException("The Dot workspace is empty.");
            DotWorkspaceRules.RequireState(state);
            return state;
        }
        catch (FileNotFoundException) { return new DotWorkspaceState(); }
    }

    internal Task<IDisposable> AcquireOperationAsync(CancellationToken token)
    {
        requireAuthority?.Invoke();
        Directory.CreateDirectory(directory);
        return AcquireAsync(_operationPath, token);
    }

    private async Task<IDisposable> AcquireAsync(string path, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            while (true)
            {
                timeout.Token.ThrowIfCancellationRequested();
                requireAuthority?.Invoke();
                var gate = locks.TryAcquire(path);
                if (gate is not null)
                    return gate;
                await Task.Delay(30, timeout.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            token.ThrowIfCancellationRequested();
            throw;
        }
        catch (OperationCanceledException)
        {
            throw new IOException("The Dot workspace is locked.");
        }
    }
}
