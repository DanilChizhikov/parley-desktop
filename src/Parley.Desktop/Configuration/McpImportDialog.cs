using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;
using Parley.Desktop.Shell;

namespace Parley.Desktop.Configuration;

internal sealed class McpImportDialog : DialogView<McpImportRequest?>
{
    private readonly string? _root;
    private readonly string _global;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<(McpImportEntry Entry, bool Selected)> _items = [];
    private readonly Dictionary<string, string> _snapshots = [];
    private string _source = string.Empty;
    private bool _project;

    internal McpImportDialog(string? root, string global, (string Global, string Project) snapshots)
    {
        _root = root;
        _global = global;
        _snapshots[global] = snapshots.Global;
        if (root != null)
        {
            _snapshots[Path.Combine(root, ".parley")] = snapshots.Project;
        }

        MaxWidth = 580;
        Closed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
        Sources();
    }

    private void Sources()
    {
        var body = new StackPanel { Spacing = 6 };
        var home = Path.GetDirectoryName(_global)!;
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var desktop = OperatingSystem.IsMacOS() ? Path.Combine(home, "Library", "Application Support") : appData;
        var codex = Environment.GetEnvironmentVariable("CODEX_HOME");
        var codexHome = string.IsNullOrWhiteSpace(codex) || !Path.IsPathRooted(codex) ? Path.Combine(home, ".codex") : codex;
        var claudePath = Path.Combine(home, ".claude.json");
        var desktopPath = Path.Combine(desktop, "Claude", "claude_desktop_config.json");
        var codexPath = Path.Combine(codexHome, "config.toml");
        Source("ImportClaudeCode", claudePath);
        Source("ImportClaudeDesktop", desktopPath);
        Source("ImportCodex", codexPath);
        if (_root != null)
        {
            var json = Path.Combine(_root, ".mcp.json");
            var toml = Path.Combine(_root, ".codex", "config.toml");
            Source("ImportClaudeCode", json);
            Source("ImportCodex", toml);
        }

        var choose = ActionButton("ImportFile", () => Load(null));
        choose.HorizontalAlignment = HorizontalAlignment.Stretch;
        body.Children.Add(choose);
        var note = Label("ImportNoLaunch");
        body.Children.Add(note);
        Title = UiText.Get("ImportTitle");
        var description = UiText.Get("ImportPickSource");
        Page(body, description, (1, null, null));

        void Source(string name, string path)
        {
            var exists = File.Exists(path);
            var heading = UiText.Get(name);
            var missing = UiText.Get("ImportNotFound");
            var title = new TextBlock { Text = exists ? heading : $"{heading} · {missing}", FontWeight = FontWeight.Medium };
            var location = Typography.Text(path, "small muted");
            location.TextTrimming = TextTrimming.CharacterEllipsis;
            var button = new Button
            {
                Content = new StackPanel { Spacing = 3, Children = { title, location } },
                IsEnabled = exists, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(14, 9)
            };
            ToolTip.SetTip(button, path);
            button.Click += (_, _) => Load(path);
            body.Children.Add(button);
        }
    }

