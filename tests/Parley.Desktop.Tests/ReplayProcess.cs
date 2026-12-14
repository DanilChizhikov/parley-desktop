using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using Parley.Core;

namespace Parley.Desktop.Tests;

internal sealed class ReplayProcess(Func<JsonObject, IReadOnlyList<string>> respond) : IRunningProcess, IProcessRunner
{
    private NamedPipeServerStream? _server;
    private NamedPipeClientStream? _client;
    private Task? _replay;

    public Stream StandardInput => _client!;
    public Stream StandardOutput => _client!;
    public Stream StandardError => Stream.Null;

    public async ValueTask<IRunningProcess> StartAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        var identifier = Guid.NewGuid().ToString("N");
        var name = "parley-" + identifier[..12];
        _server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        _client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        var connected = _server.WaitForConnectionAsync(cancellationToken);
        await _client.ConnectAsync(cancellationToken);
        await connected;
        _replay = RespondAsync(_server);
        return this;
    }

    public async ValueTask<int> WaitForExitAsync(CancellationToken cancellationToken)
    {
        if (_replay is not null)
        {
            await _replay.WaitAsync(cancellationToken);
        }

        return 0;
    }

    public ValueTask TerminateAsync(CancellationToken cancellationToken) => DisposeAsync();

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        try
        {
            if (_replay is not null)
            {
                await _replay;
            }
        }
        finally
        {
            _server?.Dispose();
        }
    }

    private async Task RespondAsync(Stream pipe)
    {
        using var reader = new StreamReader(pipe, leaveOpen: true);
        try
        {
            while (await reader.ReadLineAsync() is { } line)
            {
                var request = JsonNode.Parse(line)!.AsObject();
                var responses = respond(request);
                for (var index = 0; index < responses.Count; index++)
                {
                    var bytes = Encoding.UTF8.GetBytes(responses[index] + "\n");
                    await pipe.WriteAsync(bytes);
                }
            }
        }
        catch (IOException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
