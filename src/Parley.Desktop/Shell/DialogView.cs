using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Shell;

internal class DialogView<TResult> : UserControl
{
    private readonly TaskCompletionSource<TResult> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal string Title { get; set; } = string.Empty;
    internal DialogPlacement Placement { get; set; } = DialogPlacement.Center;
    internal event EventHandler? Opened;
    internal event EventHandler? Closed;

    internal DialogView()
    {
        Focusable = true;
        MaxWidth = 520;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
    }

    internal Task<TResult> ShowDialog(Window owner)
    {
        var host = owner.FindControl<DialogHost>("Dialogs") ?? throw new InvalidOperationException("Missing dialog host.");
        AutomationProperties.SetName(this, Title);
        host.Present(this);
        return _completion.Task;
    }

    internal void Activate()
    {
        Focus();
        Opened?.Invoke(this, EventArgs.Empty);
    }

    internal void Close() => Close(default!);

    internal void Close(TResult result)
    {
        if (_completion.TrySetResult(result))
        {
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }

    internal void SetLayout(Control body, Control actions, (Geometry Icon, string? Description, string Tone) header)
    {
        var glyph = new LineIcon { Data = header.Icon, Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center };
        var icon = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(10), Child = glyph,
            VerticalAlignment = VerticalAlignment.Top };
        icon.Classes.Add("dialog-icon");
        icon.Classes.Add(header.Tone);
        glyph.Classes.Add(header.Tone);
        var name = Typography.Text(Title, "heading");
        name.TextWrapping = TextWrapping.Wrap;
        var detail = Typography.Text(header.Description, "muted small");
        detail.IsVisible = !string.IsNullOrEmpty(header.Description);
        detail.TextWrapping = TextWrapping.Wrap;
        var labels = new StackPanel { Spacing = 3, Children = { name, detail } };
        var dismiss = UiText.Get("CloseDialog");
        var close = LineIcon.Button(IconGeometry.Close, dismiss);
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Click += (_, _) => Close();
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 12,
            Margin = new Thickness(20, 18, 12, 10), Children = { icon, labels, close } };
        Grid.SetColumn(labels, 1);
        Grid.SetColumn(close, 2);
        var scroll = new ScrollViewer { Content = body, Margin = new Thickness(20, 6, 20, 16) };
        var footer = new Border { Child = actions };
        footer.Classes.Add("dialog-footer");
        Grid.SetRow(scroll, 1);
        Grid.SetRow(footer, 2);
        Content = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Children = { top, scroll, footer } };
    }
}
