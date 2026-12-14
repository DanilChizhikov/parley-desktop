using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Controls.Templates;
using Parley.Desktop.Workspace;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat;

internal sealed partial class ChatPaneView : UserControl
{
    private static readonly FuncDataTemplate<BackendProfile> CompactProvider = new((profile, _) =>
        profile is null ? null : new ProviderBadge(profile.Kind));
    private static readonly FuncDataTemplate<string> CompactEffort = new((_, _) =>
        new LineIcon { Data = IconGeometry.Brain, Width = 14, Height = 14 });

    internal PendingApproval? ShownApproval { get; set; }

    public ChatPaneView()
    {
        InitializeComponent();
        LandingTitle.Text = UiText.Get("ChatLanding");
        RenderLandingTips();
        SizeChanged += (_, _) => FitInput();
        ComposerCard.SizeChanged += (_, _) => FitInput();
        ChatBanners.SizeChanged += (_, _) => FitInput();
    }

    private void FitInput()
    {
        var height = Bounds.Height - ChatBanners.Bounds.Height;
        PromptInput.MaxHeight = Math.Clamp(height * 0.3, 44, 220);
        RequestViewport.MaxHeight = Math.Clamp(height - ComposerCard.Bounds.Height - 36, 96, 440);
        Interaction.MaxHeight = RequestViewport.MaxHeight < 270 && !InteractionCard.Classes.Contains("question")
            ? double.PositiveInfinity : RequestViewport.MaxHeight;
    }

    internal void SetDensity(bool split, bool compact)
    {
        var inset = split ? 16 : 24;
        WorktreePath.IsVisible = !compact;
        WorktreeStrip.ColumnDefinitions[2].Width = compact ? new GridLength(0) : GridLength.Star;
        ComposerCard.Margin = new Thickness(inset, 0, inset, 14);
        InteractionCard.Margin = new Thickness(inset, 0, inset, 8);
        Messages.Margin = new Thickness(inset, 18, inset, 24);
        ComposerCard.Classes.Set("compact-pane", compact);
        ProviderPicker.SelectionBoxItemTemplate = compact ? CompactProvider : null;
        EffortPicker.SelectionBoxItemTemplate = compact ? CompactEffort : null;
        Grid.SetColumn(ComposerCommands, compact ? 0 : 1);
        Grid.SetRow(ComposerCommands, compact ? 1 : 0);
        Grid.SetColumnSpan(ComposerCommands, compact ? 2 : 1);
        Grid.SetColumnSpan(ComposerPickers, compact ? 2 : 1);
    }

    private void RenderLandingTips()
    {
        var primary = OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+";
        (string Key, string Text)[] tips =
        [
            ("@", UiText.Get("TipMention")),
            ("/", UiText.Get("TipCommands")),
            (primary + "K", UiText.Get("TipPalette")),
            ("⇧ Enter", UiText.Get("TipNewLine")),
            ("⇧ Tab", UiText.Get("TipPermissionMode")),
        ];
        for (var index = 0; index < tips.Length; index++)
        {
            var tip = tips[index];
            var key = new TextBlock { Text = tip.Key };
            var keycap = new Border { Child = key, HorizontalAlignment = HorizontalAlignment.Right };
            keycap.Classes.Add("keycap");
            var text = Typography.Text(tip.Text, "muted small");
            text.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
            Grid.SetColumn(text, 1);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("52,*"), ColumnSpacing = 10, Children = { keycap, text } };
            LandingTips.Children.Add(row);
        }
    }
}
