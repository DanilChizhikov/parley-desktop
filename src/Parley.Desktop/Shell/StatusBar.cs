using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Shell;

internal sealed class StatusBar : UserControl
{
    private readonly Border _dot = new();
    private readonly TextBlock _status = new();
    private readonly TextBlock _account = new() { IsVisible = false, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis, MaxWidth = 220 };
    private readonly TextBlock _location = new() { TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
    private readonly TextBlock _tokens = new();
    private readonly TextBlock _context = new();
    private readonly Button _usage = new();
    private readonly Button _limits = new();
    private readonly UsageLimitRing _ring = new() { Width = 13, Height = 13 };
    private readonly Border _accountDivider = Divider();
    private readonly Border _locationDivider = Divider();

    internal UsageLimitRing Ring => _ring;

    internal Button LimitsButton => _limits;

    internal event Action? UsageRequested;
    internal event Action? LimitsRequested;

    public StatusBar()
    {
        _dot.Classes.Add("status-dot");
        _location.Classes.Add("mono");
        _location.FontSize = Typography.Caption;
        var state = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { _dot, _status } };
        var left = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center,
            Children = { state, _accountDivider, _account, _locationDivider, _location }
        };
        var usageContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _tokens, _context } };
        _usage.Content = usageContent;
        _usage.Click += (_, _) => UsageRequested?.Invoke();
        _limits.Content = _ring;
        _limits.Width = 22;
        _limits.Padding = new Thickness(0);
        _limits.HorizontalContentAlignment = HorizontalAlignment.Center;
        _limits.IsVisible = false;
        _limits.Click += (_, _) => LimitsRequested?.Invoke();
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { _usage, _limits } };
        var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 16 };
        Grid.SetColumn(right, 1);
        layout.Children.Add(left);
        layout.Children.Add(right);
        var bar = new Border { Child = layout };
        bar.Classes.Add("status-bar");
        Content = bar;
        Show(null);
    }

    internal void Show(StatusBarModel? model)
    {
        _dot.IsVisible = model is not null;
        _status.Text = model?.StatusText ?? UiText.Get("StatusBarNoChat");
        var status = model?.Status ?? ProjectStatus.None;
        _dot.Classes.Set("success", status == ProjectStatus.Idle);
        _dot.Classes.Set("info", status == ProjectStatus.Running);
        _dot.Classes.Set("pulse", status == ProjectStatus.Running);
        _dot.Classes.Set("warning", status is ProjectStatus.NeedsInput or ProjectStatus.Stalled or ProjectStatus.RateLimited);
        _dot.Classes.Set("danger", status == ProjectStatus.Error);
        _account.Text = model?.Account;
        _account.IsVisible = !string.IsNullOrEmpty(model?.Account);
        _accountDivider.IsVisible = _account.IsVisible;
        _location.Text = model?.Location;
        _location.IsVisible = !string.IsNullOrEmpty(model?.Location);
        _locationDivider.IsVisible = _location.IsVisible;
        ToolTip.SetTip(_location, model?.Location);
        _tokens.Text = model?.Tokens;
        _tokens.IsVisible = !string.IsNullOrEmpty(model?.Tokens);
        _context.Text = model?.Context;
        _context.IsVisible = !string.IsNullOrEmpty(model?.Context);
        _context.Classes.Set("warning", model?.ContextWarning == true);
        _usage.IsVisible = _tokens.IsVisible || _context.IsVisible;
        ToolTip.SetTip(_usage, model?.Details);
        Avalonia.Automation.AutomationProperties.SetName(_usage, model?.Details ?? UiText.Get("DetailsUsage"));
    }

    private static Border Divider()
    {
        var divider = new Border { Width = 1, Height = 12, VerticalAlignment = VerticalAlignment.Center };
        divider[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ParleyBorderBrush");
        return divider;
    }
}
