using Parley.Core;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed class PreviewBackend(BackendKind kind) : IAgentBackend
{
    internal static string Command(PreviewScenario scenario) => "/preview " + scenario.ToString().ToLowerInvariant();

    public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken cancellationToken)
    {
        if (request.Prompt.Contains("You are the Lead Agent.", StringComparison.Ordinal) && request.ToolPolicy is { } leadPolicy)
        {
            await PreviewLeadAsync(request, leadPolicy, sink, cancellationToken);
            return;
        }
        if (request.Prompt.StartsWith("Independently review the prior worker's output", StringComparison.Ordinal))
        {
            await Task.Delay(500, cancellationToken);
            var result = request.Prompt.Contains("Resolve minimum supported width") && !request.Prompt.Contains("User confirmed")
                ? """{"decision":"blocked","feedback":"Which minimum width should be supported: 760 or 900 pixels?"}"""
                : """{"decision":"accepted","feedback":"The fixture report was verified."}""";
            await sink.PublishAsync(new TextDelta(result), cancellationToken);
            return;
        }
        if (request.Prompt.StartsWith("Work only on the assigned task;", StringComparison.Ordinal))
        {
            await Task.Delay(request.Prompt.Contains("Improve composer layout") ? 3500 : 900, cancellationToken);
            var report = request.Prompt.Contains("Open revision remarks/user decisions: ") && (request.Prompt.Contains("760") || request.Prompt.Contains("900"))
                ? "Result: User confirmed the supported width.\nFiles: layout.md\nChecks: Fixture verified.\nOpen: None."
                : "Result: Assigned fixture inspected.\nFiles: Assigned files.\nChecks: Fixture verified.\nOpen: None.";
            await sink.PublishAsync(new TextDelta(report), cancellationToken);
            await sink.PublishAsync(new ContextUsageReported(1000, 200000), cancellationToken);
            return;
        }
        var scenario = ReadScenario(request.Prompt);
        if (scenario is PreviewScenario.Permission or PreviewScenario.Question or PreviewScenario.Plan or PreviewScenario.EnterPlan)
        {
            await ReviewAsync(scenario, sink, cancellationToken);
            return;
        }

        if (scenario == PreviewScenario.Delegation && request.ToolPolicy is { } policy)
        {
            await PreviewDelegationAsync(policy, (request.Mode, sink), cancellationToken);
            return;
        }

        if (request.Prompt.StartsWith("Inspect the fixture report\n", StringComparison.Ordinal))
        {
            await sink.PublishAsync(new TextDelta("Reviewer found one missing check."), cancellationToken);
            return;
        }

        if (request.Prompt.StartsWith("Summarize the fixture output\n", StringComparison.Ordinal))
        {
            await sink.PublishAsync(new TextDelta("Worker found two sample files."), cancellationToken);
            return;
        }

        if (request.Prompt.StartsWith("Delegation results\n", StringComparison.Ordinal))
        {
            await sink.PublishAsync(new TextDelta("I processed the returned delegation results."), cancellationToken);
            return;
        }

        if (scenario == PreviewScenario.LongTurn)
        {
            var progressEvents = LongTurnEvents().ToArray();
            await PlayAsync(progressEvents, sink, cancellationToken);
            return;
        }

        if (scenario == PreviewScenario.SignIn)
        {
            var code = kind switch
            {
                BackendKind.Claude => "claude_auth_required",
                BackendKind.OpenAi => "openai_authentication",
                _ => "codex_auth_required",
            };
            throw new AgentBackendException(code, "The preview provider requires authentication.");
        }

        if (scenario == PreviewScenario.Failure)
        {
            throw new AgentBackendException("preview_backend_exited", "The preview backend exited unexpectedly.");
        }

        var events = Events(scenario);
        await PlayAsync(events, sink, cancellationToken);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static PreviewScenario ReadScenario(string prompt)
    {
        var firstLine = prompt.AsSpan();
        var boundary = firstLine.IndexOf('\n');
        if (boundary >= 0)
        {
            firstLine = firstLine[..boundary];
        }

        const string prefix = "/preview ";
        return firstLine.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            Enum.TryParse<PreviewScenario>(firstLine[prefix.Length..].Trim(), ignoreCase: true, out var scenario)
            ? scenario : PreviewScenario.Showcase;
    }

    private static BackendEvent[] Events(PreviewScenario scenario) => scenario switch
    {
        PreviewScenario.Showcase =>
        [
            new ToolStarted(new ToolCall("preview-outline", "TodoWrite", """
                {"todos":[
                  {"content":"Audit composer pickers","status":"completed"},
                  {"content":"Create shared picker styling","status":"completed"},
                  {"content":"Style the permission modes","status":"completed"},
                  {"content":"Update tooltips","status":"in_progress"},
                  {"content":"Run composer UI tests","status":"pending"},
                  {"content":"Check all three themes","status":"pending"}
                ]}
                """)),
            new ToolCompleted("preview-outline", "Updated 6 items.", false),
            new ToolStarted(new ToolCall("preview-read-composer", "read_file", """{"path":"ModePicker.cs"}""")),
            new ToolCompleted("preview-read-composer", "The picker sets classes for each permission mode.", false),
            new ToolStarted(new ToolCall("preview-search-style", "grep", """{"pattern":"composer-picker"}""")),
            new ToolCompleted("preview-search-style", "Found the composer picker styles.", false),
            new TextDelta("The picker shares the footer styling and highlights the active permission mode."),
            new ToolStarted(new ToolCall("preview-edit-mode", "edit", """{"path":"ModePicker.cs"}""")),
            new ToolCompleted("preview-edit-mode", """
                --- a/ModePicker.cs
                +++ b/ModePicker.cs
                @@ -5,4 +5,7 @@
                 internal static class ModePicker
                 {
                -    public static string Label(bool planning) => planning ? "Plan mode" : "Manual";
                +    public static string Label(bool planning)
                +    {
                +        return planning ? "Plan mode" : "Manual";
                +    }
                 }
                """, false),
            new ToolStarted(new ToolCall("preview-build", "Bash", """{"command":"dotnet build Parley.slnx -c Release"}""")),
            new ToolCompleted("preview-build", "Build succeeded.\n    0 Warning(s)\n    0 Error(s)", false),
            new TextDelta("The picker updates the active mode in `ModePicker.cs:5`. The Release build is clean."),
            new UsageReported(12000, 3400),
            new ContextUsageReported(72000, 200000),
            new PlanLimitsReported(new PlanLimitWindow(42, DateTimeOffset.UtcNow.AddHours(2.8)),
                new PlanLimitWindow(59, DateTimeOffset.UtcNow.AddDays(4.25))),
        ],
        PreviewScenario.Markdown =>
        [
            new TextDelta("## Project status\n\n- [x] Read `README.md:3`\n- [ ] Run the build\n\n"),
            new TextDelta("| Check | Result |\n| --- | --- |\n| README | Present |\n| Build | Pending |\n\n"),
            new TextDelta("> Review the project before making changes.\n\n```csharp\nvar result = \"Ready\";\n```"),
        ],
        PreviewScenario.Subagents =>
        [
            new ToolStarted(new ToolCall("preview-agent-explore", "Task", """{"subagent_type":"Explore","description":"Map the project structure","prompt":"List the folders and summarize what each one contains."}""")),
            new ToolStarted(new ToolCall("preview-agent-review", "Task", """{"subagent_type":"reviewer","description":"Review the README","prompt":"Check the README for missing build steps."}""")),
            new ToolCompleted("preview-agent-explore", "The project has a `src` folder with the app and a `tests` folder with unit tests.", false),
            new ToolStarted(new ToolCall("preview-bash", "Bash", """{"command":"dotnet test","description":"Run the unit tests"}""")),
            new ToolCompleted("preview-bash", "Passed!  - Failed: 0, Passed: 42, Skipped: 0", false),
            new ToolCompleted("preview-agent-review", "The README is missing the build command.", false),
            new TextDelta("Both subagents finished. The README needs a build section."),
        ],
        PreviewScenario.Images =>
        [
            new ToolStarted(new ToolCall("preview-image-read", "Read", """{"file_path":"AppIcon.png"}""")),
            new ToolCompleted("preview-image-read", PreviewImageResult("AppIcon.png"), false),
            new ToolStarted(new ToolCall("preview-screenshot", "Screenshot", "{}")),
            new ToolCompleted("preview-screenshot", PreviewImageResult("TrayIcon.png"), false),
            new TextDelta("Both images are available in the same turn gallery."),
        ],
        PreviewScenario.ToolGallery =>
        [
            new ToolStarted(new ToolCall("preview-grep", "Grep", """{"pattern":"TODO","path":"src"}""")),
            new ToolCompleted("preview-grep", "src/App.cs:12: // TODO: handle errors", false),
            new ToolStarted(new ToolCall("preview-fetch", "WebFetch", """{"url":"https://docs.avaloniaui.net/docs/welcome"}""")),
            new ToolCompleted("preview-fetch", "Avalonia is a cross-platform UI framework for .NET.", false),
            new ToolStarted(new ToolCall("preview-multi", "MultiEdit", """{"file_path":"README.md","edits":[{"old_string":"# Example project","new_string":"# Example project\n\nBuild with `dotnet build`."},{"old_string":"Review the project","new_string":"Review the project carefully"}]}""")),
            new ToolCompleted("preview-multi", "Applied 2 edits.", false),
            new ToolStarted(new ToolCall("preview-write", "Write", """{"file_path":"notes/plan.md","content":"# Plan\n\n1. Build\n2. Test\n"}""")),
            new ToolCompleted("preview-write", "Created notes/plan.md", false),
            new ToolStarted(new ToolCall("preview-mcp", "mcp__github__search_issues", """{"query":"is:open label:bug"}""")),
            new ToolCompleted("preview-mcp", "Found 3 open issues.", false),
            new ToolStarted(new ToolCall("preview-skill", "Skill", """{"skill":"review"}""")),
            new ToolCompleted("preview-skill", string.Empty, false),
            new TextDelta("These are the tool cards the chat can show."),
        ],
        PreviewScenario.Reasoning =>
        [
            new ReasoningDelta("Reviewing the workspace and available files. "),
            new ReasoningDelta("The README identifies the next step."),
            new TextDelta("The project is ready for review."),
        ],
        PreviewScenario.Tools =>
        [
            new ToolStarted(new ToolCall("preview-read", "read_file", """{"path":"README.md"}""")),
            new ToolCompleted("preview-read", "The README describes the workspace.", false),
            new ToolStarted(new ToolCall("preview-search", "search", """{"query":"build"}""")),
            new ToolCompleted("preview-search", "No matching text was found.", true),
            new TextDelta("Read `README.md:3` and checked for build instructions."),
        ],
        PreviewScenario.Edits =>
        [
            new ToolStarted(new ToolCall("preview-edit", "edit", """{"path":"README.md"}""")),
            new ToolCompleted("preview-edit", "--- a/README.md\n+++ b/README.md\n@@ -1 +1 @@\n-Pending review\n+Ready for review", false),
            new TextDelta("```diff\n- Pending review\n+ Ready for review\n```"),
        ],
        PreviewScenario.Todos =>
        [
            new ToolStarted(new ToolCall("preview-todos", "TodoWrite", """{"todos":[{"content":"Read the README","status":"completed"},{"content":"Review project files","status":"in_progress"},{"content":"Share the summary","status":"pending"}]}""")),
            new ToolCompleted("preview-todos", "Updated 3 items.", false),
            new TurnProgress("Reviewing project files", 0.5),
            new TextDelta("The work remains listed in Chat details."),
        ],
        PreviewScenario.Notices =>
        [
            new BackendNotice("preview_notice", "Workspace files were indexed."),
            new BackendNotice("preview_notice", "The preview backend is using sample data."),
            new TextDelta("Review the notices in the chat transcript."),
        ],
        PreviewScenario.ContextFull =>
        [
            new ContextUsageReported(7850, 8192),
            new PlanLimitsReported(new PlanLimitWindow(92, DateTimeOffset.UtcNow.AddHours(1)), new PlanLimitWindow(81, DateTimeOffset.UtcNow.AddDays(3))),
            new TextDelta("This scenario puts the context and usage indicators close to their limits."),
        ],
        _ =>
        [
            new ReasoningDelta("Reviewing the workspace and available files."),
            new ToolStarted(new ToolCall("preview", "read_file", """{"path":"README.md"}""")),
            new ToolCompleted("preview", "The README describes the workspace.", false),
            new TextDelta("## Project status\n\n- [x] Read `README.md:3`\n- [ ] Run the build\n\n"),
            new TextDelta("```diff\n- Pending review\n+ Working tree ready\n```"),
            new TextDelta("\n\n```csharp\nvar result = \"Ready\";\n```"),
            new UsageReported(619, 214),
            new ContextUsageReported(833, 8192),
        ],
    };

    internal static byte[] PreviewImage(string name)
    {
        var uri = new Uri($"avares://Parley.Desktop/Assets/Brand/{name}");
        using var input = Avalonia.Platform.AssetLoader.Open(uri);
        using var bytes = new MemoryStream();
        input.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static string PreviewImageResult(string name)
    {
        var bytes = PreviewImage(name);
        var data = Convert.ToBase64String(bytes);
        var item = new { type = "image", mimeType = "image/png", data };
        return System.Text.Json.JsonSerializer.Serialize(new[] { item });
    }

    private static async Task ReviewAsync(PreviewScenario scenario, IAgentSink sink, CancellationToken token)
    {
        var call = scenario switch
        {
            PreviewScenario.Permission => new ToolCall("preview-permission", "edit", """{"path":"README.md","patch":"@@ -1 +1 @@\n-Pending review\n+Ready for review"}"""),
            PreviewScenario.Question => new ToolCall("preview-question", "AskUserQuestion", """
                {"questions":[
                  {"id":"layout","question":"Which layout should the example use?","options":[
                    {"label":"Compact","description":"Fit more work in the sidebar.","preview":"### Compact\nA single row per project."},
                    {"label":"Spacious","description":"Give each project more space."}]},
                  {"id":"details","question":"Which details should appear?","multiSelect":true,"options":[
                    {"label":"Files"},{"label":"Usage"},{"label":"Tasks"}]}
                ]}
                """),
            PreviewScenario.EnterPlan => new ToolCall("preview-enter-plan", "EnterPlanMode", """{"reason":"Compare the options before making UI changes."}"""),
            _ => new ToolCall("preview-plan", "ExitPlanMode", """{"plan":"## Review the workspace\n\n1. Read the README.\n2. Inspect the project files.\n3. Share a summary."}""") { IsPlanReview = true },
        };
        var started = scenario == PreviewScenario.Plan ? call with { ArgumentsJson = "{}" } : call;
        await sink.PublishAsync(new ToolStarted(started), token);
        var decision = await sink.RequestApprovalAsync(call, token);
        var outcome = decision.Allowed ? "The request was approved." : "The request was declined.";
        await sink.PublishAsync(new ToolCompleted(call.Id, outcome, false), token);
        await sink.PublishAsync(new TextDelta(outcome), token);
    }

    private async Task PreviewLeadAsync(TurnRequest request, SessionToolPolicy policy, IAgentSink sink, CancellationToken token)
    {
        var user = request.Prompt.Split("User request:\n").Last().Split("[Parley supplemental context]").First();
        if (user.Contains("directly", StringComparison.OrdinalIgnoreCase) || user.Contains("yourself", StringComparison.OrdinalIgnoreCase) ||
            request.Mode is PermissionMode.Plan or PermissionMode.DontAsk)
        {
            var reply = new TextDelta($"Handled directly by {kind} using {request.Mode} permissions.");
            await sink.PublishAsync(reply, token);
            return;
        }
        var plan = user.Contains("Improve composer layout", StringComparison.Ordinal)
            ? """
                {"tasks":[{"key":"layout","title":"Improve composer layout","brief":"Check composer layout in ComposerView.cs.","role":"Developer","readOnly":false,"files":["ComposerView.cs"],"dependsOn":[]},
                {"key":"width","title":"Resolve minimum supported width","brief":"Ask the user which width should be supported.","role":"Designer","readOnly":true,"files":["layout.md"],"dependsOn":[]},
                {"key":"tests","title":"Verify composer layout","brief":"Check the accepted layout.","role":"Tester","readOnly":true,"files":["ComposerView.cs"],"dependsOn":["layout","width"]}]}
                """
            : """
                {"tasks":[{"key":"inspect","title":"Inspect the sample project","brief":"Read the sample README and report its state.","role":"Researcher","readOnly":true,"files":["README.md"],"dependsOn":[]}]}
                """;
        var call = new ToolCall(Guid.NewGuid().ToString("D"), DesktopSessionTools.SubmitLeadPlan, plan);
        var accepted = await policy.DispatchAsync(call, (request.Mode, sink), token);
        var message = new TextDelta(accepted.IsError ? "Could not submit the plan." : "I delegated the requested tasks to the task ledger.");
        await sink.PublishAsync(message, token);
    }

    private static async Task PreviewDelegationAsync(SessionToolPolicy policy, (PermissionMode Mode, IAgentSink Sink) turn,
        CancellationToken token)
    {
        var reviewer = new ToolCall("preview-delegate-reviewer", DesktopSessionTools.DelegateTask,
            """{"role":"reviewer","prompt":"Inspect the fixture report"}""");
        var worker = new ToolCall("preview-delegate-worker", DesktopSessionTools.DelegateTask,
            """{"role":"worker","prompt":"Summarize the fixture output"}""");
        await policy.DispatchAsync(reviewer, turn, token);
        await policy.DispatchAsync(worker, turn, token);
        var message = new TextDelta("I prepared the fixture handoffs.");
        await turn.Sink.PublishAsync(message, token);
    }

    private static async Task PlayAsync(IReadOnlyList<BackendEvent> events, IAgentSink sink, CancellationToken token)
    {
        for (var index = 0; index < events.Count; index++)
        {
            await Task.Delay(120, token);
            await sink.PublishAsync(events[index], token);
        }
    }

    private static IEnumerable<BackendEvent> LongTurnEvents()
    {
        yield return new ToolStarted(new ToolCall("preview-long", "read_file", """{"path":"README.md"}"""));
        for (var i = 1; i <= 80; i++)
        {
            yield return new TurnProgress("Reviewing project files", i / 80d);
        }

        yield return new ToolCompleted("preview-long", "Workspace review complete.", false);
        yield return new TextDelta("The workspace review is complete.");
    }
}
