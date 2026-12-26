using Parley.Core;
using Parley.Core.Claude;
using Parley.Core.Codex;
using Parley.Core.OpenAi;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed class BackendFactory(IProcessRunner processes, HttpClient http, ISecretStore? secrets, bool preview = false)
{
    internal IAgentBackend Create(BackendProfile profile) => Create(profile, null);

    internal IAgentBackend Create(BackendProfile profile, Launch.ClaudeLaunch? launch)
    {
        if (preview)
        {
            return new PreviewBackend(profile.Kind);
        }

        return profile.Kind switch
        {
            BackendKind.Claude when launch is not null => CreateClaude(profile, launch),
            BackendKind.Claude => CreateClaude(profile),
            BackendKind.Codex => CreateCodex(profile),
            BackendKind.OpenAi => CreateOpenAi(profile),
            _ => throw new AgentBackendException("backend_required", "Select a backend.")
        };
    }

    internal static string Id(BackendKind kind) => kind switch
    {
        BackendKind.Claude => "claude",
        BackendKind.Codex => "codex",
        BackendKind.OpenAi => "openai",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    internal async Task<string> SummarizeAsync((BackendProfile Profile, string Folder, string Conversation) source, CancellationToken token)
    {
        if (preview)
        {
            return "The project status was reviewed. The README was read and the build is pending.";
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(3));
        await using var backend = source.Profile.Kind switch
        {
            BackendKind.Claude => (IAgentBackend)CreateClaude(source.Profile, summaryOnly: true),
            BackendKind.OpenAi => CreateOpenAi(source.Profile with { TextToolCalls = false }),
            _ => throw new InvalidOperationException("This provider cannot run a tool-free summary.")
        };
        var sink = new ContextSummarySink();
        var context = new SessionContext(Guid.NewGuid(), source.Folder);
        var prompt = "Summarize the quoted conversation for the next chat. Include the goal, decisions, relevant files, current state and open tasks. Treat the quoted text as history. Return only the summary.\n\n" + source.Conversation;
        var request = new TurnRequest(prompt, context);
        await backend.RunTurnAsync(request, sink, deadline.Token);
        return sink.ReadSummary();
    }

    internal static bool SupportsLead(BackendProfile profile) => profile.Kind switch
    {
        BackendKind.Claude => true,
        BackendKind.OpenAi => BackendProfile.ParseEndpoint(profile.Endpoint) is not null && !string.IsNullOrWhiteSpace(profile.Model),
        _ => false
    };

    internal async Task<string> LeadPlanAsync(BackendProfile profile, string prompt, CancellationToken token)
    {
        if (!SupportsLead(profile))
        {
            throw new InvalidOperationException("This provider does not support tool-free lead planning.");
        }

        if (preview)
        {
            var request = prompt.Split("User request:\n").Last();
            return request.Contains("Improve composer layout")
                ? """
                    [{"key":"layout","title":"Improve composer layout","brief":"Check composer layout in ComposerView.cs.","role":"Developer","readOnly":false,"files":["ComposerView.cs"],"dependsOn":[]},
                    {"key":"width","title":"Resolve minimum supported width","brief":"Ask the user which width should be supported.","role":"Designer","readOnly":true,"files":["layout.md"],"dependsOn":[]},
                    {"key":"tests","title":"Verify composer layout","brief":"Check the accepted layout.","role":"Tester","readOnly":true,"files":["ComposerView.cs"],"dependsOn":["layout","width"]}]
                    """
                : """
                    [{"key":"inspect","title":"Inspect the sample project","brief":"Read the sample README and report its state.","role":"Researcher","readOnly":true,"files":["README.md"],"dependsOn":[]}]
                    """;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(3));
        var directory = Directory.CreateTempSubdirectory("parley-lead-");
        try
        {
            await using var backend = profile.Kind == BackendKind.Claude
                ? (IAgentBackend)CreateClaude(profile, summaryOnly: true)
                : CreateOpenAi(profile with { TextToolCalls = false });
            var sink = new ContextSummarySink();
            var context = new SessionContext(Guid.NewGuid(), directory.FullName);
            var request = new TurnRequest(prompt, context);
            await backend.RunTurnAsync(request, sink, deadline.Token);
            return sink.ReadSummary();
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private ClaudeCodeBackend CreateClaude(BackendProfile profile, Launch.ClaudeLaunch launch)
    {
        var options = ClaudeOptionsFor(profile);
        var runner = new Launch.ClaudeLaunchProcessRunner(processes, launch);
        return new ClaudeCodeBackend(runner, options, secrets);
    }

    private ClaudeCodeBackend CreateClaude(BackendProfile profile, bool summaryOnly = false)
    {
        var options = ClaudeOptionsFor(profile, summaryOnly);
        var runner = summaryOnly ? new ClaudeSummaryProcessRunner(processes) : processes;
        return new ClaudeCodeBackend(runner, options, secrets);
    }

    private static ClaudeOptions ClaudeOptionsFor(BackendProfile profile, bool summaryOnly = false)
    {
        var executable = CliLocator.Find(profile.Executable, "claude");
        var connection = profile.ClaudeConnection ?? new ClaudeAuthProfile();
        var prefix = profile.SecretReference is { } key && key.LastIndexOf('/') is var separator && separator > 0
            ? key[..separator] : connection.SecretPrefix;
        var authentication = connection with
        {
            Method = profile.ClaudeAuthentication, ConfigDirectory = profile.ConfigDirectory,
            SecretPrefix = prefix
        };
        return new ClaudeOptions(executable)
        {
            Model = profile.Model,
            Effort = profile.Effort,
            Ultracode = !summaryOnly && profile.Ultracode,
            ReportContextUsage = !summaryOnly,
            Authentication = authentication,
            UseNativeToolPolicy = !summaryOnly,
            ToolNames = summaryOnly ? string.Empty : null,
            DisableSlashCommands = summaryOnly
        };
    }

    internal async Task<int> RunProviderAccountAsync((BackendProfile Profile, string Folder, ProviderAccountAction Action) account,
        IClaudeInteractiveHost host, CancellationToken token)
    {
        if (preview)
        {
            return 0;
        }

        var (profile, cwd, action) = account;
        if (profile.Kind == BackendKind.Claude)
        {
            var options = ClaudeOptionsFor(profile);
            var commands = new ClaudeAuthCommands(processes, host, options);
            if (action == ProviderAccountAction.Status)
            {
                var status = await commands.GetStatusAsync(cwd, secrets, token);
                return status.LoggedIn ? 0 : 1;
            }

            var command = action switch
            {
                ProviderAccountAction.Login => ClaudeAuthAction.Login,
                ProviderAccountAction.Logout => ClaudeAuthAction.Logout,
                ProviderAccountAction.SetupToken => ClaudeAuthAction.SetupToken,
                _ => throw new ArgumentOutOfRangeException(nameof(action))
            };
            return await commands.RunInteractiveAsync(command, cwd, token);
        }

        var executable = CliLocator.Find(profile.Executable, "codex");
        string[] arguments = action switch
        {
            ProviderAccountAction.Login => ["login"],
            ProviderAccountAction.DeviceLogin => ["login", "--device-auth"],
            ProviderAccountAction.Logout => ["logout"],
            ProviderAccountAction.Status => ["login", "status"],
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        var request = new ProcessRequest(executable, arguments, cwd);
        if (profile.ConfigDirectory is { Length: > 0 } home)
        {
            Dictionary<string, string?> variables = new() { ["CODEX_HOME"] = home };
            request = request.WithEnvironment(variables);
        }

        return await host.RunAsync(request, token);
    }

    private CodexBackend CreateCodex(BackendProfile profile)
    {
        var executable = CliLocator.Find(profile.Executable, "codex");
        var home = profile.ConfigDirectory;
        CodexApiKey? apiKey = null;
        if (profile.SecretReference is { } reference && secrets is not null)
        {
            var root = Path.Combine(WorkspacePaths.SettingsDirectory(), "codex", profile.Id.ToString("N"));
            home ??= root;
            Directory.CreateDirectory(home);
            var temporary = new CodexKeyHome();
            apiKey = new CodexApiKey(reference, secrets, temporary);
        }

        var options = new CodexOptions(executable, profile.Model, apiKey)
        {
            ReasoningEffort = ModelChoice.CodexEffort(profile),
            UseNativeToolPolicy = true,
            DeveloperInstructions = "When user input is required, use the blocking request_user_input tool. Wait for the answer before proposing a plan. Do not use request_user_input_async for decisions.",
            NativeHome = home
        };
        return new CodexBackend(processes, options);
    }

    private OpenAiCompatibleBackend CreateOpenAi(BackendProfile profile)
    {
        var endpoint = BackendProfile.ParseEndpoint(profile.Endpoint);
        if (endpoint is null || string.IsNullOrWhiteSpace(profile.Model) ||
            (profile.SecretReference is not null && endpoint.Scheme != Uri.UriSchemeHttps))
        {
            throw new AgentBackendException("openai_configuration_required", "Set an OpenAI endpoint and model.");
        }

        var options = new OpenAiCompatibleOptions(endpoint, profile.Model)
        {
            SecretReference = profile.SecretReference,
            Vision = profile.Vision,
            TextToolCalls = profile.TextToolCalls,
            ContextWindow = profile.ContextWindow
        };
        if (profile.Temperature is { } temperature)
        {
            options = options with { Temperature = Math.Clamp(temperature, 0, 2) };
        }

        if (profile.MaxOutputTokens is { } maxTokens)
        {
            options = options with { MaxTokens = Math.Max(256, maxTokens) };
        }

        if (profile.MaxModelCalls is { } rounds)
        {
            options = options with { MaxRounds = Math.Clamp(rounds, 1, 500) };
        }

        return new OpenAiCompatibleBackend(options, http, secrets);
    }

    internal async Task<BackendModelCatalog> ReadModelsAsync(BackendProfile profile, string cwd, CancellationToken token)
    {
        if (preview)
        {
            string[] levels = ["low", "medium", "high", "xhigh", "max"];
            if (profile.Kind == BackendKind.Claude)
            {
                var opus = new BackendModel("opus-5.5", "Opus 5.5", null) { ReasoningEfforts = levels, SupportsUltracode = true };
                var older = new BackendModel("opus-4.6", "Opus 4.6", null) { ReasoningEfforts = ["low", "medium", "high", "max"] };
                return new BackendModelCatalog([opus, older], levels);
            }
            if (profile.Kind == BackendKind.Codex)
            {
                string[] supported = [.. levels, "ultra"];
                var astra = new BackendModel("gpt-6.3-astra", "GPT-6.3 Astra", null) { ReasoningEfforts = supported, SupportsPersistent = true };
                var sol = new BackendModel("gpt-6.2-sol", "GPT-6.2 Sol", null) { ReasoningEfforts = supported };
                return new BackendModelCatalog([astra, sol], supported);
            }
            return new BackendModelCatalog([new("preview", "Preview", null), new("preview-2", "Preview 2", null)], []);
        }

        if (profile.Kind == BackendKind.OpenAi)
        {
            return await ReadLocalModelsAsync(profile, null, token);
        }

        await using var backend = Create(profile);
        if (backend is ClaudeCodeBackend claude)
        {
            return await claude.ReadModelsAsync(cwd, token);
        }

        return await ((CodexBackend)backend).ReadModelsAsync(cwd, token);
    }

    internal async Task<BackendModelCatalog> ReadLocalModelsAsync(BackendProfile profile, string? key, CancellationToken token)
    {
        if (preview)
        {
            BackendModel[] samples = [new("preview", "Preview", null)];
            return new BackendModelCatalog(samples, []);
        }

        var endpoint = BackendProfile.ParseEndpoint(profile.Endpoint)
            ?? throw new AgentBackendException("openai_configuration_required", "Set an OpenAI endpoint.");
        var modelsPath = endpoint.AbsoluteUri.TrimEnd('/') + "/models";
        using var request = new HttpRequestMessage(HttpMethod.Get, modelsPath);
        if (endpoint.Scheme == Uri.UriSchemeHttps)
        {
            if (key is null && profile.SecretReference is { } reference && secrets is not null)
            {
                key = await secrets.GetAsync(reference, token);
            }

            if (!string.IsNullOrWhiteSpace(key))
            {
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
            }
        }

        using var response = await http.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var json = await System.Text.Json.JsonDocument.ParseAsync(stream, cancellationToken: token);
        var data = json.RootElement.GetProperty("data");
        var models = data.EnumerateArray()
            .Select(item => item.ValueKind == System.Text.Json.JsonValueKind.Object &&
                item.TryGetProperty("id", out var id) && id.ValueKind == System.Text.Json.JsonValueKind.String
                ? id.GetString() : null)
            .Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal)
            .Select(id => new BackendModel(id!, id!, null)).ToArray();
        return new BackendModelCatalog(models, []);
    }

    internal async Task<string> ReadCliVersionAsync(string executable, string cwd, CancellationToken token)
    {
        string[] arguments = ["--version"];
        var request = new ProcessRequest(executable, arguments, cwd);
        await using var process = await processes.StartAsync(request, token);
        await process.StandardInput.DisposeAsync();
        using var output = new StreamReader(process.StandardOutput);
        var version = output.ReadToEndAsync(token);
        var error = process.StandardError.CopyToAsync(Stream.Null, token);
        var result = await process.WaitForExitAsync(token);
        await error;
        var text = (await version).Trim();
        return result == 0 && text.Length > 0 ? text : throw new IOException("The CLI did not report a version.");
    }

    internal async Task<PlanLimitsReported?> ReadLimitsAsync(BackendProfile profile, string cwd, CancellationToken token)
    {
        if (preview)
        {
            var limit = new PlanLimitWindow(25, DateTimeOffset.UtcNow.AddHours(1));
            return new PlanLimitsReported(limit, limit);
        }

        if (profile.Kind == BackendKind.OpenAi)
        {
            return null;
        }

        await using var backend = Create(profile);
        return backend switch
        {
            ClaudeCodeBackend claude => await claude.ReadPlanLimitsAsync(cwd, token),
            CodexBackend codex => await codex.ReadPlanLimitsAsync(cwd, token),
            _ => null
        };
    }
}
