using Avalonia;
using Parley.Core;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Controls.Templates;
using Parley.Desktop.Workspace;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat;

internal sealed partial class ChatPaneView : UserControl
{
    internal static readonly FuncDataTemplate<BackendProfile> ProviderTemplate = new((profile, _) =>
    {
        if (profile is null)
        {
            return null;
        }

        var badge = new ProviderBadge(profile.Kind);
        var name = Typography.Text(profile.DisplayName, "small provider-name");
        name.VerticalAlignment = VerticalAlignment.Center;
        name.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
        name.TextWrapping = Avalonia.Media.TextWrapping.NoWrap;
        Grid.SetColumn(name, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 5, Children = { badge, name } };
    });

    private static readonly FuncDataTemplate<BackendProfile> CompactProvider = new((profile, _) =>
        profile is null ? null : new ProviderBadge(profile.Kind));
    private static readonly FuncDataTemplate<PermissionMode> CompactMode = new((mode, _) =>
        new LineIcon { Data = ModeIcon(mode), Width = 14, Height = 14 });
    private readonly LineIcon _branch = new() { Data = IconGeometry.GitBranch, Width = 14, Height = 14 };

    internal TranscriptPosition Position { get; }
    internal PendingApproval? ShownApproval { get; set; }
    internal bool LeadControlAvailable { get; set; } = true;
    private PlanningStyle _planning;
    private FuncDataTemplate<PermissionMode>? _planningLabel;
    private FuncDataTemplate<PermissionMode>? _planningIcon;

    public ChatPaneView()
    {
        InitializeComponent();
        Position = new TranscriptPosition(TranscriptScroll);
        _ = new DraftColorizer(PromptInput);
        PromptArea.PointerPressed += (_, args) =>
        {
            if (args.Source == PromptArea)
            {
                PromptInput.Focus();
            }
        };
        ComposerCommands.SizeChanged += (_, _) => FitProvider();
        UseWorktree.SizeChanged += (_, _) => FitProvider();
        LandingTitle.Text = UiText.Get("ChatLanding");
        RenderLandingTips();
        SizeChanged += (_, _) => FitInput();
        ComposerCard.SizeChanged += (_, _) =>
        {
            FitInput();
            FitToolbar();
        };
        OutboxCard.SizeChanged += (_, _) => FitInput();
        DetachedFromVisualTree += (_, _) => StopWaiting();
        ChatBanners.SizeChanged += (_, _) => FitInput();
    }

    private void FitInput()
    {
        var height = Bounds.Height - ChatBanners.Bounds.Height;
        PromptInput.MaxHeight = Math.Clamp(height * 0.3, 44, 220);
        RequestViewport.MaxHeight = Math.Clamp(height - ComposerCard.Bounds.Height - (OutboxCard.IsVisible ? OutboxCard.Bounds.Height + 8 : 0) - 36, 96, 440);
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
        TranscriptBody.Margin = new Thickness(inset, 18, inset, 24);
        OutboxCard.Margin = new Thickness(inset, 0, inset, 8);
        ComposerCard.Classes.Set("compact-pane", compact);
        FitToolbar();
    }

    internal static Avalonia.Media.Geometry ModeIcon(PermissionMode mode) => mode switch
    {
        PermissionMode.AcceptEdits => IconGeometry.Pencil,
        PermissionMode.Plan => IconGeometry.ClipboardList,
        PermissionMode.Auto => IconGeometry.Sparkles,
        PermissionMode.BypassPermissions => IconGeometry.ShieldAlert,
        PermissionMode.DontAsk => IconGeometry.Shield,
        _ => IconGeometry.Hand
    };

    internal void ShowModel(BackendProfile profile, string name, bool supportsEffort)
    {
        ModelName.Text = name;
        var persistent = supportsEffort && profile.Persistent;
        PersistentClock.IsVisible = persistent;
        EffortName.Classes.Set("persistent", persistent);
        EffortName.Text = persistent ? UiText.Get("Persistent") :
            supportsEffort ? "· " + ModelChoice.Label(profile.Effort, profile.Kind) : null;
        var description = supportsEffort ? $"{name} {EffortName.Text}" : name;
        if (profile.Ultracode)
        {
            description += " · " + UiText.Get("Ultracode");
        }
        LineIcon.Label(ModelPicker, description);
        FitToolbar();
    }

