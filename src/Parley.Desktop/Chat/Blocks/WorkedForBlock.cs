using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Blocks;

internal sealed class WorkedForBlock : StackPanel
{
    private readonly TextBlock _heading = Typography.Text(null, "muted small");
    private readonly LineIcon _chevron = new() { Data = IconGeometry.ChevronRight, Width = 13, Height = 13 };
    private readonly StackPanel _rows = new() { IsVisible = false, Margin = new Thickness(17, 2, 0, 4), Spacing = 4 };
    private readonly string? _root;
    private IReadOnlyList<ChatLine> _lines = [];
    private int _start;
    private int _end;
    private bool _rowsCurrent;

    internal WorkedForBlock(string? root)
    {
        _root = root;
        var clock = new LineIcon { Data = IconGeometry.Clock, Width = 14, Height = 14 };
        clock.Classes.Add("muted");
        _chevron.Classes.Add("muted");
        var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { clock, _heading, _chevron } };
        var button = new Button { Content = label, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left };
        button.Classes.AddRange(["quiet", "compact"]);
        button.Click += (_, _) =>
        {
            _rows.IsVisible = !_rows.IsVisible;
            _chevron.Data = _rows.IsVisible ? IconGeometry.ChevronDown : IconGeometry.ChevronRight;
            RenderDetails();
        };
        Children.Add(button);
        Children.Add(_rows);
    }

    internal void Show(IReadOnlyList<ChatLine> lines, int start, int end)
    {
        _rowsCurrent &= ReferenceEquals(lines, _lines) && start == _start && end == _end;
        _lines = lines;
        _start = start;
        _end = end;
        var count = end - start;
        var first = lines[start].StartedAt;
        DateTimeOffset? last = null;
        for (var index = start; index < end; index++)
        {
            if (lines[index].FinishedAt is { } time && (last is null || time > last))
            {
                last = time;
            }
        }
        _heading.Text = first is { } begins && last is { } finishes && finishes >= begins
            ? UiText.Format("WorkedFor", DurationText.Seconds(finishes - begins), count)
            : UiText.Format("WorkedActions", count);
        RenderDetails();
    }

    private void RenderDetails()
    {
        if (!_rows.IsVisible || _rowsCurrent)
        {
            return;
        }
        _rowsCurrent = true;
        _rows.Children.Clear();
        for (var index = _start; index < _end; index++)
        {
            var tool = _lines[index].Tool!;
            var kind = ToolClassifier.Classify(tool.Name);
            var summary = ToolSummary.Describe(tool.Name, tool.Arguments.ToString(), _root);
            var icon = new LineIcon { Data = ToolIcons.For(kind), Width = 13, Height = 13 };
            icon.Classes.Add("muted");
            var target = Typography.Text($"{ToolClassifier.DisplayName(tool.Name)}  {summary}", "path");
            target.TextTrimming = TextTrimming.CharacterEllipsis;
            ToolTip.SetTip(target, target.Text);
            Grid.SetColumn(target, 1);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 7, Children = { icon, target } };
            _rows.Children.Add(row);
        }
    }
}
