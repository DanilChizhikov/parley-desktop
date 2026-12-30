using Parley.Core;
using Parley.Core.Mcp;
using Parley.Core.Skills;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Configuration;

internal sealed class ProjectConfigurations(string global, ISecretStore secrets, IMcpTransportFactory transports)
{
    internal string GlobalFolder => global;

    internal Task<ProjectConfiguration> LoadAsync(string root, CancellationToken token) =>
        Task.Run(() => ReadAsync(root, token), token);

    private async Task<ProjectConfiguration> ReadAsync(string root, CancellationToken token)
    {
        WorkspacePaths.RequireTestProfile();
        var files = new ConfigurationFiles();
        var loader = new SkillCatalogLoader(files);
        var skillsPath = Path.Combine(global, "skills");
        var skillPaths = new SkillCatalogPaths(root, skillsPath);
        var skills = await loader.LoadAsync(skillPaths, token);
        WorkspacePaths.RequireTestProfile();
        var claudeSkills = ClaudeProjectSkills.Load(root);

        try
        {
            var snapshot = await McpConfigurationSnapshot.CaptureAsync(root, global, token);
            var mcp = await snapshot.LoadAsync([], token);
            return new ProjectConfiguration(skills, mcp, null) { McpSnapshot = snapshot, ClaudeSkills = claudeSkills };
        }
        catch (AgentBackendException error) when (error.Code == "mcp_configuration_invalid")
        {
            return new ProjectConfiguration(skills, null, error.Code) { ClaudeSkills = claudeSkills };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new ProjectConfiguration(skills, null, "mcp_configuration_invalid") { ClaudeSkills = claudeSkills };
        }
    }

    internal static bool AllowsMcp(PermissionMode mode) =>
        mode is PermissionMode.Manual or PermissionMode.AcceptEdits or PermissionMode.Auto or PermissionMode.BypassPermissions;

    internal Task<McpHub> ConnectAsync(
        McpConfiguration configuration,
        (string Cwd, PermissionMode Mode, IProgress<McpServerStatus> Status) scope,
        CancellationToken token)
    {
        WorkspacePaths.RequireTestProfile();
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
