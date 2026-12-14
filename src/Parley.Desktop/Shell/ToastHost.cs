using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Shell;

internal sealed class ToastHost : UserControl
{
    private const int MaximumToasts = 3;

    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(4.2);
    private static readonly TimeSpan ActionLifetime = TimeSpan.FromSeconds(7);

    private readonly StackPanel _stack = new() { Spacing = 8, VerticalAlignment = VerticalAlignment.Bottom };

    public ToastHost()
    {
        Content = _stack;
        IsHitTestVisible = true;
    }

    internal void Show(Toast toast)
    {
        var card = Build(toast);
        _stack.Children.Add(card);
        while (_stack.Children.Count > MaximumToasts)
        {
            _stack.Children.RemoveAt(0);
        }

        Motion.EnterFromRight(card);
        DispatcherTimer.RunOnce(() => Dismiss(card), toast.Action is null ? Lifetime : ActionLifetime);
    }

    private static Geometry Icon(ToastLevel level) => level switch
    {
        ToastLevel.Success => IconGeometry.CircleCheck,
        ToastLevel.Warning => IconGeometry.TriangleAlert,
        ToastLevel.Error => IconGeometry.CircleAlert,
        _ => IconGeometry.Info,
    };

    private static string IconClass(ToastLevel level) => level switch
    {
        ToastLevel.Success => "success",
        ToastLevel.Warning => "warning",
        ToastLevel.Error => "danger",
        _ => "info",
    };

    private Border Build(Toast toast)
    {
        var icon = new LineIcon { Data = Icon(toast.Level), Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        icon.Classes.Add(IconClass(toast.Level));
        var title = new TextBlock { Text = toast.Title, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
        var text = new StackPanel { Spacing = 2, Children = { title } };
        if (!string.IsNullOrWhiteSpace(toast.Message))
        {
            var message = new TextBlock { Text = toast.Message, TextWrapping = TextWrapping.Wrap };
            message.Classes.Add("small");
            message.Classes.Add("muted");
            text.Children.Add(message);
        }

        var close = LineIcon.CompactButton(IconGeometry.Close, UiText.Get("Dismiss"));
        close.VerticalAlignment = VerticalAlignment.Top;
        var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 10 };
        Grid.SetColumn(text, 1);
        Grid.SetColumn(close, 3);
        layout.Children.Add(icon);
        layout.Children.Add(text);
        layout.Children.Add(close);
        var card = new Border { Child = layout };
        card.Classes.Add("toast");
        close.Click += (_, _) => Dismiss(card);
        if (toast.ActionLabel is { } actionLabel && toast.Action is { } action)
        {
            var button = new Button { Content = actionLabel, VerticalAlignment = VerticalAlignment.Center };
            button.Classes.Add("small");
            button.Click += (_, _) =>
            {
                action();
                Dismiss(card);
            };
            Grid.SetColumn(button, 2);
            layout.Children.Add(button);
        }

        return card;
    }

    private void Dismiss(Border card)
    {
        if (!_stack.Children.Contains(card))
        {
            return;
        }

        if (Motion.Reduced)
        {
            _stack.Children.Remove(card);
            return;
        }

        var fade = new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(150) };
        card.Transitions = [fade];
        card.Opacity = 0;
        DispatcherTimer.RunOnce(() => _stack.Children.Remove(card), TimeSpan.FromMilliseconds(160));
    }
}
