using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat;

internal sealed partial class ChatPaneView
{
    private readonly List<(PendingMessage Item, bool Sending, bool Failed, bool Unconfirmed)> _shownPending = [];
    private DispatcherTimer? _dotTimer;
    private long _dotStart;
    private DateTimeOffset _waitingSince;
    private bool _canDeliver;
    private bool _showLabels;

    internal void UpdateActivity(ProjectChat? chat, bool reasoning, Action<PendingMessage> send)
    {
        var last = chat?.Transcript.Lines.LastOrDefault();
        var wait = chat is { IsRunning: true, Approval: null, Status: ProjectStatus.Running } &&
            last is not { IsLive: true, Tool: not null } &&
            !(reasoning && last is { Label: "SpeakerThinking", IsLive: true });
        if (wait)
        {
            _waitingSince = chat!.StartedAt;
            if (!Waiting.IsVisible)
            {
                Waiting.IsVisible = true;
                Tick();
                UiClock.Subscribe(Tick);
                if (!Motion.Reduced)
                {
                    _dotStart = Environment.TickCount64;
                    AnimateDots(this, EventArgs.Empty);
                    var interval = TimeSpan.FromMilliseconds(16);
                    _dotTimer = new DispatcherTimer(interval, DispatcherPriority.Render, AnimateDots);
                    _dotTimer.Start();
                }
            }
        }
        else
        {
            StopWaiting();
        }

        var items = chat?.Outbox.Items;
        OutboxCard.IsVisible = items is { Count: > 0 };
        OutboxScroll.MaxHeight = chat?.Approval is null ? 114 : 38;
        if (chat == null || items == null || items.Count == 0)
        {
            _shownPending.Clear();
            PendingRows.Children.Clear();
            return;
        }

        var canDeliver = chat is { CanCompose: true, Approval: null, HasPendingResponseReview: false } && !items.Any(item => item.Sending);
        var labels = Bounds.Width > 460;
        if (_canDeliver == canDeliver && _showLabels == labels && Matches(items))
        {
            return;
        }

        _canDeliver = canDeliver;
        _showLabels = labels;
        _shownPending.Clear();
        PendingRows.Children.Clear();
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            _shownPending.Add((item, item.Sending, item.Failed, item.Unconfirmed));
            var row = MessageRow(item, () => send(item), () => chat.RemoveMessage(item));
            PendingRows.Children.Add(row);
        }
    }

    internal static double ThinkingPulse(long elapsed, int index)
    {
        var phase = Math.Max(0, elapsed - index * 150) % 1200;
        return phase < 780 ? (1 - Math.Cos(phase * Math.Tau / 780)) / 2 : 0;
    }

    private bool Matches(List<PendingMessage> items)
    {
        if (items.Count != _shownPending.Count)
        {
            return false;
        }
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (_shownPending[i] != (item, item.Sending, item.Failed, item.Unconfirmed))
            {
                return false;
            }
        }
        return true;
    }

    private Grid MessageRow(PendingMessage item, Action send, Action remove)
    {
        var state = UiText.Get(item.Unconfirmed ? "Unconfirmed" : item.Failed ? "NotSent" : "PendingQueued");
        var warning = item.Failed || item.Unconfirmed;
        var icon = new LineIcon { Data = warning ? IconGeometry.TriangleAlert : IconGeometry.Clock, Width = 14, Height = 14 };
        icon.Classes.Add(warning ? "danger" : "muted");
        LineIcon.Label(icon, state);
        var label = Typography.Text(state, warning ? "small danger" : "small muted");
        label.IsVisible = _showLabels;
        var prompt = item.Submission.Prompt;
        var files = item.Submission.Attachments;
        var names = string.Join(", ", files.Select(file => file.Name));
        var summary = Typography.Text(string.IsNullOrWhiteSpace(prompt) ? names : prompt.ReplaceLineEndings(" "), "small");
        summary.TextTrimming = TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(summary, prompt.Length > 500 ? prompt[..500] + "…" : prompt);
        var attached = Typography.Text($"📎 {files.Count}", "small muted");
        attached.IsVisible = files.Count != 0;
        ToolTip.SetTip(attached, names);
        var submit = new Button { Content = item.Sending ? "…" : UiText.Get("Send"), IsEnabled = _canDeliver };
        submit.Classes.Add("small");
        submit.Click += (_, _) => send();
        var discard = LineIcon.CompactButton(IconGeometry.Close, UiText.Get("RemoveMessage"));
        discard.IsEnabled = !item.Sending;
        discard.Click += (_, _) => remove();
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto,Auto"),
            ColumnSpacing = 6, Height = 38, Margin = new Thickness(10, 0, 6, 0)
        };
        Control[] controls = [icon, label, summary, attached, submit, discard];
        for (var i = 0; i < controls.Length; i++)
        {
            controls[i].VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(controls[i], i);
            row.Children.Add(controls[i]);
        }
        return row;
    }

    private void Tick()
    {
        var elapsed = DurationText.Seconds(DateTimeOffset.UtcNow - _waitingSince);
        WaitingTitle.Text = UiText.Format("ThinkingFor", elapsed);
    }

    private void AnimateDots(object? sender, EventArgs args)
    {
        if (!ThinkingDots.IsEffectivelyVisible)
        {
            return;
        }

        var elapsed = Environment.TickCount64 - _dotStart;
        for (var i = 0; i < ThinkingDots.Children.Count; i++)
        {
            var dot = ThinkingDots.Children[i];
            if (dot.RenderTransform is not TranslateTransform transform)
            {
                transform = new TranslateTransform();
                dot.RenderTransform = transform;
            }
            var pulse = ThinkingPulse(elapsed, i);
            dot.Opacity = 0.4 + 0.6 * pulse;
            transform.Y = -2 * pulse;
        }
    }

    private void StopWaiting()
    {
        if (Waiting.IsVisible)
        {
            UiClock.Unsubscribe(Tick);
            _dotTimer?.Stop();
            _dotTimer = null;
            Waiting.IsVisible = false;
        }
    }
}
