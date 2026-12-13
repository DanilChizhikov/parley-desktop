using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Parley.Desktop.Appearance;

namespace Parley.Desktop.Shell;

internal sealed class DialogHost : Grid
{
    private readonly Stack<Action> _dismiss = new();

    internal bool IsOpen => _dismiss.Count > 0;

    public DialogHost()
    {
        IsVisible = false;
        KeyDown += (_, args) =>
        {
            if (!args.Handled && args.Key == Key.Escape)
            {
                args.Handled = true;
                Dismiss();
            }
        };
    }

    internal void Dismiss()
    {
        if (_dismiss.TryPeek(out var close))
        {
            close();
        }
    }

    internal void Present<TResult>(DialogView<TResult> view)
    {
        var focus = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        var previous = Children.LastOrDefault();
        if (previous is not null)
        {
            previous.IsVisible = false;
        }

        var scrim = new Border();
        scrim.Classes.Add("dialog-scrim");
        var card = new Border
        {
            Child = view, MaxWidth = view.MaxWidth, MaxHeight = view.MaxHeight,
            VerticalAlignment = double.IsFinite(view.MaxHeight) ? VerticalAlignment.Stretch :
                view.Placement == DialogPlacement.Center ? VerticalAlignment.Center : VerticalAlignment.Top
        };
        card.Classes.Add("dialog-card");
        KeyboardNavigation.SetTabNavigation(card, KeyboardNavigationMode.Cycle);
        var layer = new Grid { Children = { scrim, card } };
        layer.SizeChanged += (_, args) =>
        {
            var top = TopInset(view.Placement, args.NewSize.Width);
            card.Margin = new Thickness(24, Math.Min(top, args.NewSize.Height * 0.4), 24, 24);
        };
        scrim.PointerPressed += (_, args) =>
        {
            args.Handled = true;
            view.Close();
        };
        Action dismiss = view.Close;
        _dismiss.Push(dismiss);
        view.Closed += (_, _) =>
        {
            while (_dismiss.TryPeek(out var nested) && nested != dismiss)
            {
                nested();
            }
            _dismiss.Pop();
            Children.Remove(layer);
            card.Child = null;
            IsVisible = IsOpen;
            if (previous is not null)
            {
                previous.IsVisible = true;
            }
            focus?.Focus();
        };
        Children.Add(layer);
        IsVisible = true;
        Motion.FadeScrim(scrim);
        Motion.OpenDialog(card);
        view.Activate();
    }

    internal static double TopInset(DialogPlacement placement, double width) => placement switch
    {
        DialogPlacement.Palette => width * 0.12,
        DialogPlacement.Top => 64,
        _ => 24
    };
}
