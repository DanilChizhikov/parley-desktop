using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Parley.Desktop.Appearance;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.PersonalDot.Views;

internal sealed class DotContextChooser : Border
{
    private readonly IReadOnlyList<WorkspaceProject> _projects;
    private readonly CancellationToken _token;
    private readonly RadioButton _message = Scope("MessageOnly", "MessageOnlyHelp", IconGeometry.MessageSquareText);
    private readonly RadioButton _brief = Scope("ProjectBrief", "ProjectBriefHelp", IconGeometry.Folder);
    private readonly RadioButton _files = Scope("SelectedFiles", "SelectedFilesHelp", IconGeometry.Layers);
    private readonly StackPanel _projectChoices = new() { Spacing = 6 };
    private readonly WrapPanel _projectButtons = new();
    private readonly Border _projectCard;
    private readonly SelectableTextBlock _briefPreview = new() { TextWrapping = TextWrapping.Wrap, MaxHeight = 120 };
    private readonly StackPanel _fileRows = new() { Spacing = 4 };
    private readonly Button _choose = DotUi.Button("ChooseFiles", "compact");
    private readonly Button _apply = DotUi.Button("ApplyContext", "primary");
    private readonly TextBlock _notice = DotUi.Body("", "muted small");
    private readonly Border[] _scopeCards;
    private readonly List<DotAttachment> _selected = [];
    private readonly List<Button> _projectsShown = [];

    private int _projectIndex;
    private bool _choosing;

    internal event Action<DotContextSelection>? Applied;
    internal event Action? Cancelled;

