using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Shell;

internal sealed class CaptionButtons : UserControl
{
    private static readonly Geometry MinimizeGlyph = Geometry.Parse("M0,5 H10");
    private static readonly Geometry MaximizeGlyph = Geometry.Parse("M0.5,0.5 H9.5 V9.5 H0.5 Z");
    private static readonly Geometry RestoreGlyph = Geometry.Parse("M2.5,0.5 H9.5 V7.5 M0.5,2.5 H7.5 V9.5 H0.5 Z");
    private static readonly Geometry CloseGlyph = Geometry.Parse("M0,0 L10,10 M10,0 L0,10");

    private readonly Button _minimize;
    private readonly Button _maximize;
    private readonly Button _close;
    private readonly Avalonia.Controls.Shapes.Path _maximizeGlyph;
    private Window? _window;

    public CaptionButtons()
    {
        _minimize = Create(MinimizeGlyph, "WindowMinimize");
        _maximizeGlyph = Glyph(MaximizeGlyph);
        _maximize = Create(_maximizeGlyph, "WindowMaximize");
        _close = Create(CloseGlyph, "WindowClose");
        _close.Classes.Add("close");
        _minimize.Click += (_, _) => SetState(WindowState.Minimized);
        _maximize.Click += (_, _) => SetState(_window?.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        _close.Click += (_, _) => _window?.Close();
        Content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Children = { _minimize, _maximize, _close } };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs args)
    {
        base.OnAttachedToVisualTree(args);
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window is not null)
        {
            _window.PropertyChanged += OnWindowPropertyChanged;
            UpdateMaximize();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs args)
    {
        base.OnDetachedFromVisualTree(args);
        if (_window is not null)
        {
            _window.PropertyChanged -= OnWindowPropertyChanged;
        }

        _window = null;
    }

    private static Avalonia.Controls.Shapes.Path Glyph(Geometry geometry)
    {
        return new Avalonia.Controls.Shapes.Path { Data = geometry, StrokeThickness = 1, Width = 10, Height = 10 };
    }

    private static Button Create(Geometry geometry, string label)
    {
        var glyph = Glyph(geometry);
        return Create(glyph, label);
    }

    private static Button Create(Avalonia.Controls.Shapes.Path glyph, string label)
    {
        var button = new Button { Content = glyph, Focusable = false };
        button.Classes.Add("caption-button");
        var stroke = button.GetObservable(ForegroundProperty);
        glyph.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, stroke);
        var text = UiText.Get(label);
        LineIcon.Label(button, text);
        WindowDecorationProperties.SetElementRole(button, WindowDecorationsElementRole.User);
        return button;
    }

    private void SetState(WindowState state)
    {
        if (_window is not null)
        {
            _window.WindowState = state;
        }
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property == Window.WindowStateProperty)
        {
            UpdateMaximize();
        }
    }

    private void UpdateMaximize()
    {
        var maximized = _window?.WindowState == WindowState.Maximized;
        _maximizeGlyph.Data = maximized ? RestoreGlyph : MaximizeGlyph;
        var label = UiText.Get(maximized ? "WindowRestore" : "WindowMaximize");
        LineIcon.Label(_maximize, label);
    }
}
