using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Shell;

internal sealed class StatusBar : UserControl
{
    private readonly Border _dot = new();
    private readonly TextBlock _status = new();
    private readonly TextBlock _account = new() { IsVisible = false, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis, MaxWidth = 220 };
    private readonly TextBlock _location = new() { TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
    private readonly TextBlock _tokens = new();
    private readonly TextBlock _context = new();
    private readonly ProviderBadge _provider = new(BackendKind.None, small: true);
    private readonly TextBlock _version = new();
    private readonly Button _usage = new();
    private readonly StackPanel _limits = new() { Spacing = 2, Orientation = Orientation.Horizontal };
    private readonly Border _accountDivider = Divider();
    private readonly Border _locationDivider = Divider();

    internal string VersionLabel => _version.Text ?? UiText.Get("AppName");

    internal event Action? UsageRequested;

    private IReadOnlyList<ProviderLimitSummary> _shown = [];

    public StatusBar()
    {
        _dot.Classes.Add("status-dot");
        _location.Classes.Add("mono");
        _tokens.Classes.Add("mono");
        _location.FontSize = Typography.Caption;
        var state = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { _dot, _status } };
        var leftItems = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center,
            Children = { state, _accountDivider, _provider, _account, _locationDivider }
        };
        var left = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 6,
            ClipToBounds = true, Children = { leftItems, _location } };
        Grid.SetColumn(_location, 1);
        var usageContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _tokens, _context } };
        _usage.Content = usageContent;
        _usage.Click += (_, _) => UsageRequested?.Invoke();
        var version = typeof(StatusBar).Assembly.GetName().Version;
        _version.Text = version is null ? UiText.Get("AppName") : $"{UiText.Get("AppName")} {version.ToString(3)}";
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center,
            Children = { _limits, _usage, _version } };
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
        _version.IsVisible = model is null || model.Provider == BackendKind.None;
        _status.Text = model?.StatusText ?? UiText.Get("StatusBarNoChat");
        var status = model?.Status ?? ProjectStatus.None;
        _dot.Classes.Set("done", status == ProjectStatus.Idle);
        _dot.Classes.Set("working", status == ProjectStatus.Running);
        _dot.Classes.Set("warning", status is ProjectStatus.NeedsInput or ProjectStatus.Stalled or ProjectStatus.RateLimited);
        _dot.Classes.Set("danger", status == ProjectStatus.Error);
        _account.Text = model?.Account;
        _account.IsVisible = !string.IsNullOrEmpty(model?.Account);
        _provider.Show(model?.Provider ?? BackendKind.None);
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
        RenderLimits(model?.Limits ?? []);
    }

    private void RenderLimits(IReadOnlyList<ProviderLimitSummary> limits)
    {
        if (_shown.SequenceEqual(limits))
        {
            return;
        }
        _shown = limits;
        _limits.Children.Clear();
        for (var index = 0; index < limits.Count; index++)
        {
            var limit = limits[index];
            var used = new Border { Width = 34 * limit.Used, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2) };
            used.Classes.Add(limit.Used >= 0.9 ? "working" : "session-limit-fill");
            var bar = new Border { Width = 34, Height = 3, VerticalAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(2), Child = used };
            bar.Classes.Add("session-limit-track");
            var summary = Typography.Text(limit.Text, "caption");
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5,
                Children = { new ProviderBadge(limit.Kind, small: true), bar, summary } };
            var button = new Button { Content = content };
            button.Classes.Add("quiet");
            var provider = UiText.Get("Backend" + limit.Kind);
            LineIcon.Label(button, $"{provider} · {limit.Text}");
            button.Click += (_, _) => UsageRequested?.Invoke();
            _limits.Children.Add(button);
        }
    }

    private static Border Divider()
    {
        var divider = new Border { Width = 1, Height = 12, VerticalAlignment = VerticalAlignment.Center };
        divider[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ParleyBorderBrush");
        return divider;
    }
}
