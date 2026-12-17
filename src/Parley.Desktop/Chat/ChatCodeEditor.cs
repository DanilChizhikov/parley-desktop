using Parley.Desktop.Appearance;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using AvaloniaEdit;
using AvaloniaEdit.TextMate;
using Parley.Desktop.Properties;
using Parley.Desktop.Settings;
using TextMateSharp.Grammars;

namespace Parley.Desktop.Chat;

internal sealed class ChatCodeEditor : Border
{
    private static readonly RegistryOptions Light = new(ThemeName.LightPlus);
    private static readonly RegistryOptions Dark = new(ThemeName.DarkPlus);
    private static readonly RegistryOptions Dracula = new(ThemeName.Dracula);

    private readonly TextEditor _editor;
    private readonly string _scope;
    private TextMate.Installation? _highlighting;

    private ChatCodeEditor(string source, string language, string scope)
    {
        _scope = scope;
        var lines = source.Count(character => character == '\n') + 1;
        _editor = new TextEditor
        {
            Text = source, IsReadOnly = true, ShowLineNumbers = false, Background = Brushes.Transparent,
            FontSize = 12, FontFamily = Typography.Mono, Height = Math.Clamp(lines * 17 + 5, 25, 295)
        };
        _editor.Options.EnableHyperlinks = false;
        // Without this the editor scrolls the last line up to the top, leaving an empty block below the code.
        _editor.Options.AllowScrollBelowDocument = false;
        _editor[!TextEditor.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ParleyTextBrush");
        Avalonia.Automation.AutomationProperties.SetName(_editor, UiText.Get("CodeBlock") + " · " + language);
        Child = _editor;
        AttachedToVisualTree += (_, _) => ApplyTheme();
        ActualThemeVariantChanged += (_, _) => ApplyTheme();
        DetachedFromVisualTree += (_, _) => ReleaseHighlighting();
    }

    internal static ChatCodeEditor? Create(string source, string language)
    {
        if (source.Length is 0 or > 50_000)
        {
            return null;
        }

        var extension = language.ToLowerInvariant() switch
        {
            "csharp" or "c#" => "cs",
            "javascript" => "js",
            "typescript" => "ts",
            "python" => "py",
            "ruby" => "rb",
            "rust" => "rs",
            "shell" or "bash" or "zsh" => "sh",
            "powershell" => "ps1",
            "markdown" => "md",
            var name => name,
        };
        var info = Light.GetLanguageByExtension("." + extension.TrimStart('.'));
        if (info is null)
        {
            return null;
        }

        var scope = Light.GetScopeByLanguageId(info.Id);
        return string.IsNullOrEmpty(scope) ? null : new ChatCodeEditor(source, language, scope);
    }

    private void ApplyTheme()
    {
        ReleaseHighlighting();
        if (TopLevel.GetTopLevel(this) is null)
        {
            return;
        }

        var grammar = ActualThemeVariant == DesktopThemes.Dracula ? Dracula : ActualThemeVariant == ThemeVariant.Dark ? Dark : Light;
        _highlighting = _editor.InstallTextMate(grammar);
        _highlighting.SetGrammar(_scope);
    }

    private void ReleaseHighlighting()
    {
        _highlighting?.Dispose();
        _highlighting = null;
    }
}