    private async void Load(string? path)
    {
        var token = _lifetime.Token;
        IsEnabled = false;
        try
        {
            if (path == null)
            {
                var filter = new FilePickerFileType(UiText.Get("ImportFiles")) { Patterns = ["*.json", "*.toml"] };
                var picker = new FilePickerOpenOptions { Title = Title, FileTypeFilter = [filter] };
                var files = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(picker);
                if (files.Count == 0)
                {
                    return;
                }

                using var file = files[0];
                path = file.TryGetLocalPath() ?? throw new InvalidDataException();
            }

            var entries = await Task.Run(() => McpImportReader.ReadAsync(path, _root, token), token);
            token.ThrowIfCancellationRequested();
            _items.Clear();
            _source = path;
            for (var index = 0; index < entries.Count; index++)
            {
                var item = entries[index];
                _items.Add((item, item.Draft != null && item.EnvironmentNames.Count == 0));
            }

            Selection();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
            or ArgumentException or Tomlyn.TomlException or Newtonsoft.Json.JsonException or NotSupportedException)
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            var message = Label("ImportInvalid");
            message.Classes.Add("danger");
            Page(message, path ?? string.Empty, (2, Sources, null));
        }
        finally
        {
            IsEnabled = true;
        }
    }

    private void Selection()
    {
        Title = UiText.Get("ImportChoose");
        var body = new StackPanel { Spacing = 8 };
        var next = ActionButton("QuestionNext", Review);
        var all = ActionButton("ImportSelect", ToggleAll);
        all.HorizontalAlignment = HorizontalAlignment.Right;
        body.Children.Add(all);
        var names = _snapshots.Values.SelectMany(McpServerDocument.Names).ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < _items.Count; i++)
        {
            var index = i;
            var (entry, selected) = _items[i];
            var info = entry.Draft is { } draft ? Describe(draft) : UiText.Get(entry.Error!);
            if (entry.EnvironmentNames.Count > 0)
            {
                var variables = string.Join(", ", entry.EnvironmentNames);
                info += " · " + UiText.Format("ImportEnvironment", variables);
            }

            if (names.Contains(entry.Name))
            {
                info += " · " + UiText.Get("ImportConflict");
            }

            var labels = Labels(entry.Name, info);
            var check = new CheckBox { Content = labels, IsChecked = selected, IsEnabled = entry.Draft != null,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            check.IsCheckedChanged += (_, _) =>
            {
                _items[index] = (entry, check.IsChecked == true);
                UpdateSelection();
            };
            body.Children.Add(check);
        }

        var note = Label(_items.Count == 0 ? "NoMcpServers" : "ImportCredentials");
        body.Children.Add(note);
        UpdateSelection();
        Page(body, _source, (2, Sources, next));

        void UpdateSelection()
        {
            all.IsEnabled = _items.Any(row => row.Entry.Draft != null);
            all.Content = UiText.Get(_items.All(row => row.Selected || row.Entry.Draft == null) ? "ImportDeselect" : "ImportSelect");
            next.IsEnabled = _items.Any(row => row.Selected);
        }

        void ToggleAll()
        {
            var select = _items.Any(row => row.Entry.Draft != null && !row.Selected);
            for (var i = 0; i < _items.Count; i++)
            {
                var item = _items[i].Entry;
                _items[i] = (item, select && item.Draft != null);
            }

            Selection();
        }
    }

    private void Review()
    {
        Title = UiText.Get("ImportReview");
        var folder = _project ? Path.Combine(_root!, ".parley") : _global;
        var snapshot = _snapshots[folder];
        var names = McpServerDocument.Names(snapshot);
        var other = _snapshots.Where(pair => pair.Key != folder).SelectMany(pair => McpServerDocument.Names(pair.Value)).ToHashSet(StringComparer.Ordinal);
        var scope = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var global = ActionButton("ImportGlobal", () => Switch(false));
        var project = ActionButton("CurrentProject", () => Switch(true));
        global.Classes.Set("primary", !_project);
        project.Classes.Set("primary", _project);
        project.IsEnabled = _root != null;
        scope.Children.Add(global);
        scope.Children.Add(project);
        var path = Path.Combine(folder, "mcp.json");
        var location = Typography.Text(path, "small muted");
        location.TextWrapping = TextWrapping.Wrap;
        var body = new StackPanel { Spacing = 12, Children = { scope, location } };
        var warning = Label("ImportOverwrite");
        warning.Classes.Add("warning");
        var error = Label("ImportDuplicate");
        error.Classes.Add("danger");
        var actions = new List<(McpServerDraft Draft, ComboBox Action, TextBox Rename)>();
        var selectedServers = new List<McpServerDraft>();
        var confirm = new Button();
        confirm.Click += (_, _) => Confirm();
        var choices = new[] { UiText.Get("QuestionSkip"), UiText.Get("ImportRename"), UiText.Get("ImportReplace") };
        for (var index = 0; index < _items.Count; index++)
        {
            var (entry, selected) = _items[index];
            if (!selected || entry.Draft is not { } draft)
            {
                continue;
            }

            var conflict = names.Contains(draft.Name, StringComparer.Ordinal);
            var detail = conflict ? UiText.Get("ImportConflict") : other.Contains(draft.Name)
                ? UiText.Get(_project ? "ImportOverrides" : "ImportShadowed") : Describe(draft);
            var labels = Labels(draft.Name, detail);
            var action = new ComboBox { ItemsSource = choices, SelectedIndex = 0, IsVisible = conflict, MinWidth = 104 };
            var rename = new TextBox { Text = draft.Name + "-2", IsVisible = false, Width = 145, MaxLength = 48 };
            Grid.SetColumn(rename, 1);
            Grid.SetColumn(action, 2);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8,
                Children = { labels, rename, action } };
            actions.Add((draft, action, rename));
            action.SelectionChanged += (_, _) =>
            {
                rename.IsVisible = action.SelectedIndex == 1;
                UpdateReview();
            };
            rename.TextChanged += (_, _) => UpdateReview();
            body.Children.Add(row);
        }

        body.Children.Add(error);
        body.Children.Add(warning);
        var hint = Label("ImportReviewHint");
        body.Children.Add(hint);
        UpdateReview();
        Page(body, _source, (3, Selection, confirm));

        void Switch(bool local)
        {
            if (local != _project)
            {
                _project = local;
                Review();
            }
        }

        void UpdateReview()
        {
            selectedServers.Clear();
            var unique = new HashSet<string>(StringComparer.Ordinal);
            var invalid = false;
            var replace = false;
            for (var i = 0; i < actions.Count; i++)
            {
                var (draft, action, rename) = actions[i];
                if (action.IsVisible)
                {
                    if (action.SelectedIndex <= 0)
                    {
                        continue;
                    }

                    if (action.SelectedIndex == 1)
                    {
                        draft = draft with { Name = rename.Text?.Trim() ?? string.Empty };
                        invalid |= names.Contains(draft.Name, StringComparer.Ordinal);
                    }
                    else
                    {
                        replace = true;
                    }
                }

                invalid |= McpServerValidation.Validate(draft, unique) != null;
                unique.Add(draft.Name);
                selectedServers.Add(draft);
            }

            error.IsVisible = invalid;
            warning.IsVisible = replace;
            confirm.IsEnabled = !invalid && selectedServers.Count > 0;
            confirm.Content = selectedServers.Count == 1 ? UiText.Get("ImportOne") : UiText.Format("ImportCount", selectedServers.Count);
        }

        void Confirm()
        {
            UpdateReview();
            if (confirm.IsEnabled)
            {
                var servers = selectedServers.ToArray();
                var request = new McpImportRequest(_project, snapshot, servers);
                Close(request);
            }
        }
    }

    private void Page(Control body, string description, (int Step, Action? Back, Button? Next) navigation)
    {
        var step = UiText.Format("ImportStep", navigation.Step);
        var progress = Typography.Text(step, "small muted");
        var actions = new DockPanel();
        if (navigation.Back != null)
        {
            var back = ActionButton("ImportBack", navigation.Back);
            back.Classes.Add("quiet");
            DockPanel.SetDock(back, Dock.Left);
            actions.Children.Add(back);
        }

        var cancel = ActionButton("CancelAction", Close);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { cancel } };
        if (navigation.Next != null)
        {
            navigation.Next.Classes.Add("primary");
            buttons.Children.Add(navigation.Next);
        }

        DockPanel.SetDock(buttons, Dock.Right);
        actions.Children.Add(buttons);
        actions.Children.Add(progress);
        var header = (IconGeometry.Download, description, "muted");
        SetLayout(body, actions, header);
    }

    private static Button ActionButton(string key, Action action)
    {
        var button = new Button { Content = UiText.Get(key) };
        button.Click += (_, _) => action();
        return button;
    }

    private static TextBlock Label(string key)
    {
        var message = UiText.Get(key);
        var text = Typography.Text(message, "small muted");
        text.TextWrapping = TextWrapping.Wrap;
        return text;
    }

    private static StackPanel Labels(string title, string detail)
    {
        var name = Typography.Text(title, "mono");
        name.TextWrapping = TextWrapping.Wrap;
        var description = Typography.Text(detail, "small muted");
        description.TextWrapping = TextWrapping.Wrap;
        return new StackPanel { Spacing = 3, Children = { name, description } };
    }

    private static string Describe(McpServerDraft draft)
    {
        if (!draft.Remote)
        {
            return "stdio · " + Path.GetFileName(draft.Address);
        }

        var endpoint = new Uri(draft.Address);
        return "http · " + endpoint.Host;
    }
}
