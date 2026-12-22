using Avalonia.Controls;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Shell;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private const int PresetNameLength = 80;

    private (ProjectChat? Chat, IReadOnlyDictionary<string, ChatOptions> Presets, string? Applied, string? Default, bool Writable)? _presetMenuState;

    private void RenderPresetLabel(ProjectChat? chat)
    {
        var applied = chat is null ? null : PresetMatching(chat.Session.Options);
        PresetQuickLabel.Text = applied ?? UiText.Get("PresetShort");
        PresetQuickButton.IsEnabled = chat is not null && !_busyVisible;
        var state = (chat, _workspace.ChatPresets, applied, _workspace.DefaultPreset, chat?.IsWritable == true);
        if (_presetMenuState != state && PresetQuickButton.Flyout is MenuFlyout menu)
        {
            _presetMenuState = state;
            RenderPresetMenu(menu, chat, applied);
        }
    }

    private void RenderPresetMenu(MenuFlyout menu, ProjectChat? chat, string? applied)
    {
        menu.Items.Clear();
        if (chat is null)
        {
            return;
        }

        var names = _workspace.ChatPresets.Keys.Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
        if (names.Length == 0)
        {
            menu.Items.Add(new MenuItem { Header = UiText.Get("NoPresets"), IsEnabled = false });
        }

        for (var index = 0; index < names.Length; index++)
        {
            var name = names[index];
            var apply = new MenuItem { Header = name, IsEnabled = chat.IsWritable };
            if (name == applied)
            {
                apply.Icon = MenuIcon(IconGeometry.Check);
            }

            apply.Click += (_, _) => RunAsync(() => ApplyPresetAsync(chat, name));
            menu.Items.Add(apply);
        }

        if (names.Length > 0)
        {
            menu.Items.Add(new Separator());
            AddPresetActions(menu, chat, names);
        }

        menu.Items.Add(new Separator());
        var save = new MenuItem { Header = UiText.Get("AddPreset"), Icon = MenuIcon(IconGeometry.Save) };
        save.Click += (_, _) => RunAsync(() => SavePresetAsync(chat));
        menu.Items.Add(save);
    }

    private void AddPresetActions(MenuFlyout menu, ProjectChat chat, string[] names)
    {

        var update = PresetSubmenu("UpdatePresetFromChat", names, name => RunAsync(() => UpdatePresetAsync(chat, name)));
        update.Icon = MenuIcon(IconGeometry.RotateCcw);
        var defaults = new MenuItem { Header = UiText.Get("DefaultForNewChats"), Icon = MenuIcon(IconGeometry.Pin) };
        var none = new MenuItem { Header = UiText.Get("PresetNone") };
        if (_workspace.DefaultPreset is null)
        {
            none.Icon = MenuIcon(IconGeometry.Check);
        }

        none.Click += (_, _) => RunAsync(() => SetDefaultPresetAsync(null));
        defaults.Items.Add(none);
        for (var index = 0; index < names.Length; index++)
        {
            var name = names[index];
            var item = new MenuItem { Header = name };
            if (_workspace.DefaultPreset == name)
            {
                item.Icon = MenuIcon(IconGeometry.Check);
            }

            item.Click += (_, _) => RunAsync(() => SetDefaultPresetAsync(name));
            defaults.Items.Add(item);
        }

        var rename = PresetSubmenu("RenamePreset", names, name => RunAsync(() => RenamePresetAsync(name)));
        rename.Icon = MenuIcon(IconGeometry.Pencil);
        var delete = PresetSubmenu("DeletePreset", names, name => RunAsync(() => DeletePresetAsync(name)));
        delete.Icon = MenuIcon(IconGeometry.Trash);
        delete.Classes.Add("danger");
        menu.Items.Add(update);
        menu.Items.Add(defaults);
        menu.Items.Add(rename);
        menu.Items.Add(delete);
    }

    private static MenuItem PresetSubmenu(string resource, IReadOnlyList<string> names, Action<string> action)
    {
        var submenu = new MenuItem { Header = UiText.Get(resource) };
        for (var index = 0; index < names.Count; index++)
        {
            var name = names[index];
            var item = new MenuItem { Header = name };
            item.Click += (_, _) => action(name);
            submenu.Items.Add(item);
        }

        return submenu;
    }

    private async Task ApplyPresetAsync(ProjectChat chat, string name)
    {
        if (!_workspace.ChatPresets.TryGetValue(name, out var preset))
        {
            return;
        }

        var pending = AutoSkillQueue.FromOptions(preset);
        await UpdateOptionsAsync(chat, preset, pending);
        var toast = new Toast(ToastLevel.Success, UiText.Format("PresetApplied", name));
        ShowToast(toast);
    }

    private async Task SavePresetAsync(ProjectChat chat)
    {
        var title = UiText.Get("SaveChatAsPreset");
        var name = await PresetNameDialog.ShowAsync(this, (title, null), candidate => ValidatePresetName(candidate, null));
        if (name is null)
        {
            return;
        }

        var options = chat.Session.Options;
        await SavePresetsAsync(state =>
        {
            var presets = new Dictionary<string, ChatOptions>(state.ChatPresets) { [name] = options };
            return state with { ChatPresets = presets };
        });
    }

    private async Task UpdatePresetAsync(ProjectChat chat, string name)
    {
        var title = UiText.Get("UpdatePresetFromChat");
        var message = UiText.Format("UpdatePresetConfirmation", name);
        var choice = await ChoiceDialog.ShowAsync(this, (title, message), UiText.Get("UpdatePreset"), UiText.Get("CancelAction"));
        if (choice != 0)
        {
            return;
        }

        var options = chat.Session.Options;
        await SavePresetsAsync(state =>
        {
            var presets = new Dictionary<string, ChatOptions>(state.ChatPresets) { [name] = options };
            return state with { ChatPresets = presets };
        });
    }

    private Task SetDefaultPresetAsync(string? name) => SavePresetsAsync(state => state with { DefaultPreset = name });

    private async Task RenamePresetAsync(string name)
    {
        var title = UiText.Get("RenamePreset");
        var updated = await PresetNameDialog.ShowAsync(this, (title, name), candidate => ValidatePresetName(candidate, name));
        if (updated is null || updated == name)
        {
            return;
        }

        await SavePresetsAsync(state =>
        {
            var presets = new Dictionary<string, ChatOptions>(state.ChatPresets);
            if (!presets.Remove(name, out var preset))
            {
                return state;
            }

            presets.Add(updated, preset);
            return state with { ChatPresets = presets, DefaultPreset = state.DefaultPreset == name ? updated : state.DefaultPreset };
        });
    }

    private async Task DeletePresetAsync(string name)
    {
        var title = UiText.Get("DeletePreset");
        var message = UiText.Format("DeletePresetConfirmation", name);
        var choice = await ChoiceDialog.ShowDangerAsync(this, (title, message), UiText.Get("DeletePreset"), UiText.Get("CancelAction"));
        if (choice != 0)
        {
            return;
        }

        await SavePresetsAsync(state =>
        {
            var presets = new Dictionary<string, ChatOptions>(state.ChatPresets);
            presets.Remove(name);
            return state with { ChatPresets = presets, DefaultPreset = state.DefaultPreset == name ? null : state.DefaultPreset };
        });
    }

    private string? ValidatePresetName(string name, string? current)
    {
        if (name.Length is 0 or > PresetNameLength)
        {
            return "PresetNameRequired";
        }

        return name != current && _workspace.ChatPresets.ContainsKey(name) ? "PresetNameInUse" : null;
    }

    private async Task SavePresetsAsync(Func<WorkspaceState, WorkspaceState> change)
    {
        _workspace = await _store.UpdateAsync(change, _lifetime.Token);
        RenderPresetLabel(Chat);
    }

    private string? PresetMatching(ChatOptions options) =>
        _workspace.ChatPresets.FirstOrDefault(preset => options.Matches(preset.Value)).Key;
}
