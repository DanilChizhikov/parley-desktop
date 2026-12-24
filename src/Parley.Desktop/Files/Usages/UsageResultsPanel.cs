using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.VisualTree;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Files.Usages;

public sealed class UsageResultsPanel : UserControl
{
    private readonly TextBlock _symbol = Typography.Text(null, "label");
    private readonly TextBlock _count = Typography.Text(null, "caption muted");
    private readonly TextBlock _detail = Typography.Text(null, "caption muted");
    private readonly TextBlock _status = Typography.Text(null, "small muted");
    private readonly ComboBox _scope = new();
    private readonly ListBox _list = new();
    private readonly Button _previous;
    private readonly Button _next;
    private readonly HashSet<string> _collapsed = new(WorkspacePaths.Comparer);
    private readonly Dictionary<int, ResultRow> _visibleRows = [];
    private UsageIndex? _index;
    private UsageSymbol? _result;
    private string? _scopeFile;
    private UsageLocation[] _references = [];
    private int _selected = -1;
    private bool _updating;

    internal event Action<UsageLocation>? Navigate;
    internal event Action? Refresh;
    internal event Action? Closed;

    public UsageResultsPanel()
    {
        IsVisible = false;
        Height = 236;
        var title = Typography.Text(UiText.Get("CodeFindUsages"), "label");
        _symbol.FontFamily = Typography.Mono;
        _symbol.TextTrimming = TextTrimming.CharacterEllipsis;
        _previous = new Button { Content = "‹" };
        _next = new Button { Content = "›" };
        var refresh = LineIcon.CompactButton(IconGeometry.Reload, UiText.Get("CodeUsageRefresh"));
        var close = LineIcon.CompactButton(IconGeometry.Close, UiText.Get("CodeUsageClose"));
        _previous.Classes.AddRange(["quiet", "compact"]);
        _next.Classes.AddRange(["quiet", "compact"]);
        LineIcon.Label(_previous, UiText.Get("CodeUsagePrevious"));
        LineIcon.Label(_next, UiText.Get("CodeUsageNext"));
        _previous.Click += (_, _) => Step(-1);
        _next.Click += (_, _) => Step(1);
        refresh.Click += (_, _) => Refresh?.Invoke();
        close.Click += (_, _) => Closed?.Invoke();
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { _previous, _next, refresh, close } };
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 8, Margin = new Avalonia.Thickness(10, 5) };
        Grid.SetColumn(_symbol, 1);
        Grid.SetColumn(_count, 2);
        Grid.SetColumn(controls, 3);
        head.Children.AddRange([title, _symbol, _count, controls]);

        _scope.ItemsSource = new[] { UiText.Get("CodeUsageWorktree"), UiText.Get("CodeUsageCurrentFile") };
        _scope.SelectedIndex = 0;
        _scope.MinWidth = 135;
        _scope.SelectionChanged += (_, _) =>
        {
            if (!_updating)
            {
                _collapsed.Clear();
                _selected = -1;
                RenderResults();
            }
        };
        var label = Typography.Text(UiText.Get("CodeUsageScope"), "caption muted");
        _detail.TextTrimming = TextTrimming.CharacterEllipsis;
        var scope = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), ColumnSpacing = 8, Margin = new Avalonia.Thickness(10, 2, 10, 5) };
        Grid.SetColumn(_scope, 1);
        Grid.SetColumn(_detail, 2);
        scope.Children.AddRange([label, _scope, _detail]);

        _list.ItemTemplate = new FuncDataTemplate<ResultRow>((row, _) => CreateRow(row));
        _list.SelectionChanged += OnSelectionChanged;
        _status.HorizontalAlignment = HorizontalAlignment.Center;
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.TextWrapping = TextWrapping.Wrap;
        _status.TextAlignment = TextAlignment.Center;
        _status.Margin = new Avalonia.Thickness(12);
        var body = new Grid { Children = { _list, _status } };
        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), Children = { head, scope, body } };
        Grid.SetRow(scope, 1);
        Grid.SetRow(body, 2);
        var frame = new Border { Child = content, BorderThickness = new Avalonia.Thickness(0, 1, 0, 0) };
        frame[!Border.BorderBrushProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ParleyBorderBrush");
        frame[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ParleySurface2Brush");
        Content = frame;
    }

    internal void Begin(string path)
    {
        _scopeFile = path;
        _result = null;
        _index = null;
        _collapsed.Clear();
        _selected = -1;
        _updating = true;
        _scope.SelectedIndex = 0;
        _updating = false;
        IsVisible = true;
    }

    internal void ShowStatus(string key, string? name = null)
    {
        if (!IsVisible)
        {
            return;
        }

        _index = null;
        _result = null;
        _references = [];
        _visibleRows.Clear();
        _updating = true;
        _list.ItemsSource = null;
        _updating = false;
        _scope.IsEnabled = false;
        _symbol.Text = name;
        _count.Text = null;
        _detail.Text = null;
        _list.IsVisible = false;
        _status.IsVisible = true;
        _status.Text = UiText.Get(key);
        _previous.IsEnabled = false;
        _next.IsEnabled = false;
    }

    internal void ShowSymbol(UsageIndex index, UsageSymbol symbol)
    {
        if (!IsVisible)
        {
            return;
        }

        if (ReferenceEquals(_index, index) && _result?.Id == symbol.Id && !_status.IsVisible)
        {
            return;
        }

        if (!ReferenceEquals(_index, index) || _result?.Id != symbol.Id)
        {
            _selected = -1;
            _collapsed.Clear();
        }

        _index = index;
        _result = symbol;
        _scope.IsEnabled = true;
        _symbol.Text = symbol.Name;
        _detail.Text = UiText.Get("CodeUsageSourceAnalysis");
        RenderResults();
    }

    internal void SelectLocation(UsageLocation location)
    {
        var index = Array.IndexOf(_references, location);
        if (index < 0)
        {
            return;
        }

        _selected = index;
        SelectResultRow(location);
    }

    internal void Reset()
    {
        IsVisible = false;
        _index = null;
        _result = null;
        _references = [];
        _visibleRows.Clear();
        _list.ItemsSource = null;
        _selected = -1;
        _collapsed.Clear();
    }

    private void RenderResults()
    {
        if (_result is not { } symbol || _index is null)
        {
            return;
        }

        _references = _scope.SelectedIndex == 1
            ? symbol.References.Where(location => WorkspacePaths.Equal(location.Path, _scopeFile)).ToArray()
            : symbol.References.ToArray();
        var files = _references.Select(location => location.Path).Distinct(WorkspacePaths.Comparer).Count();
        var usages = UiText.Format(_references.Length == 1 ? "CodeUsageOne" : "CodeUsageMany", _references.Length);
        var fileCount = UiText.Format(files == 1 ? "CodeUsageOneFile" : "CodeUsageManyFiles", files);
        _count.Text = $"{usages} · {fileCount}";
        _previous.IsEnabled = _references.Length > 0;
        _next.IsEnabled = _references.Length > 0;
        _list.IsVisible = _references.Length > 0;
        _status.IsVisible = _references.Length == 0;
        _status.Text = UiText.Get("CodeUsageNoResults");
        RenderRows();
    }

    private void RenderRows()
    {
        var rows = new List<ResultRow>();
        _visibleRows.Clear();
        var position = 0;
        while (position < _references.Length)
        {
            var path = _references[position].Path;
            var end = position + 1;
            while (end < _references.Length && WorkspacePaths.Equal(_references[end].Path, path))
            {
                end++;
            }

            rows.Add(new ResultRow(path, -1, end - position, null, null));
            if (!_collapsed.Contains(path))
            {
                for (var index = position; index < end; index++)
                {
                    var location = _references[index];
                    var row = new ResultRow(path, index, 0, location, _index?.Document(path));
                    rows.Add(row);
                    _visibleRows.Add(index, row);
                }
            }

            position = end;
        }

        _updating = true;
        _list.ItemsSource = rows;
        _visibleRows.TryGetValue(_selected, out var selected);
        _list.SelectedItem = selected;
        if (selected is not null)
        {
            _list.ScrollIntoView(selected);
        }

        _updating = false;
    }

    private Control CreateRow(ResultRow? row)
    {
        if (row is null)
        {
            return new TextBlock();
        }

        if (row.Index < 0)
        {
            var symbol = _collapsed.Contains(row.Path) ? "›" : "⌄";
            var name = Path.GetFileName(row.Path);
            var header = Typography.Text($"{symbol}  {name}   ·   {row.Count}", "small label");
            ToolTip.SetTip(header, row.Path);
            return header;
        }

        if (row.Document is not { } document || row.Location is not { } location)
        {
            return new TextBlock();
        }

        var line = Typography.Text($"{location.Line}:{location.Column}", "caption muted");
        line.FontFamily = Typography.Mono;
        var snippet = Snippet(document.Text, location);
        snippet.FontFamily = Typography.Mono;
        snippet.TextTrimming = TextTrimming.CharacterEllipsis;
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("64,*"),
            ColumnSpacing = 8,
            Margin = new Avalonia.Thickness(16, 0, 0, 0),
            Children = { line, snippet },
        };
        Grid.SetColumn(snippet, 1);
        ToolTip.SetTip(grid, $"{row.Path}:{location.Line}:{location.Column}");
        return grid;
    }

    private TextBlock Snippet(string text, UsageLocation location)
    {
        var start = Math.Max(location.Offset - location.Column + 1, location.Offset - 60);
        var after = text.IndexOfAny(['\r', '\n'], location.Offset);
        var matchEnd = location.Offset + location.Length;
        var end = Math.Max(matchEnd, Math.Min(after < 0 ? text.Length : after, matchEnd + 140));
        var snippet = Typography.Text(null, "small");
        var prefix = text[start..location.Offset].TrimStart();
        var match = new Run(text[location.Offset..matchEnd]) { FontWeight = FontWeight.SemiBold };
        if (this.TryFindResource("ParleyInfoBrush", out var resource) && resource is IBrush brush)
        {
            match.Foreground = brush;
        }

        snippet.Inlines!.Add(new Run(prefix));
        snippet.Inlines.Add(match);
        snippet.Inlines.Add(new Run(text[matchEnd..end]));
        return snippet;
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (_updating || _list.SelectedItem is not ResultRow row)
        {
            return;
        }

        if (row.Index < 0)
        {
            if (!_collapsed.Add(row.Path))
            {
                _collapsed.Remove(row.Path);
            }

            RenderRows();
            return;
        }

        if (row.Index >= _references.Length || row.Location is not { } location || _references[row.Index] != location)
        {
            return;
        }

        _selected = row.Index;
        Navigate?.Invoke(location);
    }

    private void Step(int delta)
    {
        if (_references.Length == 0)
        {
            return;
        }

        _selected = _selected < 0 ? delta < 0 ? _references.Length - 1 : 0
            : (_selected + delta + _references.Length) % _references.Length;
        var location = _references[_selected];
        SelectResultRow(location);
        Navigate?.Invoke(location);
    }

    private void SelectResultRow(UsageLocation location)
    {
        if (_collapsed.Remove(location.Path))
        {
            RenderRows();
            return;
        }

        if (!_visibleRows.TryGetValue(_selected, out var row))
        {
            return;
        }

        _updating = true;
        try
        {
            _list.SelectedItem = row;
            _list.ScrollIntoView(row);
        }
        finally
        {
            _updating = false;
        }
    }

    private sealed record ResultRow(string Path, int Index, int Count, UsageLocation? Location, UsageDocument? Document);
}
