using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat.Blocks;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed class SplitChatPane : Grid
{
    private readonly ProjectChat _chat;
    private readonly StatusGlyph _status = new();
    private readonly ProviderBadge _provider;
    private readonly TextBlock _title = Typography.Text(null, "label");
    private readonly TextBlock _branch = Typography.Text(null, "path");
    private readonly ChatPaneView _pane = new();
    private Vector? _restoreOffset;
    private (BackendProfile Profile, PermissionMode Mode)? _pickerState;
    private int _shownLines;
    private bool _rendering;
    private bool _grouped;

    internal Guid Session => _chat.Session.Id;
    internal Vector Offset => _pane.TranscriptScroll.Offset;
    internal ChatPaneView Pane => _pane;

    internal event Action? FocusRequested;
    internal event Action? CloseRequested;
    internal event Action? SendRequested;
    internal event Action<string?>? DraftChanged;
    internal event Action<string>? ControlRequested;

    internal SplitChatPane(ProjectChat chat, Vector? offset)
    {
        _chat = chat;
        _restoreOffset = offset;
        _provider = new ProviderBadge(chat.Session.Profile.Kind, small: true);
        _pane.PromptInput.PlaceholderText = UiText.Get("Prompt");
        _pane.PromptInput.GotFocus += (_, _) => FocusRequested?.Invoke();
        _pane.PromptInput.PropertyChanged += (_, args) =>
        {
            if (args.Property == TextBox.TextProperty && !_rendering)
            {
                DraftChanged?.Invoke(_pane.PromptInput.Text);
            }
        };
        _pane.PromptInput.KeyDown += (_, args) =>
        {
            var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
            if (args.Key == Key.Enter && (args.KeyModifiers == KeyModifiers.None || args.KeyModifiers == primary))
            {
                args.Handled = true;
                SendRequested?.Invoke();
            }
        };
        _pane.SendButton.Click += (_, _) => SendRequested?.Invoke();
        _pane.CancelTurnButton.Click += (_, _) => _chat.Cancel(false);
        _pane.ForceStopLabel.Text = UiText.Get("ForceStop");
        _pane.ForceStopButton.Click += (_, _) => _chat.Cancel(true);
        _pane.JumpToLatestButton.Click += (_, _) => _pane.TranscriptScroll.ScrollToEnd();
        _pane.TranscriptScroll.ScrollChanged += (_, _) =>
        {
            var scroll = _pane.TranscriptScroll;
            _pane.JumpToLatestButton.IsVisible = scroll.Extent.Height - scroll.Offset.Y - scroll.Viewport.Height > 160;
        };
        Route(_pane.ProviderPicker, "BackendSettings");
        Route(_pane.ModelPicker, "ChooseModel");
        Route(_pane.EffortPicker, "ReasoningEffort");
        Route(_pane.ModePicker, "Permissions");
        Route(_pane.AutoMergePicker, "AutoMergeLabel");
        Route(_pane.AttachButton, "AttachFiles");
        Route(_pane.UsageStatusButton, "Usage");
        Route(_pane.ComposerOptionsButton, "ComposerOptions");
        Route(_pane.OpenWorktreeButton, "OpenFolder");
        Route(_pane.ReviewWorktreeButton, "ReviewWorktree");
        Route(_pane.RemoveWorktreeButton, "RemoveWorktree");
        Route(_pane.RemovePreparedContext, "RemovePreparedContext");
        Route(_pane.DelegationBarButton, "DetailsAgents");
        var focus = LineIcon.CompactButton(IconGeometry.External, UiText.Get("FocusPane"));
        focus.Click += (_, _) => FocusRequested?.Invoke();
        var close = LineIcon.CompactButton(IconGeometry.Close, UiText.Get("ClosePane"));
        close.Click += (_, _) => CloseRequested?.Invoke();
        var header = Header(_status, _provider, (_title, _branch, focus, close));
        RowDefinitions = new RowDefinitions("32,*");
        SetRow(_pane, 1);
        Children.Add(header);
        Children.Add(_pane);
    }

    internal void Show((string Title, bool Reasoning, bool Grouped, bool Busy, bool HasAttachments) view, TranscriptContext transcript)
    {
        _status.Show(_chat.Status, done: _chat.LastTurnStatus == Parley.Core.TurnStatus.Completed);
        var profile = _chat.Session.NextProfile ?? _chat.Session.Profile;
        _provider.Show(profile.Kind);
        _title.Text = view.Title;
        _branch.Text = _chat.HasWorktree ? _chat.Session.WorktreeBranch ?? GitWorktrees.Branch(_chat.Session.Id) : null;
        var mode = _chat.Session.NextMode ?? _chat.Session.Mode;
        RenderPickers(profile, mode);
        _pane.CancelTurnButton.IsVisible = _pane.ForceStopButton.IsVisible = _chat.IsRunning;
        _pane.CancelTurnLabel.Text = _chat.QueuedCount > 0 ? UiText.Format("CancelQueued", _chat.QueuedCount) : UiText.Get("StopShort");
        var editable = !view.Busy && _chat.CanCompose;
        _pane.SendButton.IsEnabled = editable && (view.HasAttachments || !string.IsNullOrWhiteSpace(_chat.Draft));
        _pane.SendButton.Classes.Set("queue", _chat.IsRunning);
        _pane.SendIcon.Data = _chat.IsRunning ? IconGeometry.Queue : IconGeometry.Send;
        LineIcon.Label(_pane.SendButton, UiText.Get(_chat.IsRunning ? "SendQueue" : "SendNow"));
        _pane.AttachButton.IsEnabled = _pane.ProviderPicker.IsEnabled = _pane.ModelPicker.IsEnabled =
            _pane.ModePicker.IsEnabled = _pane.EffortPicker.IsEnabled = editable;
        var pendingContext = _chat.Session.PendingContext;
        _pane.PreparedContextBar.IsVisible = pendingContext is { Length: > 0 };
        _pane.PreparedContextLabel.Text = pendingContext is null ? null : UiText.Format("PreparedContext", (pendingContext.Length + 3) / 4);
        _pane.RemovePreparedContext.IsEnabled = editable && !_chat.IsRunning;
        _rendering = true;
        if (_pane.PromptInput.Text != _chat.Draft)
        {
            _pane.PromptInput.Text = _chat.Draft;
        }
        _pane.PromptInput.IsEnabled = editable;
        _rendering = false;
        _pane.ChatLanding.IsVisible = _chat.Transcript.Lines.Count == 0 && !_chat.IsRunning;
        ShowTranscript((view.Reasoning, view.Grouped), transcript);
    }

    internal static Border Header(StatusGlyph status, ProviderBadge provider,
        (TextBlock Title, TextBlock Branch, Button? Focus, Button Close) elements)
    {
        var (title, branch, focus, close) = elements;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.VerticalAlignment = VerticalAlignment.Center;
        branch.MaxWidth = 110;
        branch.TextTrimming = TextTrimming.CharacterEllipsis;
        branch.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto,Auto"), ColumnSpacing = 7 };
        SetColumn(provider, 1);
        SetColumn(title, 2);
        SetColumn(branch, 3);
        SetColumn(close, 5);
        grid.Children.AddRange([status, provider, title, branch, close]);
        if (focus is not null)
        {
            SetColumn(focus, 4);
            grid.Children.Add(focus);
        }
        var header = new Border { Child = grid };
        header.Classes.Add("split-header");
        return header;
    }

    private void Route(Button button, string label)
    {
        LineIcon.Label(button, UiText.Get(label));
        button.Flyout = null;
        button.Click += (_, _) => ControlRequested?.Invoke(button.Name!);
    }

    private void Route(ComboBox picker, string label)
    {
        ToolTip.SetTip(picker, UiText.Get(label));
        picker.DropDownOpened += (_, _) =>
        {
            picker.IsDropDownOpen = false;
            ControlRequested?.Invoke(picker.Name!);
        };
    }

    private void RenderPickers(BackendProfile profile, PermissionMode mode)
    {
        if (_pickerState == (profile, mode))
        {
            return;
        }

        _pickerState = (profile, mode);
        _pane.ProviderPicker.ItemsSource = new[] { profile };
        _pane.ProviderPicker.SelectedIndex = 0;
        var name = profile.Model ?? UiText.Get("DefaultModel");
        var model = new BackendModel(profile.Model ?? string.Empty, name, null);
        _pane.ModelPicker.ItemsSource = new[] { model };
        _pane.ModelPicker.SelectedIndex = 0;
        _pane.EffortPicker.ItemsSource = new[] { profile.Effort ?? UiText.Get("DefaultEffort") };
        _pane.EffortPicker.SelectedIndex = 0;
        _pane.EffortPicker.IsVisible = profile.Kind is BackendKind.Claude or BackendKind.Codex;
        _pane.ModePicker.ItemsSource = new[] { mode };
        _pane.ModePicker.SelectedIndex = 0;
        _pane.ModePicker.Classes.Set("plan", mode == PermissionMode.Plan);
        _pane.ModePicker.Classes.Set("auto", mode is PermissionMode.AcceptEdits or PermissionMode.Auto);
        _pane.ModePicker.Classes.Set("bypass", mode is PermissionMode.BypassPermissions or PermissionMode.DontAsk);
    }

    private void ShowTranscript((bool Reasoning, bool Grouped) options, TranscriptContext context)
    {
        var lines = _chat.Transcript.Lines;
        var messages = _pane.Messages;
        var scroll = _pane.TranscriptScroll;
        messages.Classes.Set("hide-reasoning", !options.Reasoning);
        if (_shownLines > lines.Count)
        {
            _shownLines = 0;
            messages.Children.Clear();
        }

        var follow = _shownLines == 0 || scroll.Offset.Y + scroll.Viewport.Height >= scroll.Extent.Height - 32;
        if (_shownLines > 0)
        {
            ((ChatMessageView)messages.Children[_shownLines - 1]).Refresh();
        }
        var updates = _chat.Transcript.ReadUpdatedRows();
        var regroupFrom = _grouped == options.Grouped ? _shownLines : 0;
        _grouped = options.Grouped;
        for (var index = 0; index < updates.Count; index++)
        {
            regroupFrom = Math.Min(regroupFrom, updates[index]);
            if (updates[index] < _shownLines - 1)
            {
                ((ChatMessageView)messages.Children[updates[index]]).Refresh();
            }
        }
        for (var index = _shownLines; index < lines.Count; index++)
        {
            messages.Children.Add(new ChatMessageView(lines[index], context));
        }
        _shownLines = lines.Count;
        ChatMessageView.GroupRows(messages.Children, lines, (_grouped, regroupFrom, context.Root));
        if (_restoreOffset is { } position)
        {
            _restoreOffset = null;
            Dispatcher.UIThread.Post(() => scroll.Offset = position, DispatcherPriority.Background);
        }
        else if (follow)
        {
            Dispatcher.UIThread.Post(scroll.ScrollToEnd, DispatcherPriority.Background);
        }
    }
}
