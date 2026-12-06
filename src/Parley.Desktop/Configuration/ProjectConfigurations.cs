using Parley.Core;
using Parley.Core.Mcp;
using Parley.Core.Skills;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Configuration;

internal sealed class ProjectConfigurations(string global, ISecretStore secrets, IMcpTransportFactory transports)
{
    internal string GlobalFolder => global;

    internal Task<ProjectConfiguration> LoadAsync(string root, CancellationToken token) =>
        Task.Run(() => ReadAsync(root, token, []), token);

    internal Task<ProjectConfiguration> LoadAsync(string root, IReadOnlyList<string> disabled, CancellationToken token) =>
        Task.Run(() => ReadAsync(root, token, disabled), token);

    private async Task<ProjectConfiguration> ReadAsync(string root, CancellationToken token, IReadOnlyList<string> disabled)
    {
        var files = new ConfigurationFiles(disabled);
        var loader = new SkillCatalogLoader(files);
        var skillsPath = Path.Combine(global, "skills");
        var skillPaths = new SkillCatalogPaths(root, skillsPath);
        var skills = await loader.LoadAsync(skillPaths, token);

        var mcpPath = Path.Combine(global, "mcp.json");
        var mcpPaths = new McpConfigurationPaths(root, root) { GlobalConfiguration = mcpPath };
        try
        {
            var mcp = await McpConfiguration.LoadAsync(files, mcpPaths, token);
            return new ProjectConfiguration(skills, mcp, null);
        }
        catch (AgentBackendException error) when (error.Code == "mcp_configuration_invalid")
        {
            return new ProjectConfiguration(skills, null, error.Code);
        }
    }

    internal static bool AllowsMcp(PermissionMode mode) =>
        mode is PermissionMode.Manual or PermissionMode.AcceptEdits or PermissionMode.Auto or PermissionMode.BypassPermissions;

    internal Task<McpHub> ConnectAsync(
        McpConfiguration configuration,
        (string Cwd, PermissionMode Mode, IProgress<McpServerStatus> Status) scope,
        CancellationToken token)
    {
        var cwd = RegularPath.Check(scope.Cwd, directory: true);
        var activation = new McpActivation(cwd, secrets, transports)
        {
            Mode = scope.Mode,
            Status = scope.Status,
            EnvironmentVariableComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal
        };
        return McpHub.ActivateAsync(configuration, activation, token);
    }
}
