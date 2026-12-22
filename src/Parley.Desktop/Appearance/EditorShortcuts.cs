using Avalonia.Input;
using Avalonia.Interactivity;
using AvaloniaEdit;
using AvaloniaEdit.Editing;

namespace Parley.Desktop.Appearance;

internal static class EditorShortcuts
{
    internal static void Bind(TextEditor editor)
    {
        if (OperatingSystem.IsMacOS())
        {
            editor.TextArea.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        }
    }

    private static void OnKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Back || args.KeyModifiers != KeyModifiers.Alt || sender is not TextArea area)
        {
            return;
        }

        var command = EditingCommands.DeletePreviousWord;
        if (command.CanExecute(null, area))
        {
            args.Handled = true;
            command.Execute(null, area);
        }
    }
}
