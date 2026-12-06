using Parley.Core;

namespace Parley.Desktop.Chat;

internal sealed class PreviewBackend : IAgentBackend
{
    public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken cancellationToken)
    {
        BackendEvent[] events =
        [
            new ReasoningDelta("Reviewing the workspace and available files."),
            new ToolStarted(new ToolCall("preview", "read_file", """{"path":"README.md"}""")),
            new ToolCompleted("preview", "The README describes the workspace.", false),
            new TextDelta("## Project status\n\n- [x] Read `README.md:3`\n- [ ] Run the build\n\n"),
            new TextDelta("```diff\n- Pending review\n+ Working tree ready\n```"),
            new TextDelta("\n\n```csharp\nvar result = \"Ready\";\n```"),
            new UsageReported(619, 214),
            new ContextUsageReported(833, 8192)
        ];
        for (var index = 0; index < events.Length; index++)
        {
            await Task.Delay(120, cancellationToken);
            await sink.PublishAsync(events[index], cancellationToken);
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
