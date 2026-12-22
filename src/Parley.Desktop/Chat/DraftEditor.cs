using Avalonia.Input;
using AvaloniaEdit;
using Parley.Desktop.Appearance;

namespace Parley.Desktop.Chat;

internal sealed class DraftEditor : TextEditor
{
    protected override Type StyleKeyOverride => typeof(TextEditor);

    public DraftEditor()
    {
        EditorShortcuts.Bind(this);
    }

    public new bool Focus(NavigationMethod method = NavigationMethod.Unspecified, KeyModifiers keyModifiers = KeyModifiers.None) =>
        TextArea.Focus(method, keyModifiers);
}
