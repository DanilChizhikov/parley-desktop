using Parley.Desktop.Configuration;
using Parley.Desktop.Properties;
using Parley.Desktop.Shell;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private async Task<bool> ImportServersAsync(string? root)
    {
        var token = _lifetime.Token;
        var global = new ConfigurationLibrary(_configurations.GlobalFolder, _locks);
        var local = root == null ? null : new ConfigurationLibrary(Path.Combine(root, ".parley"), _locks);
        var saved = false;
        try
        {
            var shared = await global.ReadServersAsync(token);
            var project = local == null ? string.Empty : await local.ReadServersAsync(token);
            var snapshots = (shared, project);
            var dialog = new McpImportDialog(root, _configurations.GlobalFolder, snapshots);
            if (await dialog.ShowDialog(this) is not { } request)
            {
                return false;
            }

            var target = request.Project ? local! : global;
            var importer = new McpImporter(target, _secrets);
            await importer.SaveAsync(request.Snapshot, request.Servers, token);
            saved = true;
            InvalidateMcpLibrary();
            var names = request.Servers.Select(server => server.Name).ToArray();
            var scope = request.Project ? root : null;
            _workspace = await _store.UpdateAsync(state => DisableImportedServers(state, scope, names), token);
            var chats = _chats.Values.ToArray();
            for (var index = 0; index < chats.Length; index++)
            {
                var chat = chats[index];
                if (scope != null && !WorkspacePaths.Equal(chat.Root, scope))
                {
                    continue;
                }

                var options = DisableServers(chat.Session.Options, names);
                chat.SetOptions(options);
            }

            await LoadMcpLibraryAsync();
            var title = names.Length == 1 ? UiText.Get("ImportSuccessOne") : UiText.Format("ImportSuccess", names.Length);
            var toast = new Toast(ToastLevel.Success, title) { Message = UiText.Get("ImportDone") };
            ShowToast(toast);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            var key = saved ? "ImportSettingsFailed" : error switch
            {
                AggregateException => "ImportCleanup",
                McpSnapshotChangedException => "ImportStale",
                _ => "ImportFailed"
            };
            ShowImportError(key);
        }

        return saved;
    }

    private static WorkspaceState DisableImportedServers(WorkspaceState state, string? root, string[] names)
    {
        var projects = state.Projects.ToArray();
        for (var index = 0; index < projects.Length; index++)
        {
            var project = projects[index];
            if (root != null && !WorkspacePaths.Equal(root, project.Root))
            {
                continue;
            }

            var sessions = project.Sessions.Select(session => session with
            {
                Options = DisableServers(session.Options, names)
            }).ToArray();
            var disabled = root == null ? project.DisabledProjectServers
                : project.DisabledProjectServers.Union(names, StringComparer.Ordinal).ToArray();
            projects[index] = project with { Sessions = sessions, DisabledProjectServers = disabled };
        }

        var defaults = root == null ? DisableServers(state.DefaultChatOptions, names) : state.DefaultChatOptions;
        return state with { Projects = projects, DefaultChatOptions = defaults };
    }

    private static ChatOptions DisableServers(ChatOptions options, string[] names)
    {
        var disabled = options.DisabledServers.Union(names, StringComparer.Ordinal).ToArray();
        return options with { DisabledServers = disabled };
    }

    private void ShowImportError(string key)
    {
        var message = UiText.Get(key);
        var toast = new Toast(ToastLevel.Error, message);
        ShowToast(toast);
    }
}
