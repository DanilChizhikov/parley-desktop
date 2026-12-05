using Parley.Core;
using Parley.Core.Claude;
using Parley.Core.Codex;
using Parley.Core.OpenAi;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed class BackendFactory(IProcessRunner processes, HttpClient http, ISecretStore? secrets)
{
    internal IAgentBackend Create(BackendProfile profile)
    {
        return profile.Kind switch
        {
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

    private ClaudeCodeBackend CreateClaude(BackendProfile profile)
    {
        var executable = CliLocator.Find(profile.Executable, "claude");
        var options = new ClaudeOptions(executable);
        return new ClaudeCodeBackend(processes, options);
    }

    private CodexBackend CreateCodex(BackendProfile profile)
    {
        var executable = CliLocator.Find(profile.Executable, "codex");
        var options = new CodexOptions(executable) { UseNativeToolPolicy = true };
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

        var options = new OpenAiCompatibleOptions(endpoint, profile.Model) { SecretReference = profile.SecretReference };
        return new OpenAiCompatibleBackend(options, http, secrets);
    }
}
