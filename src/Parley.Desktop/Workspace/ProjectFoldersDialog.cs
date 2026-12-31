using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Parley.Desktop.Appearance;
using Parley.Desktop.Shell;

namespace Parley.Desktop.Workspace;

internal sealed class ProjectFoldersDialog : DialogView<(string Name, ProjectFolder[] Folders)?>
{
    private readonly Window _owner;
    private readonly TextBox _name = new() { PlaceholderText = "Project name", MaxLength = 100 };
    private readonly StackPanel _rows = new() { Spacing = 8 };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly Button _save = new();
    private ProjectFolder[] _folders;

    internal ProjectFoldersDialog(Window owner, WorkspaceProject? project)
    {
        _owner = owner;
        Title = project is null ? "New multi-folder project" : "Manage folders";
        _name.Text = project?.Name;
        _folders = project?.Folders.ToArray() ?? [];
        _error.Classes.Add("danger");
        var add = new Button { Content = "Add folder…" };
        add.Click += async (_, _) => await PickAsync(null);
        var body = new StackPanel { Spacing = 12, Children = { _name, _rows, add, _error } };
        _save.Content = project is null ? "Create project" : "Save changes";
        _save.Classes.Add("primary");
        _save.Click += (_, _) => Close((_name.Text!.Trim(), _folders));
        _name.TextChanged += (_, _) => UpdateSave();
        var cancel = new Button { Content = "Cancel" };
        cancel.Click += (_, _) => Close();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8, Children = { cancel, _save } };
        const string hint = "Chats share these folders and their AGENTS.md and CLAUDE.md instructions. Removing a folder keeps its files on disk.";
        var header = (IconGeometry.FolderOpen, hint, "info");
        SetLayout(body, actions, header);
        Refresh();
    }

    private void UpdateSave() => _save.IsEnabled = !string.IsNullOrWhiteSpace(_name.Text) && _folders.Length > 0;

    private async Task PickAsync(ProjectFolder? replaced)
    {
        try
        {
            var options = new FolderPickerOpenOptions { Title = "Choose project folders", AllowMultiple = replaced is null };
            var selected = await _owner.StorageProvider.OpenFolderPickerAsync(options);
            if (selected.Count == 0)
                return;
            var updated = _folders.Where(folder => folder != replaced).ToArray();
            for (var i = 0; i < selected.Count; i++)
            {
                var path = selected[i].TryGetLocalPath() ?? throw new IOException("Choose a local folder.");
                updated = ProjectFolder.Add(updated, path);
            }
            if (replaced is not null)
                updated[^1] = updated[^1] with { Alias = replaced.Alias };
            _folders = updated;
            Refresh();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _error.Text = error.Message;
            _error.IsVisible = true;
        }
    }

    private void Refresh()
    {
        _rows.Children.Clear();
        _error.IsVisible = false;
        for (var i = 0; i < _folders.Length; i++)
        {
            var folder = _folders[i];
            var name = Typography.Text(folder.Alias, "label");
            var path = Typography.Text(folder.Path, "muted small");
            path.TextTrimming = TextTrimming.CharacterEllipsis;
            ToolTip.SetTip(path, folder.Path);
            var labels = new StackPanel { Children = { name, path } };
            var reconnect = new Button { Content = "Reconnect", IsVisible = !Directory.Exists(folder.Path) };
            reconnect.Click += async (_, _) => await PickAsync(folder);
            var remove = new Button { Content = "Remove" };
            remove.Click += (_, _) =>
            {
                _folders = _folders.Where(item => item != folder).ToArray();
                Refresh();
            };
            Grid.SetColumn(reconnect, 1);
            Grid.SetColumn(remove, 2);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 6,
                Children = { labels, reconnect, remove } };
            _rows.Children.Add(row);
        }
        UpdateSave();
    }
}
