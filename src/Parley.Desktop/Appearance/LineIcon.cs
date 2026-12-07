using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace Parley.Desktop.Appearance;

public sealed class LineIcon : TemplatedControl
{
    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<LineIcon, Geometry?>(nameof(Data));

    public static readonly StyledProperty<double> StrokeWidthProperty =
        AvaloniaProperty.Register<LineIcon, double>(nameof(StrokeWidth), 1.75);

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public double StrokeWidth
    {
        get => GetValue(StrokeWidthProperty);
        set => SetValue(StrokeWidthProperty, value);
    }

    internal static void Label(Control control, string label)
    {
        ToolTip.SetTip(control, label);
        AutomationProperties.SetName(control, label);
    }

    internal static Button Button(Geometry icon, string label)
    {
        var glyph = new LineIcon { Data = icon };
        var button = new Button { Content = glyph };
        button.Classes.Add("quiet");
        button.Classes.Add("icon");
        button.Classes.Add("subtle");
        Label(button, label);
        return button;
    }

    internal static Button CompactButton(Geometry icon, string label)
    {
        var button = Button(icon, label);
        button.Classes.Add("compact");
        return button;
    }
}