    internal void ShowPlanning(PlanningStyle style)
    {
        if (_planning == style)
            return;

        _planning = style;
        _planningLabel = null;
        _planningIcon = null;
        if (style != PlanningStyle.None)
        {
            var title = UiText.Get("Mode" + PlanningModes.Key(style));
            var geometry = PlanningModes.Icon(style);
            _planningIcon = new FuncDataTemplate<PermissionMode>((_, _) =>
                new LineIcon { Data = geometry, Width = 14, Height = 14 });
            _planningLabel = new FuncDataTemplate<PermissionMode>((_, _) =>
            {
                var icon = new LineIcon { Data = geometry, Width = 14, Height = 14 };
                var label = Typography.Text(title, "small");
                label.VerticalAlignment = VerticalAlignment.Center;
                return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { icon, label } };
            });
        }
        FitToolbar();
    }

    private void FitToolbar()
    {
        var width = ComposerCard.Bounds.Width;
        var tiny = width < 360;
        var compact = width < 510 || _planning != PlanningStyle.None && width < 630;
        ComposerCard.Padding = new Thickness(tiny ? 4 : 8, 8);
        AttachButton.Classes.Set("compact", tiny);
        ComposerOptionsButton.Classes.Set("compact", tiny);
        LeadAgentButton.IsVisible = LeadControlAvailable && width >= 610;
        LeadAgentItem.IsVisible = LeadControlAvailable;
        ForceStopButton.Classes.Set("compact", tiny);
        ModelPicker.MaxWidth = tiny ? 28 : Math.Clamp(width - (LeadAgentButton.IsVisible ? 448 : 420), 104, 230);
        ModePicker.MaxWidth = _planning == PlanningStyle.None ? 116 : 168;
        ModePicker.SelectionBoxItemTemplate = compact ? _planningIcon ?? CompactMode : _planningLabel;
        ModePicker.Classes.Set("compact-picker", compact);
        ModelPicker.Padding = new Thickness(tiny ? 6 : 5, 0);
        ModelContent.ColumnSpacing = width < 430 ? 0 : 5;
        ModelName.IsVisible = !tiny;
        ModelIcon.IsVisible = tiny && !PersistentClock.IsVisible;
        ModelArrow.IsVisible = width >= 440;
        EffortName.IsVisible = width >= 430 && EffortName.Text != null;
        CancelTurnLabel.IsVisible = width >= 610;
        CancelTurnButton.Padding = new Thickness(compact ? 4 : 8, 0);
        CancelTurnButton.MinWidth = compact ? 22 : 28;
        UseWorktree.Content = width < 560 ? _branch : UiText.Get("Worktree");
        ComposerCommands.Spacing = tiny ? 0 : 2;
        ComposerPickers.ColumnSpacing = tiny ? 0 : 2;
        UsageStatusButton.IsVisible = width >= 510;
        FitProvider();
        var provider = ProviderPicker.SelectedItem as BackendProfile;
        ToolTip.SetTip(ProviderPicker, provider?.DisplayName);
        if (ModePicker.SelectedItem is PermissionMode mode)
        {
            var key = mode == PermissionMode.Plan ? PlanningModes.Key(_planning) : mode.ToString();
            var title = UiText.Get("Mode" + key);
            ToolTip.SetTip(ModePicker, title);
        }
    }

    private void FitProvider()
    {
        var width = ComposerCard.Bounds.Width;
        var remaining = width - ComposerCommands.Bounds.Width - UseWorktree.DesiredSize.Width;
        var compact = width < 360 || width < 510 && remaining < 305;
        ProviderPicker.SelectionBoxItemTemplate = compact ? CompactProvider : null;
        ProviderPicker.Classes.Set("compact-picker", compact);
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
