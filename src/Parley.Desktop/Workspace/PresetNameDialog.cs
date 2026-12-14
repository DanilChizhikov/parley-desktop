using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Shell;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Workspace;

internal static class PresetNameDialog
{
    internal static async Task<string?> ShowAsync(Window owner, (string Title, string? Name) text, Func<string, string?> validate)
    {
        var dialog = new DialogView<string?> { Title = text.Title };
        var input = new TextBox { Text = text.Name, PlaceholderText = UiText.Get("PresetName") };
        var error = new TextBlock { IsVisible = false, TextWrapping = TextWrapping.Wrap };
        error.Classes.Add("danger");
        error.Classes.Add("small");
        var cancel = new Button { Content = UiText.Get("CancelAction"), IsCancel = true };
        cancel.Classes.Add("quiet");
        var save = new Button { Content = UiText.Get("Save"), IsDefault = true };
        save.Classes.Add("primary");
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
            Margin = new Thickness(0, 6, 0, 0), Children = { cancel, save }
        };
        var fields = new StackPanel { Spacing = 10, Children = { input, error } };
        dialog.SetLayout(fields, buttons, (IconGeometry.Layers, null, "muted"));
        cancel.Click += (_, _) => dialog.Close(null);
        save.Click += (_, _) =>
        {
            var name = input.Text?.Trim() ?? string.Empty;
            if (validate(name) is { } problem)
            {
                error.Text = UiText.Get(problem);
                error.IsVisible = true;
                input.Classes.Add("invalid");
                input.Focus();
                return;
            }

            dialog.Close(name);
        };
        input.TextChanged += (_, _) =>
        {
            error.IsVisible = false;
            input.Classes.Remove("invalid");
        };
        dialog.Opened += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };
        return await dialog.ShowDialog(owner);
    }
}
