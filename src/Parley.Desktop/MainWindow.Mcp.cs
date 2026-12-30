using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Core.Mcp;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Panels;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Settings;
using Parley.Desktop.Shell;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private readonly McpLibraryReadState _mcpLibrary = new();
    private McpServerForm? _mcpForm;

    private void RenderMcp(ProjectChat chat, ChatOptions options)
    {
        var controls = ChatDetailsContent.Children;
        var import = UiText.Get("ImportMcp");
        AddDetailAction(IconGeometry.Download, import, () => RunAsync(async () =>
        {
            if (await ImportServersAsync(chat.Root))
            {
                await RefreshMcpConfigurationsAsync(chat.Root);
            }
        }), _mcpForm == null);
        AddDetailAction(IconGeometry.Add, UiText.Get("McpAddServer"), () => ShowMcpForm(chat, null));
        AddDetailAction(IconGeometry.Reload, UiText.Get("McpRefresh"), () => RunAsync(() => ReloadMcpAsync(chat)));
        AddDetailAction(IconGeometry.Settings, UiText.Get("ManageConfiguration"), () => OpenSettings(SettingsCategory.McpAndSkills));
        if (_mcpForm is not null)
        {
            controls.Add(_mcpForm);
        }

        var names = chat.Configuration.Servers;
        if (chat.Configuration.McpError is not null)
        {
            controls.Add(DetailCallout(UiText.Get("McpConfigurationInvalid"), "danger"));
        }

        if (names.Count == 0)
        {
            controls.Add(EmptyDetail(IconGeometry.Plug, UiText.Get("McpEmpty")));
            return;
        }

        controls.Add(SectionHeader(UiText.Get("McpServersInChat"), AllSwitch(chat, names,
            (options.DisabledServers, servers => chat.Session.Options with { DisabledServers = servers }))));
        var library = McpServerDocument.Names(_mcpLibrary.Value);
        var shown = 0;
        for (var index = 0; index < names.Count; index++)
        {
            var name = names[index];
            if (!MatchesDetailsFilter(name) && !MatchesDetailsFilter(McpServerDocument.Detail(_mcpLibrary.Value, name)))
            {
                continue;
            }

            shown++;
            var editable = library.Contains(name, StringComparer.Ordinal);
            controls.Add(McpRow(chat, (name, editable), options));
        }

        if (shown == 0)
        {
            controls.Add(DetailLabel(UiText.Get("NoMatches"), "muted"));
        }

        controls.Add(DetailLabel(UiText.Get("McpRestartHint"), "caption"));
    }

    private Control McpRow(ProjectChat chat, (string Name, bool Editable) server, ChatOptions options)
    {
        var name = server.Name;
        var enabled = !options.DisabledServers.Contains(name, StringComparer.Ordinal);
        var status = chat.McpStatuses.GetValueOrDefault(name);
        var toggle = DetailSwitch(enabled, chat.IsWritable);
        toggle.IsCheckedChanged += (_, _) => RunAsync(() =>
        {
            var updated = ToggleName(chat.Session.Options.DisabledServers, name, toggle.IsChecked != true);
            return UpdateOptionsAsync(chat, chat.Session.Options with { DisabledServers = updated });
        });
        var title = new TextBlock { Text = name, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
        var detail = DetailLabel(McpServerDocument.Detail(_mcpLibrary.Value, name), "path");
        detail.TextWrapping = TextWrapping.NoWrap;
        detail.TextTrimming = TextTrimming.CharacterEllipsis;
        detail.IsVisible = detail.Text?.Length > 0;
        var (statusText, tone) = McpStatusText(enabled, status);
        var dot = new Border();
        dot.Classes.Add("status-dot");
        dot.Classes.Add(tone);
        var state = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6,
            Children = { dot, Typography.Text(statusText, tone == "danger" ? "small danger" : "small muted") }
        };
        var text = new StackPanel { Spacing = 2, Children = { title, detail, state } };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        if (server.Editable)
        {
            var edit = LineIcon.CompactButton(IconGeometry.Pencil, UiText.Get("Edit"));
            edit.Click += (_, _) => ShowMcpForm(chat, name);
            var delete = LineIcon.CompactButton(IconGeometry.Trash, UiText.Get("Delete"));
            delete.Classes.Add("danger");
            delete.Click += (_, _) => RunAsync(() => DeleteMcpServerAsync(chat, name));
            actions.Children.Add(edit);
            actions.Children.Add(delete);
        }

        return DetailRow(toggle, text, actions);
    }

    private static (string Text, string Tone) McpStatusText(bool enabled, McpServerStatus? status)
    {
        if (!enabled)
        {
            return (UiText.Get("McpOffInChat"), "muted");
        }

        return status?.State switch
        {
            McpServerState.Ready => (UiText.Get("McpConnected"), "success"),
            McpServerState.Connecting => (UiText.Get("McpStarting"), "info"),
            McpServerState.Failed when status.Code?.Contains("auth", StringComparison.OrdinalIgnoreCase) == true =>
                (UiText.Get("McpNeedsSignIn"), "warning"),
            McpServerState.Failed => (UiText.Get("McpFailed"), "danger"),
            _ => (UiText.Get("McpStartsNextMessage"), "muted"),
        };
    }

    private void ShowMcpForm(ProjectChat chat, string? name)
    {
        var draft = name is null ? null : McpServerDocument.Read(_mcpLibrary.Value, name);
        if (name is not null && draft is null)
        {
            return;
        }

        if (draft is not null)
        {
            var disabled = _workspace.DefaultChatOptions.DisabledServers.Contains(draft.Name, StringComparer.Ordinal);
            draft = draft with { EnableInNewChats = !disabled };
        }

        var others = chat.Configuration.Servers.ToArray();
        var form = new McpServerForm(draft, others);
        form.Cancelled += () =>
        {
            _mcpForm = null;
            RenderChatDetails(Chat, force: true);
        };
        form.Saved += saved => RunAsync(() => SaveMcpServerAsync(chat, (form.Previous, saved)));
        _mcpForm = form;
        RenderChatDetails(chat, force: true);
        ChatDetailsScroll.Offset = default;
        Motion.EnterFromAbove(form);
    }

    private async Task SaveMcpServerAsync(ProjectChat chat, (string? Previous, McpServerDraft Draft) change)
    {
        var library = new ConfigurationLibrary(_configurations.GlobalFolder, _locks);
        var current = await library.ReadServersAsync(_lifetime.Token);
        var variables = new List<McpVariable>();
        var draft = change.Draft;
        for (var index = 0; index < draft.Variables.Count; index++)
        {
            var variable = draft.Variables[index];
            if (variable.Secret && variable.Value.Length > 0)
            {
                var key = "mcp/" + Guid.NewGuid().ToString("N");
                await _secrets.SetAsync(key, variable.Value, _lifetime.Token);
                variable = variable with { Value = string.Empty, SecretReference = key };
            }

            variables.Add(variable);
        }

        var stored = draft with { Variables = variables };
        var updated = McpServerDocument.Write(current, (change.Previous, stored));
        library.SaveServers(updated);
        _mcpLibrary.Set(updated);
        _workspace = await _store.UpdateAsync(state =>
        {
            var disabled = state.DefaultChatOptions.DisabledServers.Where(name => name != stored.Name && name != change.Previous);
            var servers = stored.EnableInNewChats ? disabled.ToArray() : disabled.Append(stored.Name).ToArray();
            return state with { DefaultChatOptions = state.DefaultChatOptions with { DisabledServers = servers } };
        }, _lifetime.Token);
        _mcpForm = null;
        await RefreshMcpConfigurationsAsync(chat.Root);
        var toast = new Toast(ToastLevel.Success, UiText.Format("McpSaved", stored.Name));
        ShowToast(toast);
    }

    private async Task DeleteMcpServerAsync(ProjectChat chat, string name)
    {
        var title = UiText.Get("McpDeleteTitle");
        var message = UiText.Format("McpDeleteConfirmation", name);
        if (await ChoiceDialog.ShowDangerAsync(this, (title, message), UiText.Get("Delete"), UiText.Get("CancelAction")) != 0)
        {
            return;
        }

        var library = new ConfigurationLibrary(_configurations.GlobalFolder, _locks);
        var current = await library.ReadServersAsync(_lifetime.Token);
        var secrets = McpServerDocument.SecretReferences(current, name);
        var updated = McpServerDocument.Remove(current, name);
        library.SaveServers(updated);
        _mcpLibrary.Set(updated);
        for (var index = 0; index < secrets.Count; index++)
        {
            await _secrets.DeleteAsync(secrets[index], _lifetime.Token);
        }

        await RefreshMcpConfigurationsAsync(chat.Root);
    }

    private async Task ReloadMcpAsync(ProjectChat chat)
    {
        InvalidateMcpLibrary();
        await LoadMcpLibraryAsync();
        await RefreshMcpConfigurationsAsync(chat.Root);
    }

    private void InvalidateMcpLibrary()
    {
        _mcpLibrary.Invalidate();
        RenderLoadedMcpLibrary();
    }

    private void EnsureMcpLibraryLoaded()
    {
        if (_mcpLibrary.Value is null && !_mcpLibrary.IsLoading && !_closing)
        {
            _ = LoadMcpLibraryAsync();
        }
    }

    private Task LoadMcpLibraryAsync() => _mcpLibrary.LoadAsync(ReadMcpLibraryAsync, RenderLoadedMcpLibrary, _lifetime.Token);

    private async Task<string> ReadMcpLibraryAsync()
    {
        try
        {
            var library = new ConfigurationLibrary(_configurations.GlobalFolder, _locks);
            return await library.ReadServersAsync(_lifetime.Token);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    private void RenderLoadedMcpLibrary()
    {
        if (!_closing && SidePanel.IsEffectivelyVisible && DetailsTabs.Selected == ChatDetailsSection.Mcp)
        {
            RenderChatDetails(Chat, force: true);
        }
    }
}
