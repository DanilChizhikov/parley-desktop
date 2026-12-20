using Avalonia.Input;
using AvaloniaEdit;

namespace Parley.Desktop.Chat;

internal sealed class DraftEditor : TextEditor
{
    protected override Type StyleKeyOverride => typeof(TextEditor);

    public new bool Focus(NavigationMethod method = NavigationMethod.Unspecified, KeyModifiers keyModifiers = KeyModifiers.None) =>
        TextArea.Focus(method, keyModifiers);
}
