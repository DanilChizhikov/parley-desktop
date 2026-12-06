using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Blocks;

internal sealed class ThinkingBlock : Border, ITranscriptBlock
{
    private readonly ChatLine _line;
    private readonly TextBlock _title = new() { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.Medium };
    private readonly LineIcon _chevron = new() { Data = IconGeometry.ChevronRight, Width = 14, Height = 14 };
    private readonly SelectableTextBlock _text = new() { TextWrapping = TextWrapping.Wrap, LineHeight = Typography.BodyLine };
    private readonly Border _body = new();
    private readonly ToggleButton _header = new();
    private int _length = -1;
    private bool _expanded;
    private bool _ticking;

    internal ThinkingBlock(ChatLine line)
    {
        _line = line;
        _title.Classes.Add("muted");
        _text.Classes.Add("thinking");
        _chevron.Classes.Add("muted");
        _chevron.RenderTransformOrigin = RelativePoint.Center;
        var icon = new LineIcon { Data = IconGeometry.Brain, Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center };
        icon.Classes.Add("muted");
        Grid.SetColumn(_title, 1);
        Grid.SetColumn(_chevron, 2);
        _header.Content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8, Children = { icon, _title, _chevron } };
        _header.Classes.Add("tool-header");
        _header.Click += (_, _) =>
        {
            _expanded = !_expanded;
            RenderExpansion();
        };
        _body.Child = _text;
        _body.Classes.Add("thinking-body");
        _body.Margin = new Thickness(24, 2, 0, 6);
        Child = new StackPanel { Children = { _header, _body } };
        Classes.Add("tool-card");
        Classes.Add("chat-reasoning");
        RenderExpansion();
        Refresh();
    }

    public void Refresh()
    {
        UpdateTitle();
        var length = _line.Content.Length;
        if (length != _length)
        {
            _length = length;
            _text.Text = _line.Content.ToString();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs args)
    {
        base.OnAttachedToVisualTree(args);
        if (_line.IsLive)
        {
            _ticking = true;
            UiClock.Subscribe(UpdateTitle);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs args)
    {
        base.OnDetachedFromVisualTree(args);
        StopTicking();
    }

    private void UpdateTitle()
    {
        if (_line.IsLive && _line.StartedAt is { } started)
        {
            var elapsed = DurationText.Seconds(DateTimeOffset.Now - started);
            _title.Text = UiText.Format("ThinkingFor", elapsed);
            _title.Classes.Set("shimmer", true);
            return;
        }

        StopTicking();
        _title.Classes.Set("shimmer", false);
        _title.Text = _line is { StartedAt: { } start, FinishedAt: { } end }
            ? UiText.Format("ThoughtFor", DurationText.Seconds(end - start))
            : UiText.Get("SpeakerThinking");
    }

    private void StopTicking()
    {
        if (_ticking)
        {
            _ticking = false;
            UiClock.Unsubscribe(UpdateTitle);
        }
    }

    private void RenderExpansion()
    {
        _header.IsChecked = _expanded;
        _body.IsVisible = _expanded;
        _chevron.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse(_expanded ? "rotate(90deg)" : "rotate(0deg)");
        if (_expanded)
        {
            Motion.EnterFromAbove(_body);
        }
    }
}
