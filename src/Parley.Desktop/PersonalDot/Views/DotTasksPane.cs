using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.PersonalDot.Views;

internal sealed class DotTasksPane : UserControl
{
    private const double MinimumTableWidth = 480;
    private readonly StackPanel _body = new() { Spacing = 12 };
    private readonly WrapPanel _filters = new() { Orientation = Orientation.Horizontal };
    private readonly Grid _filterHeader;
    private readonly StackPanel _rows = new();
    private readonly ContentControl _details = new();
    private readonly ScrollViewer _tableScroll;
    private readonly StackPanel _table;
    private readonly Dictionary<string, (Button Button, Border Accent)> _rowButtons = new(StringComparer.Ordinal);
    private DotReport? _report;
    private DotMessageTrust? _trust;
    private string _filter = "all";
    private string? _selected;

    internal event Action? BackRequested;

    internal DotTasksPane()
    {
        SizeChanged += (_, _) => _body.Margin = new Thickness(Bounds.Width <= 520 ? 10 : 15);
        _filters.HorizontalAlignment = HorizontalAlignment.Right;
        _filterHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8, Children = { DotUi.Label("ReportedTasks", "dot-section"), _filters } };
        Grid.SetColumn(_filters, 1);
        _table = new StackPanel { Width = MinimumTableWidth, Children = { Header(), _rows } };
        var border = new Border { Child = _table, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), ClipToBounds = true };
        border[!Border.BorderBrushProperty] = new DynamicResourceExtension("ParleyBorderBrush");
        _tableScroll = new ScrollViewer
        {
            Content = border,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        _tableScroll.SizeChanged += (_, _) => _table.Width = Math.Max(MinimumTableWidth, _tableScroll.Bounds.Width - 2);
        Content = new ScrollViewer
        {
            Content = _body,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        Show(null);
    }

    internal void Show(DotReport? report, DotMessageTrust? trust = null)
    {
        if (_report?.RequestId != report?.RequestId)
        {
            _selected = null;
            _filter = "all";
        }
        _report = report;
        _trust = trust;
        Render();
    }

    private void Render()
    {
        _body.Children.Clear();
        var heading = new StackPanel { Spacing = 4, Children = { DotUi.Label("TaskBreakdown", "dot-heading") } };
        if (_report is { RootLabel: { } root })
            heading.Children.Add(DotUi.Body(root, "muted small"));
        else if (_report is { Summary.Length: > 0 } report)
            heading.Children.Add(DotUi.Body(report.Summary, "muted small"));
        else
            heading.Children.Add(DotUi.Label("ReportedOnly", "muted small"));
        var source = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
        if (_report is not null)
        {
            source.Children.Add(DotUi.Tag(DotUi.Text("LatestReport")));
            if (_trust is DotMessageTrust.Authenticated or DotMessageTrust.UserAccepted)
            {
                var trust = _report.RootLabel != null ? "RelayEvidence" : _trust == DotMessageTrust.UserAccepted ? "UserAccepted" : "Authenticated";
                source.Children.Add(DotUi.Label(trust, "dot-meta"));
            }
        }
        var head = DotUi.Row(heading, source);
        head.SizeChanged += (_, _) =>
        {
            var stacked = head.Bounds.Width < 510;
            head.RowDefinitions = new RowDefinitions(stacked ? "Auto,Auto" : "Auto");
            head.RowSpacing = 6;
            Grid.SetColumn(source, stacked ? 0 : 1);
            Grid.SetRow(source, stacked ? 1 : 0);
            source.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        };
        _body.Children.Add(head);
        var tasks = _report?.Tasks ?? [];
        var counts = DotTaskProjection.Count(tasks);
        var metrics = new UniformGrid { Columns = 4, Margin = new Thickness(-4) };
        metrics.Children.Add(Metric("AllTasks", counts.Total, "strong"));
        metrics.Children.Add(Metric("InProgress", counts.InProgress, "working"));
        metrics.Children.Add(Metric("TaskCompleted", counts.Completed, "success"));
        metrics.Children.Add(Metric("Waiting", counts.Waiting, "strong"));
        if (counts.Retired > 0)
            metrics.Children.Add(Metric("Retired", counts.Retired, "muted"));
        metrics.SizeChanged += (_, _) => metrics.Columns = metrics.Bounds.Width < 500 ? 2 : metrics.Children.Count;
        _body.Children.Add(metrics);
        if (tasks.Count == 0)
        {
            var clock = new LineIcon { Data = IconGeometry.Clock, Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Left };
            var back = DotUi.Button("Back", "compact");
            back.Click += (_, _) => BackRequested?.Invoke();
            var empty = new StackPanel { Spacing = 9, Children = { clock, DotUi.Label("NoTasks", "dot-section"), DotUi.Body(DotUi.Text("ReportedOnly"), "muted small"), back } };
            _body.Children.Add(DotUi.Card(empty));
            return;
        }

        _body.Children.Add(_filterHeader);
        _body.Children.Add(_tableScroll);
        _body.Children.Add(_details);
        RenderFilters(counts);
        RenderRows(tasks);
    }

    private static Border Metric(string label, int count, string tone)
    {
        var text = DotUi.Body(count.ToString(System.Globalization.CultureInfo.CurrentCulture), $"heading {tone}");
        text.FontSize = 20;
        text.LineHeight = 29;
        var caption = DotUi.Label(label, "muted small");
        caption.FontSize = 10.5;
        caption.LineHeight = 15;
        var content = new StackPanel { Spacing = 4, Children = { caption, text } };
        var card = DotUi.Card(content, "ParleySurfaceBrush");
        if (tone == "working")
            text[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("ParleyWorkingTextBrush");
        card.Margin = new Thickness(4);
        card.Padding = new Thickness(10, 9);
        card.CornerRadius = new CornerRadius(9);
        return card;
    }

    private void RenderFilters(DotTaskCounts counts)
    {
        if (counts.Retired == 0 && _filter == "retired")
            _filter = "all";
        _filters.Children.Clear();
        AddFilter("all", UiText.Get("AllFilter"));
        AddFilter("doing", DotUi.Text("InProgress"));
        AddFilter("done", DotUi.Text("TaskCompleted"));
        AddFilter("waiting", DotUi.Text("Waiting"));
        if (counts.Retired > 0)
            AddFilter("retired", DotUi.Text("Retired"));
    }

    private void AddFilter(string id, string title)
    {
        var button = new Button { Content = title, Margin = new Thickness(4, 0, 0, 0), Height = 24, MinHeight = 24, FontWeight = FontWeight.Normal };
        button.Classes.AddRange(["quiet", "pill", "dot-task-filter"]);
        button.Classes.Set("selected", _filter == id);
        AutomationProperties.SetName(button, title);
        button.Click += (_, _) =>
        {
            _filter = id;
            var tasks = _report?.Tasks ?? [];
            RenderFilters(DotTaskProjection.Count(tasks));
            RenderRows(tasks);
        };
        _filters.Children.Add(button);
    }

    private static Control Header()
    {
        var cells = Cells((DotUi.Label("TaskColumn", "caption muted"), DotUi.Label("AgentColumn", "caption muted"),
            DotUi.Label("StateColumn", "caption muted"), DotUi.Label("LastReport", "caption muted")));
        var border = new Border { Child = cells, Padding = new Thickness(10, 9) };
        border[!Border.BackgroundProperty] = new DynamicResourceExtension("ParleySurface2Brush");
        return border;
    }

    private void RenderRows(IReadOnlyList<DotTaskReport> tasks)
    {
        _rows.Children.Clear();
        _rowButtons.Clear();
        var filtered = DotTaskProjection.Filter(tasks, _filter);
        if (!filtered.Any(task => task.TaskId == _selected))
            _selected = filtered.FirstOrDefault()?.TaskId;
        if (filtered.Count == 0)
        {
            var empty = DotUi.Label("NoFilteredTasks", "muted small");
            empty.Margin = new Thickness(12);
            _rows.Children.Add(empty);
        }
        for (var index = 0; index < filtered.Count; index++)
        {
            var task = filtered[index];
            var title = Truncated(task.Title, "label");
            var agent = Truncated(string.IsNullOrWhiteSpace(task.Agent) ? DotUi.Text("NotReported") : task.Agent, "label");
            var notes = Truncated(task.Notes ?? DotUi.Text("NotReported"), "muted small");
            var state = DotUi.Tag(DotUi.Text(DotTaskProjection.Label(task.State)), DotTaskProjection.Tone(task.State));
            var cells = Cells((title, agent, state, notes));
            var row = new Button
            {
                Content = cells,
                Padding = new Thickness(10, 9),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                MinHeight = 53,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            row.Classes.AddRange(["quiet", "dot-task-row"]);
            row.Classes.Set("selected", task.TaskId == _selected);
            AutomationProperties.SetName(row, task.Title);
            row.Click += (_, _) => Select(task.TaskId);
            var accent = new Border { Width = 2, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false, IsVisible = task.TaskId == _selected };
            accent[!Border.BackgroundProperty] = new DynamicResourceExtension("ParleyInfoBrush");
            _rowButtons[task.TaskId] = (row, accent);
            var rowLayer = new Grid { Children = { row, accent } };
            var line = new Border { Child = rowLayer, BorderThickness = new Thickness(0, 1, 0, 0) };
            line[!Border.BorderBrushProperty] = new DynamicResourceExtension("ParleyBorderBrush");
            _rows.Children.Add(line);
        }
        UpdateDetail();
    }

    private static Grid Cells((Control Task, Control Agent, Control Status, Control Report) cells)
    {
        var (task, agent, status, report) = cells;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("1.3*,1*,96,2*"), ColumnSpacing = 12, Children = { task, agent, status, report } };
        Grid.SetColumn(agent, 1);
        Grid.SetColumn(status, 2);
        Grid.SetColumn(report, 3);
        return grid;
    }

    private static TextBlock Truncated(string value, string classes)
    {
        var text = DotUi.Body(value, classes);
        text.MaxLines = 3;
        text.LineHeight = 17;
        if (classes == "muted small")
            text.FontWeight = FontWeight.Normal;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(text, value);
        return text;
    }

    private void Select(string id)
    {
        _selected = id;
        foreach (var (key, row) in _rowButtons)
        {
            row.Button.Classes.Set("selected", key == id);
            row.Accent.IsVisible = key == id;
        }
        UpdateDetail();
    }

    private void UpdateDetail()
    {
        var tasks = _report?.Tasks ?? [];
        var selected = tasks.FirstOrDefault(task => task.TaskId == _selected);
        if (selected is null)
        {
            _details.Content = null;
            return;
        }
        _details.Content = DotUi.TaskDetail(selected, tasks);
    }
}

internal readonly record struct DotTaskCounts(int Total, int InProgress, int Completed, int Waiting, int Retired);

internal static class DotTaskProjection
{
    internal static DotTaskCounts Count(IReadOnlyList<DotTaskReport> tasks) => new(tasks.Count,
        tasks.Count(task => Matches(task.State, "doing")), tasks.Count(task => Matches(task.State, "done")),
        tasks.Count(task => Matches(task.State, "waiting")), tasks.Count(task => Matches(task.State, "retired")));

    internal static IReadOnlyList<DotTaskReport> Filter(IReadOnlyList<DotTaskReport> tasks, string filter) =>
        tasks.Where(task => Matches(task.State, filter)).ToArray();

    private static bool Matches(string state, string filter) => filter switch
    {
        "all" => true,
        "doing" => state is "running" or "review",
        "done" => state == "completed",
        "waiting" => state is "queued" or "waiting" or "blocked",
        "retired" => state == "retired",
        _ => false
    };

    internal static string Label(string state) => state switch
    {
        "running" => "InProgress", "review" => "Reviewing", "completed" => "TaskCompleted", "queued" => "TaskQueued",
        "waiting" => "Waiting", "failed" => "RelayTaskFailed", "blocked" => "TaskBlocked", "retired" => "Retired", _ => "NotReported"
    };

    internal static string Tone(string state) => state switch
    {
        "running" => "working", "failed" => "danger", "review" or "waiting" or "blocked" => "warning", "completed" => "success", _ => "muted"
    };
}