    internal DotContextChooser(IReadOnlyList<WorkspaceProject> projects, DotContextSelection existing, CancellationToken token)
    {
        _projects = projects;
        _token = token;
        _projectIndex = existing.Project is { } root ? projects.ToList().FindIndex(project => WorkspacePaths.Equal(project.Root, root)) : -1;
        _selected.AddRange(existing.Files);
        _message.IsChecked = existing.Project is null;
        _brief.IsChecked = existing.Project is not null && existing.Files.Count == 0;
        _files.IsChecked = existing.Files.Count > 0;
        _scopeCards = [ScopeCard(_message), ScopeCard(_brief), ScopeCard(_files)];
        _briefPreview.Classes.AddRange(["muted", "small"]);
        var projectHeading = DotUi.Label("ChooseProject", "section-label");
        _projectChoices.Children.Add(projectHeading);
        _projectChoices.Children.Add(_projectButtons);
        if (_projects.Count == 0)
            _projectChoices.Children.Add(DotUi.Body(DotUi.Text("ProjectNone"), "muted small"));
        for (var index = 0; index < _projects.Count; index++)
        {
            var project = _projects[index];
            var current = index;
            var button = new Button { Content = project.Name, Margin = new Thickness(0, 0, 5, 5) };
            button.Classes.AddRange(["quiet", "compact"]);
            AutomationProperties.SetName(button, project.Name);
            ToolTip.SetTip(button, project.Root);
            button.Click += (_, _) =>
            {
                if (_projectIndex != current)
                    _selected.Clear();
                _projectIndex = current;
                Refresh();
            };
            _projectButtons.Children.Add(button);
            _projectsShown.Add(button);
        }
        var heading = new StackPanel { Spacing = 3, Children = { DotUi.Label("ContextToShare", "strong"), DotUi.Body(DotUi.Text("ContextHelp"), "muted small") } };
        var close = DotUi.Icon("CloseContext", IconGeometry.Close);
        close.VerticalAlignment = VerticalAlignment.Top;
        var headingIcon = new LineIcon { Data = IconGeometry.Layers, Width = 16, Height = 16, Margin = new Thickness(0, 2, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        var headerContent = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8, Children = { headingIcon, heading, close } };
        Grid.SetColumn(heading, 1);
        Grid.SetColumn(close, 2);
        var header = new Border { Child = headerContent, Padding = new Thickness(14, 12), BorderThickness = new Thickness(0, 0, 0, 1) };
        header[!Border.BorderBrushProperty] = new DynamicResourceExtension("ParleyBorderBrush");
        var cancel = DotUi.Button("Cancel", "quiet compact");
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, _apply } };
        var shield = new LineIcon { Data = IconGeometry.Shield, Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        shield.Classes.Add("muted");
        var notice = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 6, Children = { shield, _notice } };
        Grid.SetColumn(_notice, 1);
        var footer = new Border { Child = DotUi.Row(notice, actions), Padding = new Thickness(12, 10), BorderThickness = new Thickness(0, 1, 0, 0) };
        footer[!Border.BorderBrushProperty] = new DynamicResourceExtension("ParleyBorderBrush");
        _projectCard = DotUi.Card(_projectChoices);
        var body = new StackPanel { Spacing = 5, Margin = new Thickness(9), Children =
        {
            _scopeCards[0], _scopeCards[1], _scopeCards[2], _projectCard, _briefPreview, _choose, _fileRows
        }};
        var scroller = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var panel = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Children = { header, scroller, footer } };
        Grid.SetRow(scroller, 1);
        Grid.SetRow(footer, 2);
        var surface = DotUi.Card(panel, "ParleyPopoverBrush");
        surface.Padding = new Thickness(0);
        surface.CornerRadius = new CornerRadius(12);
        surface.ClipToBounds = true;
        Child = surface;
        MaxWidth = 438;
        MaxHeight = 525;
        ClipToBounds = true;
        _message.IsCheckedChanged += (_, _) => Refresh();
        _brief.IsCheckedChanged += (_, _) => Refresh();
        _files.IsCheckedChanged += (_, _) => Refresh();
        close.Click += (_, _) => Cancelled?.Invoke();
        cancel.Click += (_, _) => Cancelled?.Invoke();
        _apply.Click += (_, _) => Apply();
        _choose.Click += async (_, _) => await ChooseAsync();
        Refresh();
    }

    private static RadioButton Scope(string title, string description, Geometry glyph)
    {
        var icon = new LineIcon { Data = glyph, Width = 17, Height = 17, VerticalAlignment = VerticalAlignment.Top };
        var frame = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(6), Child = icon, VerticalAlignment = VerticalAlignment.Top };
        frame[!Border.BackgroundProperty] = new DynamicResourceExtension("ParleyRaisedBrush");
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        var text = new StackPanel { Spacing = 4, Children = { DotUi.Label(title, "strong"), DotUi.Body(DotUi.Text(description), "muted small") } };
        var row = new Grid { FlowDirection = FlowDirection.LeftToRight, ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8, Children = { frame, text } };
        Grid.SetColumn(text, 1);
        var button = new RadioButton { Content = row, FlowDirection = FlowDirection.RightToLeft, GroupName = "dot-context-message", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(button, DotUi.Text(title));
        return button;
    }

    private static Border ScopeCard(RadioButton radio)
    {
        return new Border { Child = radio, Padding = new Thickness(7), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
    }

    private void Refresh()
    {
        var project = _message.IsChecked != true;
        var files = _files.IsChecked == true;
        _projectCard.IsVisible = project;
        var selected = _projectIndex >= 0;
        _briefPreview.IsVisible = project && selected;
        if (_briefPreview.IsVisible)
        {
            var chosen = _projects[_projectIndex];
            _briefPreview.Text = $"Project: {chosen.Name}\n{chosen.Instructions ?? ""}";
        }
        RadioButton[] choices = [_message, _brief, _files];
        for (var index = 0; index < _scopeCards.Length; index++)
        {
            var active = choices[index].IsChecked == true;
            _scopeCards[index][!Border.BorderBrushProperty] = new DynamicResourceExtension(active ? "ParleyInfoBrush" : "ParleyBorderBrush");
            _scopeCards[index][!Border.BackgroundProperty] = new DynamicResourceExtension(active ? "ParleyRaisedBrush" : "ParleyPopoverBrush");
        }
        for (var index = 0; index < _projectsShown.Count; index++)
            _projectsShown[index].Classes.Set("selected", index == _projectIndex);
        _choose.IsVisible = _fileRows.IsVisible = files && selected;
        _fileRows.Children.Clear();
        for (var index = 0; index < _selected.Count; index++)
        {
            var attachment = _selected[index];
            var name = DotUi.Body($"{attachment.Name} · {attachment.Bytes.Length / 1024} KB", "small");
            var remove = DotUi.Button("Remove", "quiet compact");
            remove.Click += (_, _) => { _selected.Remove(attachment); Refresh(); };
            var row = DotUi.Row(name, remove);
            _fileRows.Children.Add(row);
        }
        _choose.IsEnabled = !_choosing;
        _apply.IsEnabled = !_choosing && (!project || selected && (!files || _selected.Count > 0));
        _notice.Classes.Set("warning", false);
        _notice.Text = files ? $"{_selected.Count} {DotUi.Text("Files")} · {_selected.Sum(file => file.Bytes.Length) / 1024} KB" :
            project ? DotUi.Text("NoSourceFiles") : DotUi.Text("NoProjectData");
    }

    private async Task ChooseAsync()
    {
        if (_choosing || _projectIndex < 0 || TopLevel.GetTopLevel(this) is not { } top)
            return;
        var root = _projects[_projectIndex].Root;
        _choosing = true;
        Refresh();
        var refused = false;
        try
        {
            var folder = await top.StorageProvider.TryGetFolderFromPathAsync(root);
            var options = new FilePickerOpenOptions { Title = DotUi.Text("ChooseFiles"), AllowMultiple = true, SuggestedStartLocation = folder };
            var files = await top.StorageProvider.OpenFilePickerAsync(options);
            var staged = new List<DotAttachment>();
            for (var index = 0; index < files.Count; index++)
            {
                _token.ThrowIfCancellationRequested();
                var file = await DotContextFiles.ReadAsync(files[index], root, _token);
                staged.Add(file);
                if (staged.Count + _selected.Count > DotWorkspaceRules.MaximumAttachments ||
                    staged.Sum(item => (long)item.Bytes.Length) + _selected.Sum(item => (long)item.Bytes.Length) > DotContextFiles.MaximumCombinedBytes)
                    throw new IOException("The selected files exceed the attachment limit.");
            }
            if (_projectIndex >= 0 && WorkspacePaths.Equal(_projects[_projectIndex].Root, root))
                _selected.AddRange(staged);
        }
        catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            refused = true;
        }
        finally
        {
            _choosing = false;
        }
        Refresh();
        if (refused)
        {
            _notice.Text = DotUi.Text("FilesRefused");
            _notice.Classes.Add("warning");
        }
    }

    private void Apply()
    {
        if (_message.IsChecked == true)
        {
            Applied?.Invoke(DotContextSelection.Empty);
            return;
        }
        if (_projectIndex < 0)
            return;
        var project = _projects[_projectIndex];
        var files = _files.IsChecked == true ? _selected.ToArray() : [];
        var label = files.Length == 0 ? "Project brief" : $"{files.Length} selected files";
        var brief = $"Project: {project.Name}\n" + (project.Instructions ?? "");
        if (brief.Length > 8192)
        {
            _notice.Text = DotUi.Text("BriefRefused");
            return;
        }
        var selection = new DotContextSelection { Project = project.Root, Label = label, Brief = brief, Files = files };
        Applied?.Invoke(selection);
    }
}
