using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Blocks;

internal sealed class ToolCard : Border, ITranscriptBlock
{
    private readonly ChatLine _line;
    private readonly ChatToolCall _call;
    private readonly TranscriptContext _context;
    private readonly ToolKind _kind;
    private readonly Panel _status = new() { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _name = new() { FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _summary = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _outcome = new() { VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private readonly LineIcon _chevron = new() { Data = IconGeometry.ChevronRight, Width = 14, Height = 14 };
    private readonly ContentControl _body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly ToggleButton _header = new();

    private bool _expanded;
    private bool _toggled;
    private int _revision = -1;
    private int _bodyRevision = -1;
    private ToolRunStatus _shownStatus;
    private Parley.Core.ApprovalOutcome? _shownDecision;

    internal ToolCard(ChatLine line, TranscriptContext context)
    {
        _line = line;
        _call = line.Tool!;
        _context = context;
        _kind = ToolClassifier.Classify(_call.Name);
        _expanded = _call.Status != ToolRunStatus.Running && ToolClassifier.ExpandedByDefault(_kind, _call.Status == ToolRunStatus.Failed);
        _name.Text = _kind is ToolKind.Other or ToolKind.Mcp ? ToolClassifier.DisplayName(_call.Name) : _kind.ToString();
        _name.FontWeight = FontWeight.SemiBold;
        _summary.FontFamily = Typography.Mono;
        _summary.Classes.Add("muted");
        _summary.Classes.Add("small");
        _outcome.Classes.Add("caption");
        _chevron.Classes.Add("muted");
        _chevron.RenderTransformOrigin = RelativePoint.Center;
        var rotation = new Avalonia.Animation.TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(180) };
        if (!Motion.Reduced)
        {
            _chevron.Transitions = [rotation];
        }
        Grid.SetColumn(_name, 1);
        Grid.SetColumn(_summary, 2);
        Grid.SetColumn(_outcome, 3);
        Grid.SetColumn(_chevron, 4);
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto"), ColumnSpacing = 8,
            Children = { _status, _name, _summary, _outcome, _chevron }
        };
        _header.Content = row;
        _header.Classes.Add("tool-header");
        _header.Click += (_, _) => Toggle();
        _body.Margin = new Thickness(10, 0, 10, 10);
        Child = new StackPanel { Children = { _header, _body } };
        Classes.Add("tool-card");
        Refresh();
    }

    public void Refresh()
    {
        var statusChanged = _shownStatus != _call.Status;
        if (_revision == _call.Revision && !statusChanged && _shownDecision == _line.Decision)
        {
            return;
        }

        if (statusChanged && !_toggled && _shownStatus == ToolRunStatus.Running &&
            ToolClassifier.ExpandedByDefault(_kind, _call.Status == ToolRunStatus.Failed))
        {
            _expanded = true;
        }

        _revision = _call.Revision;
        _shownStatus = _call.Status;
        _shownDecision = _line.Decision;
        var arguments = _call.Arguments.ToString();
        var summary = ToolSummary.Describe(_call.Name, arguments, _context.Root);
        _summary.Text = summary;
        ToolTip.SetTip(_summary, string.IsNullOrEmpty(summary) ? null : summary);
        RenderStatus();
        _outcome.Text = _line.Decision is { } decision ? UiText.Get("ApprovalOutcome" + decision)
            : _call.Status == ToolRunStatus.Failed ? UiText.Get("ApprovalOutcomeFailed") : null;
        _outcome.IsVisible = _outcome.Text is not null;
        _outcome.Classes.Set("danger", _call.Status == ToolRunStatus.Failed);
        var label = $"{_name.Text} · {UiText.Get("ToolStatus" + _call.Status)}";
        AutomationProperties.SetName(_header, string.IsNullOrEmpty(summary) ? label : $"{label} · {summary}");
        RenderBody();
    }

    private void Toggle()
    {
        _expanded = !_expanded;
        _toggled = true;
        RenderBody();
        if (_expanded)
        {
            Motion.EnterFromAbove(_body);
        }
    }

    private void RenderStatus()
    {
        _status.Children.Clear();
        Control icon = _call.Status switch
        {
            ToolRunStatus.Running => new LoadingSpinner { Width = 13, Height = 13 },
            ToolRunStatus.Failed => new LineIcon { Data = IconGeometry.CircleX, Width = 15, Height = 15 },
            ToolRunStatus.Stopped => new LineIcon { Data = IconGeometry.CircleStop, Width = 15, Height = 15 },
            _ => new LineIcon { Data = ToolIcons.For(_kind), Width = 15, Height = 15 },
        };
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Classes.Add(_call.Status == ToolRunStatus.Running ? "status-running" : _call.Status == ToolRunStatus.Failed ? "danger" : "muted");
        ToolTip.SetTip(icon, UiText.Get("ToolStatus" + _call.Status));
        _status.Children.Add(icon);
        _name.Classes.Set("danger", _call.Status == ToolRunStatus.Failed);
        Classes.Set("failed", _call.Status == ToolRunStatus.Failed);
    }

    private void RenderBody()
    {
        _header.IsChecked = _expanded;
        Classes.Set("expanded", _expanded);
        _chevron.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse(_expanded ? "rotate(90deg)" : "rotate(0deg)");
        _body.IsVisible = _expanded;
        if (!_expanded || _bodyRevision == _call.Revision + (int)_call.Status * 100_000)
        {
            return;
        }

        _bodyRevision = _call.Revision + (int)_call.Status * 100_000;
        _body.Content = ToolCardBody.Build(_call, _context);
    }
}
