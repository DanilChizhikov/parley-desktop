using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private readonly Dictionary<Guid, Vector?> _paneOffsets = [];
    private readonly StatusGlyph _activePaneStatus = new();
    private readonly ProviderBadge _activePaneProvider = new(BackendKind.None, small: true);
    private readonly TextBlock _activePaneTitle = Typography.Text(null, "label");
    private readonly TextBlock _activePaneBranch = Typography.Text(null, "path");
    private Guid? _leftPane;
    private Guid? _rightPane;
    private SplitChatPane? _otherPane;

    private bool IsSplit => _leftPane is not null && _rightPane is not null;

    private void BindSplit()
    {
        LineIcon.Label(SplitButton, UiText.Get("SplitView"));
        SplitButton.Click += (_, _) => RunAsync(ToggleSplitAsync);
        var close = LineIcon.CompactButton(IconGeometry.Close, UiText.Get("ClosePane"));
        close.Click += (_, _) => RunAsync(CloseActivePaneAsync);
        var header = SplitChatPane.Header(_activePaneStatus, _activePaneProvider, (_activePaneTitle, _activePaneBranch, null, close));
        header.Classes.Add("selected");
        ActiveSplitHeader.Content = header;
        ChatSurface.SizeChanged += (_, _) => UpdateSplitDensity();
    }

    private Task ToggleSplitAsync()
    {
        if (IsSplit)
        {
            ClearSplit();
            return Task.CompletedTask;
        }

        if (Chat is not { } active)
        {
            return Task.CompletedTask;
        }

        var candidate = OpenTabs().FirstOrDefault(tab => tab.Session.Id != active.Session.Id);
        if (candidate.Session is null)
        {
            candidate = _workspace.Projects.SelectMany(project => project.Sessions.Select(session => (Project: project, Session: session)))
                .FirstOrDefault(tab => tab.Session.Id != active.Session.Id);
        }

        return candidate.Session is null ? Task.CompletedTask : OpenInSplitAsync(candidate.Project, candidate.Session);
    }

    private async Task OpenInSplitAsync(WorkspaceProject project, SavedSession session)
    {
        if (Chat is not { } active || active.Session.Id == session.Id ||
            !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        if (!session.IsOpen)
        {
            await UpdateProjectAsync(project.Root, value => value with
            {
                Sessions = value.Sessions.Select(saved => saved.Id == session.Id ? saved with { IsOpen = true } : saved).ToArray()
            });
        }

        await OpenSelectedChatAsync((project.Root, session, null), _lifetime.Token);
        _leftPane = active.Session.Id;
        _rightPane = session.Id;
        if (Bounds.Width is > 0 and < 920)
        {
            SetSidebarCollapsed(true);
        }
        ProjectPane.SelectedItem = ChatTab;
        ShowWorkspaceScreen();
        UpdateSplitLayout();
        await TrimChatsAsync();
    }

    private void PreservePaneSelection(Guid? previous, Guid next)
    {
        if (previous is { } old)
        {
            _paneOffsets[old] = ActiveChatPane.Position.SavedOffset;
        }
        if (IsSplit && _leftPane != next && _rightPane != next)
        {
            if (_rightPane == previous)
            {
                _rightPane = next;
            }
            else
            {
                _leftPane = next;
            }
        }
    }

    private void UpdateSplitLayout()
    {
        var id = Project?.SelectedSession;
        if (IsSplit && (id is null || _leftPane != id && _rightPane != id ||
            !OpenTabs().Any(tab => tab.Session.Id == _leftPane) || !OpenTabs().Any(tab => tab.Session.Id == _rightPane)))
        {
            ClearSplit();
            return;
        }

        ActiveSplitHeader.IsVisible = OtherSplitHost.IsVisible = IsSplit;
        SplitButton.Classes.Set("selected", IsSplit);
        SplitButton.IsEnabled = Chat is not null && (IsSplit || _workspace.Projects.Sum(project => project.Sessions.Count) > 1);
        ChatSurface.ColumnDefinitions[1].Width = new GridLength(IsSplit ? 1 : 0);
        ChatSurface.ColumnDefinitions[2].Width = IsSplit ? GridLength.Star : new GridLength(0);
        var activeOnRight = IsSplit && id == _rightPane;
        Grid.SetColumn(ActiveChatColumn, activeOnRight ? 2 : 0);
        Grid.SetColumn(OtherSplitHost, activeOnRight ? 0 : 2);
        UpdateSplitDensity();
        if (!IsSplit || id is null)
        {
            OtherSplitHost.Content = null;
            _otherPane = null;
            return;
        }

        var previous = _otherPane;
        if (previous is not null && previous.Session == id)
        {
            _paneOffsets[previous.Session] = previous.Offset;
        }
        if (Chat is { } active)
        {
            _activePaneStatus.Show(active.Status, done: active.LastTurnStatus == Parley.Core.TurnStatus.Completed);
            _activePaneProvider.Show((active.Session.NextProfile ?? active.Session.Profile).Kind);
            _activePaneTitle.Text = SessionTitle(active);
            _activePaneBranch.Text = active.HasWorktree ? active.Session.WorktreeBranch ?? GitWorktrees.Branch(active.Session.Id) : null;
        }

        var otherId = activeOnRight ? _leftPane : _rightPane;
        if (otherId is not { } other || _chats.Find(other) is not { } chat)
        {
            _otherPane = null;
            OtherSplitHost.Content = Typography.Text(UiText.Get("LoadingChat"), "muted small");
            return;
        }

        if (previous?.Session != other)
        {
            Vector? position = _paneOffsets.TryGetValue(other, out var offset) ? offset : null;
            var pane = new SplitChatPane(chat, position);
            pane.Pane.ProviderPicker.ItemTemplate = ProviderPicker.ItemTemplate;
            pane.Pane.ModePicker.ItemTemplate = ModePicker.ItemTemplate;
            BindDraftWorktree(pane.Pane, () => chat);
            BindComposerDrop(pane.Pane, files => AttachToSplitPaneAsync(chat, files));
            pane.FocusRequested += () => RunAsync(() => FocusSplitPaneAsync(chat, send: false));
            pane.SendRequested += () => RunAsync(() => FocusSplitPaneAsync(chat, send: true));
            pane.ControlRequested += name => RunAsync(() => ActivateSplitControlAsync(chat, name));
            pane.CloseRequested += ClearSplit;
            pane.DraftChanged += value =>
            {
                RememberDraft((chat.Root, chat.Session.Id), value);
                ScheduleDraftSave();
            };
            _otherPane = pane;
            OtherSplitHost.Content = pane;
            UpdateSplitDensity();
        }

        RefreshSplit(chat);
    }

    private string SessionTitle(ProjectChat chat)
    {
        var session = _workspace.Find(chat.Root)?.Sessions.FirstOrDefault(item => item.Id == chat.Session.Id) ?? chat.Session;
        return CommandPaletteIndex.SessionLabel(session);
    }

    private void RefreshSplit(ProjectChat chat)
    {
        if (_otherPane is { } pane && pane.Session == chat.Session.Id && !ReferenceEquals(chat, Chat))
        {
            var scope = (chat.Root, (Guid?)chat.Session.Id);
            IReadOnlyList<ChatAttachment> attachments = _attachments.GetValueOrDefault(scope) ?? _noAttachments;
            var view = (SessionTitle(chat), _workspace.Preferences.ShowReasoning, _workspace.Preferences.GroupReadAndSearch,
                _busyVisible, attachments.Count > 0);
            var list = pane.Pane.AttachmentList;
            if (list.Tag is not ChatAttachment[] previous || !previous.SequenceEqual(attachments))
            {
                list.Tag = attachments.ToArray();
                RenderAttachmentList(list, attachments, attachment => RemoveAttachment(scope, attachment));
            }
            UpdateChatControls(pane.Pane, chat);
            pane.Show(view, TranscriptContextFor(chat));
            if (LeadState(chat) is { } lead)
            {
                RenderLeadStrip(chat, lead, pane.Pane);
                RenderLeadConversation(chat, lead, pane.Pane);
            }
            RenderInteraction(pane.Pane, chat);
        }
    }

    private void UpdateSplitDensity()
    {
        var width = ChatSurface.Bounds.Width;
        var compact = width > 0 && width < (IsSplit ? 1000 : 520);
        ActiveChatPane.SetDensity(IsSplit, compact);
        AutoMergeOptions.IsVisible = !compact && Chat?.WorktreeAvailable == true;
        if (_otherPane is { } pane)
        {
            pane.Pane.SetDensity(true, compact);
            pane.Pane.AutoMergeOptions.IsVisible = !compact && _chats.Find(pane.Session)?.WorktreeAvailable == true;
        }
    }

    private async Task FocusSplitPaneAsync(ProjectChat chat, bool send)
    {
        if (await SelectSplitPaneAsync(chat))
        {
            if (send)
            {
                await SendAsync();
            }
            Dispatcher.UIThread.Post(() => PromptInput.Focus());
        }
    }

    private async Task CloseActivePaneAsync()
    {
        if (_otherPane is { } other && _chats.Find(other.Session) is { } chat)
        {
            await FocusSplitPaneAsync(chat, send: false);
        }
        ClearSplit();
    }

    private async Task ActivateSplitControlAsync(ProjectChat chat, string name)
    {
        if (!await SelectSplitPaneAsync(chat) || ActiveChatPane.FindControl<Control>(name) is not { IsEnabled: true } control)
        {
            return;
        }

        control.Focus();
        if (control is ComboBox picker)
        {
            picker.IsDropDownOpen = true;
        }
        else if (control is Button button)
        {
            if (button.Flyout is { } flyout)
            {
                flyout.ShowAt(button);
            }
            else
            {
                var click = new RoutedEventArgs(Button.ClickEvent);
                button.RaiseEvent(click);
            }
        }
    }

    private async Task AttachToSplitPaneAsync(ProjectChat chat, IReadOnlyList<IStorageItem> files)
    {
        if (await SelectSplitPaneAsync(chat) && chat.CanCompose)
        {
            await AttachAsync(files);
        }
    }

    private async Task<bool> SelectSplitPaneAsync(ProjectChat chat)
    {
        if (!ReferenceEquals(chat, Chat))
        {
            await SelectSessionAsync(chat.Root, chat.Session.Id);
            await _selectionLoad;
        }

        return ReferenceEquals(chat, Chat);
    }

    private void ClearSplit()
    {
        if (_otherPane is { } other)
        {
            _paneOffsets[other.Session] = other.Offset;
        }
        _leftPane = _rightPane = null;
        _otherPane = null;
        UpdateSplitLayout();
    }
}
