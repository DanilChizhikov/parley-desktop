using Avalonia.Controls;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private ChatPaneView ChatPane => ActiveChatPane;
    private Border WorktreeBar => ActiveChatPane.WorktreeBar;
    private StackPanel AutoMergeOptions => ActiveChatPane.AutoMergeOptions;
    private TextBlock AutoMergeLabel => ActiveChatPane.AutoMergeLabel;
    private ComboBox AutoMergePicker => ActiveChatPane.AutoMergePicker;
    private Button ReviewWorktreeButton => ActiveChatPane.ReviewWorktreeButton;
    private Border ReviewChangeBadge => ActiveChatPane.ReviewChangeBadge;
    private TextBlock ReviewChangeCount => ActiveChatPane.ReviewChangeCount;
    private Button OpenWorktreeButton => ActiveChatPane.OpenWorktreeButton;
    private Button RemoveWorktreeButton => ActiveChatPane.RemoveWorktreeButton;
    private StackPanel ChatBannerHost => ActiveChatPane.ChatBannerHost;
    private Button DelegationBarButton => ActiveChatPane.DelegationBarButton;
    private ScrollViewer TranscriptScroll => ActiveChatPane.TranscriptScroll;
    private StackPanel Messages => ActiveChatPane.Messages;
    private Button JumpToLatestButton => ActiveChatPane.JumpToLatestButton;
    private Border InteractionCard => ActiveChatPane.InteractionCard;
    private Grid Interaction => ActiveChatPane.Interaction;
    private Border ComposerSuggestionsPanel => ActiveChatPane.ComposerSuggestionsPanel;
    private StackPanel ComposerSuggestions => ActiveChatPane.ComposerSuggestions;
    private Border ComposerCard => ActiveChatPane.ComposerCard;
    private WrapPanel AttachmentList => ActiveChatPane.AttachmentList;
    private Border PreparedContextBar => ActiveChatPane.PreparedContextBar;
    private TextBlock PreparedContextLabel => ActiveChatPane.PreparedContextLabel;
    private Button RemovePreparedContext => ActiveChatPane.RemovePreparedContext;
    private TextBox PromptInput => ActiveChatPane.PromptInput;
    private Grid ManualModelPanel => ActiveChatPane.ManualModelPanel;
    private TextBox ManualModelInput => ActiveChatPane.ManualModelInput;
    private Button SaveManualModelButton => ActiveChatPane.SaveManualModelButton;
    private Button CloseManualModelButton => ActiveChatPane.CloseManualModelButton;
    private Button AttachButton => ActiveChatPane.AttachButton;
    private ComboBox ProviderPicker => ActiveChatPane.ProviderPicker;
    private ComboBox ModelPicker => ActiveChatPane.ModelPicker;
    private ComboBox EffortPicker => ActiveChatPane.EffortPicker;
    private ComboBox ModePicker => ActiveChatPane.ModePicker;
    private Button UsageStatusButton => ActiveChatPane.UsageStatusButton;
    private LineIcon UsageStatusIcon => ActiveChatPane.UsageStatusIcon;
    private UsageLimitRing UsageLimits => ActiveChatPane.UsageLimits;
    private Button ComposerOptionsButton => ActiveChatPane.ComposerOptionsButton;
    private MenuItem RefreshModelsItem => ActiveChatPane.RefreshModelsItem;
    private MenuItem ManualModelItem => ActiveChatPane.ManualModelItem;
    private MenuItem ComposerSettingsItem => ActiveChatPane.ComposerSettingsItem;
    private Button CancelTurnButton => ActiveChatPane.CancelTurnButton;
    private TextBlock CancelTurnLabel => ActiveChatPane.CancelTurnLabel;
    private Button ForceStopButton => ActiveChatPane.ForceStopButton;
    private TextBlock ForceStopLabel => ActiveChatPane.ForceStopLabel;
    private Button SendButton => ActiveChatPane.SendButton;
    private LineIcon SendIcon => ActiveChatPane.SendIcon;
    private Grid UsageStatusBar => ActiveChatPane.UsageStatusBar;
    private TextBlock ContextStatusLabel => ActiveChatPane.ContextStatusLabel;
}
