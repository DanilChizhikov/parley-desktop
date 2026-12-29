using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.PersonalDot.Transport;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.PersonalDot.Views;

internal sealed class DotWorkspaceView : IAsyncDisposable
{
    private readonly DotWorkspaceService _service;
    private readonly ISecretStore _secrets;
    private readonly Func<IReadOnlyList<WorkspaceProject>> _projects;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly Dictionary<Guid, DotChatDraft> _drafts = [];
    private readonly Dictionary<Guid, DotGraphLayout> _graphs = [];
    private readonly TextBox _search = new() { PlaceholderText = DotUi.Text("Search") };
    private readonly StackPanel _rows = new() { Spacing = 2 };
    private readonly TextBlock _sidebarConnection = DotUi.Body("", "muted small");
    private readonly ContentControl _sidebarMarker = new();
    private readonly ContentControl _relay = new();
    private readonly Button _headerContext = DotUi.Button("ContextHeader", "compact dot-header-context", IconGeometry.Layers);
    private readonly DotTasksPane _tasks = new();
    private readonly Button _new = DotUi.Button("NewConversation", "primary", IconGeometry.Add);
    private readonly Button _settings = DotUi.Icon("ConnectionSettings", IconGeometry.Settings);
    private readonly Button _chatTab = DotUi.Button("Chat", "quiet compact dot-tab", IconGeometry.MessageSquareText);
    private readonly Button _tasksTab = DotUi.Button("Tasks", "quiet compact dot-tab", IconGeometry.ListTodo);
    private readonly Button _graphTab = DotUi.Button("Graph", "quiet compact dot-tab", IconGeometry.Network);
    private readonly TextBlock _heading = DotUi.Body("", "dot-section");
    private readonly TextBlock _headingContext = DotUi.Body("", "dot-meta");
    private readonly TextBlock _error = DotUi.Body("", "warning small");
    private readonly ContentControl _body = new();
    private readonly ContentControl _details = new();
    private readonly DotConnectionView _connection = new();
    private readonly DotGraphView _graph = new();
    private readonly StackPanel _messages = new() { Spacing = 16, MaxWidth = 736, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(24, 18, 24, 24) };
    private readonly ScrollViewer _transcript;
    private readonly TextBox _prompt = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, PlaceholderText = DotUi.Text("Prompt"), MinHeight = 35, MaxHeight = 154 };
    private readonly StackPanel _draftReview = new() { Spacing = 5, IsVisible = false };
    private readonly Button _reconfirm = DotUi.Button("ReconfirmDraft", "compact");
    private readonly Button _send = DotUi.Icon("Send", IconGeometry.Send);
    private readonly Button _attachment = DotUi.Icon("ContextToShare", IconGeometry.Attach);
    private readonly Button _context = DotUi.Button("MessageOnly", "quiet compact", IconGeometry.Layers);
    private readonly ContentControl _contextHost = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, ClipToBounds = false };
    private readonly Grid _chat;
    private readonly Grid _page;
    private readonly Border _header;
    private readonly Button _titleDetails = DotUi.Icon("Details", IconGeometry.PanelRight);
    private readonly Grid _main;
    private readonly Border _detailRail;
    private readonly Button _detailsButton = DotUi.Icon("Activity", IconGeometry.Activity);
    private readonly TextBlock _footer = DotUi.Body("", "muted small");
    private readonly TextBlock _footerContext = DotUi.Body("", "mono faint");
    private readonly ContentControl _footerMarker = new();
    private readonly TextBlock _footerTelemetry = DotUi.Label("NoLiveTelemetry", "dot-meta");

    private DotWorkspaceState _state = new();
    private Guid? _selected;
    private Task _operation = Task.CompletedTask;
    private string _tab = "Chat";
    private bool _loaded;
    private bool _busy;
    private bool _editingConnection;
    private bool _updatingDraft;
    private bool _detailsOpen;
    private bool _preview;
    private bool _sending;
    private Button? _tryExample;
    private string? _messageRevision;
    private bool _closed;
    private int _shownMessageCount = -1;
    private Guid? _shownConversation;

    internal Control Sidebar { get; }
    internal Control Main { get; }
    internal Control Title { get; }
    internal Control Footer { get; }
    internal IReadOnlyList<DotConversation> Conversations => _state.Conversations;

    internal DotWorkspaceView(DotWorkspaceService service, ISecretStore secrets, Func<IReadOnlyList<WorkspaceProject>> projects)
    {
        _service = service;
        _secrets = secrets;
        _projects = projects;
        _transcript = new ScrollViewer { Content = _messages, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        _chat = CreateChat();
        _detailRail = new Border { Padding = new Thickness(8, 10, 8, 6), Child = new ScrollViewer { Content = _details } };
        _page = new Grid { ColumnDefinitions = new ColumnDefinitions("*,300"), Children = { _body, _detailRail } };
        Grid.SetColumn(_detailRail, 1);
        _detailRail[!Border.BackgroundProperty] = new DynamicResourceExtension("ParleyFrameBrush");
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { _chatTab, _tasksTab, _graphTab } };
        var segment = DotUi.Card(tabs, "ParleySurface2Brush");
        segment.VerticalAlignment = VerticalAlignment.Center;
        segment.Height = 32;
        segment.Padding = new Thickness(3);
        segment.CornerRadius = new CornerRadius(8);
        _heading.FontSize = 12;
        _heading.TextWrapping = TextWrapping.NoWrap;
        _heading.TextTrimming = TextTrimming.CharacterEllipsis;
        _heading.MaxWidth = 250;
        _heading.VerticalAlignment = VerticalAlignment.Center;
        _headingContext.VerticalAlignment = VerticalAlignment.Center;
        var labels = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true, Children = { _heading, _headingContext } };
        Grid.SetColumn(_headingContext, 1);
        var titles = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8, Children = { DotUi.Mark(14), labels } };
        Grid.SetColumn(labels, 1);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { _headerContext, _detailsButton } };
        _detailsButton.Classes.Remove("compact");
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 12, Margin = new Thickness(8, 0), Children = { segment, titles, actions } };
        _header = new Border { Height = 42, Child = head, BorderThickness = new Thickness(0, 0, 0, 1) };
        _header.SizeChanged += (_, _) => tabs.Classes.Set("dot-compact-tabs", _header.Bounds.Width <= 520);
        _header[!Border.BorderBrushProperty] = new DynamicResourceExtension("ParleyBorderBrush");
        Grid.SetColumn(titles, 1);
        Grid.SetColumn(actions, 2);
        var card = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Children = { _header, _page, _error } };
        Grid.SetRow(_page, 1);
        Grid.SetRow(_error, 2);
        _error.Margin = new Thickness(14, 0, 14, 6);
        _error.IsVisible = false;
        var border = new Border { Child = card, Margin = new Thickness(0, 0, 6, 6) };
        border.Classes.Add("pane-card");
        _main = new Grid { Children = { border } };
        Main = _main;
        Sidebar = CreateSidebar();
        _footer.FontSize = _footerContext.FontSize = 11;
        _footerContext.TextWrapping = TextWrapping.NoWrap;
        _footerContext.TextTrimming = TextTrimming.CharacterEllipsis;
        var footerLeft = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center,
            Children = { _footerMarker, _footer, Divider(), DotUi.Mark(14), DotUi.Label("PersonalDot", "muted dot-meta") } };
        var footerRight = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, VerticalAlignment = VerticalAlignment.Center,
            Children = { DotUi.Label("AsyncRelay", "muted dot-meta"), _footerTelemetry } };
        var footerMiddle = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 14, ClipToBounds = true, Children = { Divider(), _footerContext } };
        Grid.SetColumn(_footerContext, 1);
        Footer = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 7, Margin = new Thickness(14, 0), ClipToBounds = true,
            Children = { footerLeft, footerMiddle, footerRight } };
        Grid.SetColumn(footerMiddle, 1);
        Grid.SetColumn(footerRight, 2);
        Footer.SizeChanged += (_, _) => _footerTelemetry.IsVisible = Footer.Bounds.Width >= 710;
        var title = DotUi.Label("PersonalDot", "dot-section");
        title.FontSize = 12;
        var caption = DotUi.Label("SeparateConversations", "dot-meta");
        var identity = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Children = { DotUi.Mark(14), title, caption } };
        _titleDetails.Click += (_, _) => ToggleDetails();
        Title = DotUi.Row(identity, _titleDetails);
        _new.Click += (_, _) => NewConversation();
        _settings.Click += (_, _) => OpenConnection();
        _search.TextChanged += (_, _) => RenderRows();
        _chatTab.Click += (_, _) => SelectTab("Chat");
        _tasksTab.Click += (_, _) => SelectTab("Tasks");
        _graphTab.Click += (_, _) => SelectTab("Graph");
        _detailsButton.Click += (_, _) => ToggleDetails();
        _headerContext.Click += (_, _) => { if (_tab == "Chat" && !_editingConnection && CanShowChat()) OpenContext(); };
        _prompt.TextChanged += (_, _) => RememberDraft();
        _prompt.KeyDown += (_, args) =>
        {
            var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
            if (args.Key == Key.Enter && (args.KeyModifiers == KeyModifiers.None || args.KeyModifiers == primary))
            {
                Send();
                args.Handled = true;
            }
        };
        _send.Click += (_, _) => Send();
        _reconfirm.Click += (_, _) => ReconfirmDraft();
        _context.Click += (_, _) => OpenContext();
        _connection.SaveRequested += SaveConnection;
        _connection.TestRequested += TestConnection;
        _connection.DisconnectRequested += Disconnect;
        _tasks.BackRequested += () => SelectTab("Chat");
        _connection.BackRequested += () => SelectTab("Chat");
        _timer.Tick += (_, _) => { if (_state.Settings.Enabled && _state.ConnectionVerified && !_preview) RefreshMailbox(); };
        _main.SizeChanged += (_, _) => UpdateLayout();
        _main.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _transcript.SizeChanged += (_, _) => _messages.Classes.Set("dot-short", _transcript.Bounds.Height < 320);
        Render();
    }

    internal void Start()
    {
        if (_loaded || _closed || _preview)
            return;
        Run(async token =>
        {
            _state = await _service.ReadAsync(token);
            _loaded = true;
            _timer.Start();
            SelectFirst();
        });
    }

    internal void Select(Guid id)
    {
        if (_state.Conversations.All(conversation => conversation.Id != id))
            return;
        RememberDraft();
        _selected = id;
        _tab = "Chat";
        _editingConnection = false;
        CloseContext();
        ApplyDraft();
        Render();
    }

    internal void NewConversation()
    {
        if (_preview)
            return;
        Run(async token =>
        {
            var conversation = await _service.CreateConversationAsync(DotUi.Text("NewConversationTitle"), token);
            _state = await _service.ReadAsync(token);
            Select(conversation.Id);
            _prompt.Focus();
        });
    }

    internal void FocusSearch() => _search.Focus();

    internal void OpenConnection()
    {
        CloseContext();
        _editingConnection = true;
        _connection.Show(_state, preserveFields: false);
        Render();
    }

    internal void ToggleDetails()
    {
        CloseContext();
        _detailsOpen = !_detailsOpen;
        UpdateLayout();
    }

    internal bool CloseContext()
    {
        var visible = _contextHost.Content is not null;
        _contextHost.Content = null;
        _prompt.MaxHeight = 154;
        return visible;
    }

    internal void ShowPreview(DotWorkspaceState state, string tab)
    {
        _preview = true;
        _loaded = true;
        _state = state;
        SelectFirst();
        SelectTab(tab);
    }

    private DotConversation? Current() => _state.Conversations.FirstOrDefault(conversation => conversation.Id == _selected);
    private DotChatDraft Draft() => _selected is { } id && _drafts.TryGetValue(id, out var draft) ? draft : new DotChatDraft();

    private static Border Divider()
    {
        var line = new Border { Width = 1, Height = 12, Margin = new Thickness(7, 0) };
        line[!Border.BackgroundProperty] = new DynamicResourceExtension("ParleyLine2Brush");
        return line;
    }

    private Control CreateSidebar()
    {
        var name = DotUi.Label("Name", "heading");
        name.FontSize = 14;
        var caption = DotUi.Label("PersonalWorkspace", "dot-meta");
        caption.FontSize = 10.5;
        var identity = new StackPanel { Spacing = 2, Children = { name, caption } };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { DotUi.Mark(), identity } };
        var header = DotUi.Row(brand, _settings);
        header.Margin = new Thickness(9, 8, 9, 5);
        _settings.VerticalAlignment = VerticalAlignment.Center;
        var scroll = new ScrollViewer { Content = _rows, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var settings = DotUi.Button("ConnectionSettings", "quiet", IconGeometry.Settings);
        settings.HorizontalAlignment = HorizontalAlignment.Stretch;
        settings.HorizontalContentAlignment = HorizontalAlignment.Left;
        settings.Click += (_, _) => OpenConnection();
        var connection = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Margin = new Thickness(5), Children = { _sidebarMarker, _sidebarConnection } };
        _sidebarConnection.FontSize = 11.5;
        var footer = new StackPanel { Spacing = 3, Children = { connection, settings } };
        var bottom = new Border { Child = footer, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(8) };
        bottom[!Border.BorderBrushProperty] = new DynamicResourceExtension("ParleyFrameLineBrush");
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto"), RowSpacing = 2, Margin = new Thickness(2, 2, 8, 8) };
        Control[] controls = [header, _new, _search, scroll, bottom];
        for (var index = 0; index < controls.Length; index++)
        {
            Grid.SetRow(controls[index], index);
            grid.Children.Add(controls[index]);
        }
        scroll.Margin = new Thickness(5, 0);
        _new.Margin = new Thickness(8, 7, 8, 9);
        _new.Height = 31;
        _new.HorizontalAlignment = HorizontalAlignment.Stretch;
        _new.HorizontalContentAlignment = HorizontalAlignment.Center;
        _search.Classes.AddRange(["search", "dot-search"]);
        _search.Margin = new Thickness(8, 0, 8, 9);
        _search.FontSize = 12;
        _search[!TextBox.BackgroundProperty] = new DynamicResourceExtension("ParleyCardBrush");
        _search[!TextBox.PlaceholderForegroundProperty] = new DynamicResourceExtension("ParleyFaintBrush");
        _search.InnerLeftContent = new LineIcon { Data = IconGeometry.Search, Width = 14, Height = 14, Margin = new Thickness(8, 0, 0, 0) };
        AutomationProperties.SetName(_search, DotUi.Text("Search"));
        return grid;
    }

    private Grid CreateChat()
    {
        AutomationProperties.SetName(_prompt, DotUi.Text("Prompt"));
        _prompt.Classes.Add("dot-composer-input");
        _prompt.FontSize = 13.5;
        _prompt.Padding = new Thickness(0, 6);
        _prompt[!TextBox.PlaceholderForegroundProperty] = new DynamicResourceExtension("ParleyFaintBrush");
        _send.Classes.Remove("compact");
        _send.Classes.Remove("quiet");
        _send.Classes.Remove("subtle");
        _send.Classes.AddRange(["primary", "round", "dot-send"]);
        _attachment.Classes.Remove("compact");
        _attachment.Click += (_, _) => OpenContext();
        var identity = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(8, 0),
            VerticalAlignment = VerticalAlignment.Center, Children = { DotUi.Mark(), DotUi.Label("DotShort", "muted small") } };
        var left = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _attachment, identity, _context, DotUi.Label("AsyncShort", "dot-meta") } };
        var buttons = DotUi.Row(left, _send);
        buttons.Margin = new Thickness(-6, 0, 0, 0);
        _draftReview.Children.Add(DotUi.Body(DotUi.Text("StaleDraft"), "warning small"));
        _draftReview.Children.Add(_reconfirm);
        var hint = DotUi.Label("ComposerRelayHint", "dot-meta");
        hint.FontSize = 10.5;
        hint.LineHeight = 15;
        hint.Margin = new Thickness(3, 0, 0, 0);
        var composer = new StackPanel { Spacing = 6, Children = { _draftReview, _prompt, buttons, hint } };
        var frame = DotUi.Card(composer);
        frame.CornerRadius = new CornerRadius(16);
        frame.Classes.Add("dot-composer");
        frame.ClearValue(Border.BorderBrushProperty);
        frame.Padding = new Thickness(14, 10, 10, 8);
        frame.Margin = new Thickness(24, 0, 24, 14);
        frame.MaxWidth = 736;
        frame.HorizontalAlignment = HorizontalAlignment.Stretch;
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Children = { _relay, _transcript, frame } };
        Grid.SetRow(_transcript, 1);
        Grid.SetRow(frame, 2);
        var overlay = new Grid { MaxWidth = 736, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(24, 0), Children = { _contextHost } };
        grid.Children.Add(overlay);
        Grid.SetRowSpan(overlay, 2);
        overlay.SizeChanged += (_, _) =>
        {
            _contextHost.Width = Math.Min(DotContextChooser.PreferredWidth, overlay.Bounds.Width);
            overlay.Classes.Set("dot-short-popup", overlay.Bounds.Height < 390);
        };
        _contextHost.Margin = new Thickness(0, 8);
        grid.SizeChanged += (_, _) =>
        {
            var inset = grid.Bounds.Width < 540 ? 12 : 24;
            frame.Margin = new Thickness(inset, 0, inset, 14);
            _messages.Margin = new Thickness(inset, 18, inset, 24);
            overlay.Margin = new Thickness(inset, 0);
            hint.IsVisible = grid.Bounds.Width > 480;
        };
        return grid;
    }

    private void SelectFirst()
    {
        if (_selected is null || Current() is null)
        {
            _selected = _state.Conversations.OrderByDescending(conversation => conversation.UpdatedAt).FirstOrDefault()?.Id;
            ApplyDraft();
        }
    }

    private void SelectTab(string tab)
    {
        CloseContext();
        _tab = tab;
        _editingConnection = false;
        Render();
    }

    private void RememberDraft()
    {
        if (_updatingDraft || _selected is not { } id)
            return;
        var draft = Draft();
        var text = _prompt.Text ?? "";
        var identity = string.IsNullOrWhiteSpace(text) && draft.Context.Project is null ? null :
            draft.ExpectedSettingsIdentity ?? DotWorkspaceRules.DraftIdentity(_state);
        _drafts[id] = draft with { Text = text, ExpectedSettingsIdentity = identity };
        _draftReview.IsVisible = IsStaleDraft();
        _send.IsEnabled = CanSend();
    }

    private void ApplyDraft()
    {
        _updatingDraft = true;
        try { _prompt.Text = Draft().Text; }
        finally { _updatingDraft = false; }
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs args)
    {
        if (_contextHost.Content is null || args.Source is not Visual source)
            return;
        foreach (var ancestor in source.GetSelfAndVisualAncestors())
        {
            if (ancestor == _contextHost || ancestor == _context || ancestor == _attachment || ancestor == _headerContext)
                return;
        }
        CloseContext();
    }

    private void OpenContext()
    {
        if (_busy)
            return;
        if (_detailsOpen && _main.Bounds.Width > 0 && _main.Bounds.Width < 800)
        {
            _detailsOpen = false;
            UpdateLayout();
        }
        if (_contextHost.Content is not null)
        {
            CloseContext();
            return;
        }
        if (_selected is not { } id)
            return;
        var identity = Draft().ExpectedSettingsIdentity ?? DotWorkspaceRules.DraftIdentity(_state);
        var chooser = new DotContextChooser(_projects(), Draft().Context, _lifetime.Token);
        chooser.Cancelled += () =>
        {
            CloseContext();
            _prompt.Focus();
        };
        chooser.Applied += context =>
        {
            if (_selected != id)
                return;
            var current = Draft();
            _drafts[id] = current with { Context = context, ExpectedSettingsIdentity = context.Project is null && string.IsNullOrWhiteSpace(current.Text) ? null : identity };
            CloseContext();
            Render();
            _prompt.Focus();
        };
        _prompt.MaxHeight = 60;
        _contextHost.Content = chooser;
    }

    private bool CanSend() => !_busy && !_preview && _selected is not null && _state.Settings.Enabled &&
        _state.ConnectionVerified && !HasUnconfirmedDelivery() && !IsStaleDraft() &&
        Draft().ExpectedSettingsIdentity == DotWorkspaceRules.DraftIdentity(_state) &&
        (!string.IsNullOrWhiteSpace(Draft().Text) || Draft().Context.Files.Count > 0);

    private bool IsStaleDraft() => Draft().ExpectedSettingsIdentity is { } identity && identity != DotWorkspaceRules.DraftIdentity(_state);

    private bool HasUnconfirmedDelivery()
    {
        var identity = DotWorkspaceRules.Identity(_state.Settings);
        return Current()?.Messages.Any(message => message.Role == DotMessageRole.User &&
            message.MailboxIdentity == identity && !message.UncertaintyAbandoned && message.Delivery is DotDeliveryStatus.Sending or DotDeliveryStatus.Uncertain) == true;
    }

    private void Send()
    {
        if (!CanSend() || _selected is not { } id)
            return;
        var draft = Draft();
        var request = new DotSendRequest { ConversationId = id, RequestId = Guid.NewGuid(), ExpectedSettingsIdentity = draft.ExpectedSettingsIdentity ?? "", Text = draft.Text, ContextLabel = draft.Context.Label,
            ContextText = draft.Context.Brief, Attachments = draft.Context.Files };
        var oldCount = Current()?.Messages.Count ?? 0;
        var autoTitle = oldCount == 0 && Current()?.Title == DotUi.Text("NewConversationTitle");
        _sending = true;
        Run(async token =>
        {
            try
            {
                _state = await _service.SendAsync(request, token);
                if (autoTitle && !string.IsNullOrWhiteSpace(request.Text))
                {
                    var title = string.Join(" ", request.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                    if (title.Length > 48)
                    {
                        var length = char.IsHighSurrogate(title[47]) ? 47 : 48;
                        title = title[..length] + "…";
                    }
                    var rename = new DotRenameRequest(id, title);
                    _state = await _service.RenameConversationAsync(rename, token);
                }
            }
            catch
            {
                _state = await _service.ReadAsync(token);
                throw;
            }
            finally
            {
                _sending = false;
                var updated = _state.Conversations.FirstOrDefault(conversation => conversation.Id == id);
                if (updated is not null && updated.Messages.Any(message => message.Role == DotMessageRole.User && message.RequestId == request.RequestId))
                {
                    _drafts.Remove(id);
                    if (_selected == id)
                        ApplyDraft();
                }
            }
        });
    }

    private void RefreshMailbox()
    {
        if (!_preview && _state.Settings.Enabled && _state.ConnectionVerified)
            Run(async token => _state = await _service.PollAsync(token));
    }

    private void CheckStatus()
    {
        var identity = DotWorkspaceRules.Identity(_state.Settings);
        var uncertain = Current()?.Messages.LastOrDefault(message => message.Role == DotMessageRole.User && message.MailboxIdentity == identity && !message.UncertaintyAbandoned && message.Delivery is DotDeliveryStatus.Uncertain or DotDeliveryStatus.Sending);
        if (uncertain is not null)
            Run(async token => _state = await _service.ReconcileAsync(uncertain.RequestId, token));
        else
            RefreshMailbox();
    }

    private void ReconfirmDraft()
    {
        if (_selected is not { } id || !IsStaleDraft() || TopLevel.GetTopLevel(_main) is not Window owner)
            return;
        var expected = DotWorkspaceRules.DraftIdentity(_state);
        var draft = Draft();
        var body = $"{DotUi.Text("ReconfirmDraftWarning")}\n{_state.Settings.Sender} → {_state.Settings.Recipient}";
        var text = (DotUi.Text("ReconfirmDraft"), body);
        Run(async token =>
        {
            var choice = await ChoiceDialog.ShowDangerAsync(owner, text, DotUi.Text("ReconfirmDraft"), UiText.Get("CancelAction"));
            if (choice == 0 && _selected == id && Draft() == draft)
            {
                _state = await _service.ReadAsync(token);
                if (expected == DotWorkspaceRules.DraftIdentity(_state) && _state.ConnectionVerified)
                    _drafts[id] = draft with { ExpectedSettingsIdentity = expected };
            }
        });
    }

    private void AbandonUncertain(DotMessage message)
    {
        if (TopLevel.GetTopLevel(_main) is not Window owner)
            return;
        var text = (DotUi.Text("SetAside"), DotUi.Text("SetAsideWarning"));
        Run(async token =>
        {
            var choice = await ChoiceDialog.ShowDangerAsync(owner, text, DotUi.Text("SetAside"), UiText.Get("CancelAction"));
            if (choice == 0)
                _state = await _service.AbandonUncertainAsync(message.RequestId, token);
        });
    }

    private void SaveConnection(DotConnectionSettings settings, string password)
    {
        if (_preview)
            return;
        Run(async token =>
        {
            var reference = MailKitDotMailTransport.CredentialReference(settings);
            var changed = settings with { CredentialReference = reference };
            DotWorkspaceState saved;
            try
            {
                DotWorkspaceRules.RequireSettings(changed);
                saved = await _service.SaveSettingsAsync(changed, async credentialToken =>
                {
                    if (!string.IsNullOrEmpty(password))
                        await _secrets.SetAsync(reference, password, credentialToken);
                    else if (string.IsNullOrEmpty(await _secrets.GetAsync(reference, credentialToken)))
                        throw new InvalidOperationException("No connection password.");
                }, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                _state = await _service.ReadAsync(token);
                _connection.Show(_state, preserveFields: true, busy: true);
                _connection.Status(DotUi.Text("MailConnectionSaveFailed"));
                return;
            }
            _state = saved;
            _connection.Show(saved, preserveFields: false, busy: true);
            await CheckConnectionAsync(DotWorkspaceRules.DraftIdentity(saved), token);
        });
    }

    private void TestConnection(string expectedIdentity)
    {
        if (!_preview)
            Run(token => CheckConnectionAsync(expectedIdentity, token));
    }

    private async Task CheckConnectionAsync(string expectedIdentity, CancellationToken token)
    {
        DotConnectionResult result;
        try
        {
            result = await _service.TestConnectionAsync(expectedIdentity, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            result = new DotConnectionResult(false);
        }
        _state = await _service.ReadAsync(token);
        _connection.Show(_state, preserveFields: true, busy: true);
        _connection.Status(DotUi.Text(DotStatusPresentation.Connection(expectedIdentity, _state, result)));
    }

    private void Disconnect()
    {
        if (!_preview)
            Run(async token => _state = await _service.DisconnectAsync(token));
    }

    private void Run(Func<CancellationToken, Task> action)
    {
        if (_busy || _closed || _preview)
            return;
        _operation = ExecuteAsync(action);
    }

    private async Task ExecuteAsync(Func<CancellationToken, Task> action)
    {
        _busy = true;
        _error.IsVisible = false;
        Render();
        try { await action(_lifetime.Token); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception)
        {
            _error.Text = DotUi.Text("OperationFailed");
            _error.IsVisible = true;
        }
        finally
        {
            _busy = false;
            if (!_closed)
                Render();
        }
    }

    private void RenderRows()
    {
        _rows.Children.Clear();
        var query = _search.Text?.Trim() ?? "";
        var conversations = _state.Conversations.OrderByDescending(conversation => conversation.UpdatedAt).ToArray();
        var earlier = false;
        var today = false;
        var count = 0;
        for (var index = 0; index < conversations.Length; index++)
        {
            var conversation = conversations[index];
            if (!conversation.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                continue;
            var isToday = conversation.UpdatedAt.LocalDateTime.Date == DateTime.Today;
            if (isToday && !today)
            {
                _rows.Children.Add(Section("Today"));
                today = true;
            }
            if (!isToday && !earlier)
            {
                _rows.Children.Add(Section("Earlier"));
                earlier = true;
            }
            count++;
            var title = DotUi.Body(conversation.Title, "strong");
            title.FontSize = 12.5;
            title.LineHeight = 18;
            title.TextWrapping = TextWrapping.NoWrap;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.MaxLines = 1;
            var status = DotStatusPresentation.For(conversation);
            var info = DotUi.Body($"{DotUi.Text(status)} · {conversation.UpdatedAt.LocalDateTime:t}", "dot-meta");
            info.FontSize = 10.5;
            info.MaxLines = 1;
            info.TextTrimming = TextTrimming.CharacterEllipsis;
            var body = new StackPanel { Spacing = 3, Children = { title, info } };
            var glyph = DotActivityView.ConversationMarker(DotStatusPresentation.Tone(status));
            var marker = new Border { Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0), Child = glyph };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8, Children = { marker, body } };
            Grid.SetColumn(body, 1);
            var button = new Button { Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            button.Classes.AddRange(["quiet", "dot-conversation"]);
            button.Padding = new Thickness(8);
            button.BorderThickness = new Thickness(0);
            button.MinHeight = 47;
            button.Classes.Set("selected", conversation.Id == _selected);
            AutomationProperties.SetName(button, conversation.Title);
            button.Click += (_, _) => Select(conversation.Id);
            _rows.Children.Add(button);
        }
        if (count == 0)
            _rows.Children.Add(DotUi.Body(DotUi.Text(conversations.Length == 0 ? "NoConversations" : "NoMatches"), "muted small"));
    }

    private static TextBlock Section(string key)
    {
        var label = DotUi.Label(key, "section-label faint");
        label.FontSize = 10.5;
        label.LetterSpacing = .84;
        label.LineHeight = 15;
        label.Margin = new Thickness(8, 8, 0, 4);
        return label;
    }

    private void Render()
    {
        RenderRows();
        var current = Current();
        var context = Draft().Context;
        var status = !_state.Settings.Enabled ? "NotConnected" : !_state.ConnectionVerified ? "ConnectionUnverified" : current is null ? "Ready" : DotStatusPresentation.For(current);
        _sidebarConnection.Text = DotUi.Text(_state.ConnectionVerified ? "RelayConnected" : "NotConnected");
        _sidebarMarker.Content = DotActivityView.Marker(_state.ConnectionVerified ? "success" : "warning");
        _relay.Content = DotActivityView.Relay(_state, status, OpenConnection);
        _heading.Text = current?.Title ?? DotUi.Text("PersonalDot");
        ToolTip.SetTip(_heading, _heading.Text);
        _headingContext.Text = "· " + (context.Project is null ? DotUi.Text("PersonalConversation") : $"{Path.GetFileName(context.Project)} · {DotUi.Text("OptionalContext")}");
        _headingContext.MaxLines = 1;
        _headingContext.TextTrimming = TextTrimming.CharacterEllipsis;
        var footerStatus = _state.PollError is not null ? "PollFailed" : status;
        _footer.Text = (_preview ? DotUi.Text("PreviewOnly") + " · " : "") + DotUi.Text(footerStatus);
        var footerTone = footerStatus switch
        {
            "Ready" => "success",
            "NotConnected" or "ConnectionUnverified" or "PollFailed" => "warning",
            _ => DotStatusPresentation.Tone(footerStatus),
        };
        _footerMarker.Content = DotActivityView.Marker(footerTone);
        _footerContext.Text = context.Project is null ? DotUi.Text("NoProject") : $"{Path.GetFileName(context.Project)} · {DotUi.Text("OptionalContext")}";
        _new.IsEnabled = !_busy && !_preview;
        _send.IsEnabled = CanSend();
        _draftReview.IsVisible = IsStaleDraft();
        _reconfirm.IsEnabled = !_busy && !_preview && _state.ConnectionVerified;
        _attachment.IsEnabled = _context.IsEnabled = current is not null && !_busy && CanShowChat();
        _prompt.PlaceholderText = DotUi.Text(CanShowChat() ? "Prompt" : "ConnectFirst");
        var contextLabel = context.Project is null ? DotUi.Text("MessageOnly") : $"{Path.GetFileName(context.Project)} · {context.Label}";
        var contextText = DotUi.Body(contextLabel, "muted small");
        contextText.MaxWidth = 155;
        contextText.FontWeight = FontWeight.Normal;
        contextText.TextWrapping = TextWrapping.NoWrap;
        contextText.TextTrimming = TextTrimming.CharacterEllipsis;
        _context.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { new LineIcon { Data = IconGeometry.Layers, Width = 14, Height = 14 }, contextText, new LineIcon { Data = IconGeometry.ChevronDown, Width = 12, Height = 12 } } };
        _headerContext.IsEnabled = _context.IsEnabled && IsContextHeaderAvailable();
        _prompt.IsEnabled = current is not null && !_sending && CanShowChat();
        _chatTab.Classes.Set("selected", _tab == "Chat" && !_editingConnection);
        _tasksTab.Classes.Set("selected", _tab == "Tasks" && !_editingConnection);
        _graphTab.Classes.Set("selected", _tab == "Graph" && !_editingConnection);
        _connection.IsEnabled = !_busy;
        if (_editingConnection)
        {
            _connection.Show(_state, preserveFields: true, busy: _busy);
            _body.Content = _connection;
        }
        else if (_tab == "Tasks")
        {
            _tasks.Show(current?.LatestReport, current?.ReportTrust);
            _body.Content = _tasks;
        }
        else if (_tab == "Graph")
        {
            var tasks = current?.LatestReport?.Tasks ?? [];
            if (current is not null && !_graphs.ContainsKey(current.Id))
                _graphs.Add(current.Id, new DotGraphLayout());
            var graph = current is null ? new DotGraphLayout() : _graphs[current.Id];
            _graph.Show(tasks, graph, current?.LatestReport?.Status);
            _body.Content = _graph;
        }
        else
        {
            _body.Content = _chat;
            RenderMessages(current);
        }
        if (_tryExample is not null)
            _tryExample.IsEnabled = CanTryExample();
        RenderDetails(current);
        UpdateLayout();
    }

    private bool CanShowChat() => _state.Settings.Enabled || Current()?.Messages.Count is > 0;

    private bool IsContextHeaderAvailable() => _tab == "Chat" && !_editingConnection && CanShowChat();

    private void UpdateLayout()
    {
        var showChatDetails = !_editingConnection && _tab == "Chat";
        var details = _detailsOpen && showChatDetails;
        var compact = _main.Bounds.Width > 0 && _main.Bounds.Width < 800;
        _graph.Margin = new Thickness(_main.Bounds.Width <= 528 ? 10 : 15);
        _header.IsVisible = !_editingConnection;
        _titleDetails.IsVisible = _detailsButton.IsVisible = showChatDetails;
        _titleDetails.Classes.Set("selected", details);
        _detailsButton.Classes.Set("selected", details);
        _headerContext.IsVisible = IsContextHeaderAvailable();
        _heading.MaxWidth = _main.Bounds.Width switch
        {
            > 0 and <= 528 => 94,
            > 528 and < 700 => 132,
            _ => 250,
        };
        _detailRail.IsVisible = details;
        if (details && compact && _contextHost.Content is not null)
            CloseContext();
        _body.IsVisible = !details || !compact;
        _page.ColumnDefinitions[0].Width = details && compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        _page.ColumnDefinitions[1].Width = details ? compact ? new GridLength(1, GridUnitType.Star) : new GridLength(292) : new GridLength(0);
        _headingContext.IsVisible = _main.Bounds.Width is <= 528 or >= 630;
    }

    private void RenderMessages(DotConversation? current)
    {
        var revision = current is null ? "" : string.Join("|", current.Messages.Select(message =>
            $"{message.Id}:{message.Delivery}:{message.Trust}:{message.UncertaintyAbandoned}"));
        revision += $"|{current?.LatestReport?.Status}:{current?.ReportAt}:{current?.ReportTrust}|{_state.Settings.Enabled}|{_state.ConnectionVerified}|{DotWorkspaceRules.Identity(_state.Settings)}|{_preview}";
        revision += string.Join("|", _state.Quarantine.Where(mail => mail.ConversationId == current?.Id).Select(mail => $"{mail.MessageId}:{mail.MailboxIdentity}:{mail.CanAccept}"));
        if (_shownConversation == current?.Id && _messageRevision == revision)
            return;
        _messageRevision = revision;
        var changed = _shownConversation != current?.Id || _shownMessageCount != current?.Messages.Count;
        _shownConversation = current?.Id;
        _shownMessageCount = current?.Messages.Count ?? 0;
        _messages.Children.Clear();
        _tryExample = null;
        var empty = current is null || current.Messages.Count == 0;
        if (empty)
        {
            var info = new LineIcon { Data = IconGeometry.Info, Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Top };
            info.Classes.Add("info");
            var notice = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10,
                Children = { info, DotUi.Body(DotUi.Text("ExternalHelp"), "muted small") } };
            Grid.SetColumn(notice.Children[1], 1);
            var banner = DotUi.Card(notice);
            banner.Padding = new Thickness(12, 10);
            banner.Classes.Add("dot-intro");
            _messages.Children.Add(banner);
            _messages.Children.Add(RenderSetup());
        }
        else if (!_state.Settings.Enabled)
        {
            var action = DotUi.Button("ConfigureConnection", "primary");
            action.Click += (_, _) => OpenConnection();
            var disconnected = new StackPanel { Spacing = 8, Children = { DotUi.Label("ConnectPersonalDot", "dot-heading"), DotUi.Body(DotUi.Text("ConnectHelp"), "muted"), action } };
            _messages.Children.Add(DotUi.Card(disconnected));
        }
        if (current is not null)
        {
            var lastRequest = current.Messages.LastOrDefault(message => message.Role == DotMessageRole.User);
            for (var index = 0; index < current.Messages.Count; index++)
            {
                var message = current.Messages[index];
                _messages.Children.Add(Message(message));
                if (!ReferenceEquals(message, lastRequest))
                {
                    if (message is { Role: DotMessageRole.User, UncertaintyAbandoned: false, Delivery: DotDeliveryStatus.Uncertain or DotDeliveryStatus.Sending })
                        _messages.Children.Add(DeliveryNotice(message));
                    continue;
                }
                _messages.Children.Add(DotActivityView.Timeline(current, showTask: true));
                if (current.LatestReport?.Tasks.Count > 0)
                    _messages.Children.Add(DotActivityView.Orchestration(current, SelectTab));
            }
            if (current.LatestReport is { } report)
                _messages.Children.Add(ReportCard(current, report));
            if (lastRequest is { UncertaintyAbandoned: false, Delivery: DotDeliveryStatus.Uncertain or DotDeliveryStatus.Sending })
                _messages.Children.Add(DeliveryNotice(lastRequest));
            RenderQuarantine(current);
        }
        if (changed)
            Dispatcher.UIThread.Post(() =>
            {
                if (empty)
                    _transcript.Offset = default;
                else
                    _transcript.ScrollToEnd();
            }, DispatcherPriority.Background);
    }

    private Control DeliveryNotice(DotMessage message)
    {
        var check = DotUi.Button("CheckStatus", "compact");
        check.IsEnabled = !_preview && _state.ConnectionVerified && message.MailboxIdentity == DotWorkspaceRules.Identity(_state.Settings);
        check.Click += (_, _) => Run(async token => _state = await _service.ReconcileAsync(message.RequestId, token));
        var abandon = DotUi.Button("SetAside", "quiet compact");
        abandon.IsEnabled = check.IsEnabled;
        abandon.Click += (_, _) => AbandonUncertain(message);
        var icon = new LineIcon { Data = IconGeometry.TriangleAlert, Width = 14, Height = 14 };
        icon.Classes.Add("warning");
        var status = message.Delivery == DotDeliveryStatus.Sending ? "Sending" : "Uncertain";
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { icon, DotUi.Label(status, "dot-section warning") } };
        var explanation = DotUi.Body(DotUi.Text("BeforeResend"), "muted small");
        var actions = new WrapPanel { Children = { check, abandon } };
        var body = new StackPanel { Spacing = 6, Children = { heading, explanation, actions } };
        var notice = DotUi.Card(body, "ParleyWarningTintBrush");
        notice[!Border.BorderBrushProperty] = new DynamicResourceExtension("ParleyWarningEdgeBrush");
        return notice;
    }

    private Control Message(DotMessage message)
    {
        var own = message.Role == DotMessageRole.User;
        var author = own ? DotUi.Text("You") : DotUi.Text("DotShort");
        if (!own)
            author += " · " + DotUi.Text(message.Trust == DotMessageTrust.UserAccepted ? "UserAccepted" : "Authenticated");
        var title = DotUi.Body($"{author} · {message.At.LocalDateTime:g}", "dot-meta");
        var text = new SelectableTextBlock { Text = message.Text, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.Normal, LetterSpacing = .13 };
        text.FontSize = 13.5;
        text.LineHeight = 22;
        Control header = title;
        if (!own)
        {
            var reply = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 7, Children = { DotUi.Mark(14), title } };
            Grid.SetColumn(title, 1);
            header = reply;
        }
        var content = new StackPanel { Spacing = 5, Children = { header, text } };
        if (own)
        {
            var deliveryText = message.UncertaintyAbandoned ? DotUi.Text("UncertaintySetAside") : DotUi.Text("Delivery" + message.Delivery);
            var delivery = DotUi.Body($"{DotUi.Text("Delivery")}: {deliveryText} · {message.ContextLabel}", "muted small");
            content.Children.Add(delivery);
        }
        for (var index = 0; index < message.Attachments.Count; index++)
        {
            var attachment = message.Attachments[index];
            content.Children.Add(DotUi.Body($"{attachment.Name} · {attachment.Bytes.Length / 1024} KB", "mono muted"));
        }
        if (!own)
            return content;
        var bubble = DotUi.Card(content, "ParleyRaisedBrush");
        bubble.HorizontalAlignment = HorizontalAlignment.Right;
        bubble.CornerRadius = new CornerRadius(14, 14, 4, 14);
        bubble.BorderThickness = new Thickness(0);
        bubble.Padding = new Thickness(14, 10);
        bubble.MaxWidth = 600;
        return bubble;
    }

    private Control ReportCard(DotConversation conversation, DotReport report)
    {
        var state = DotGraphReportPresentation.RootStatus(report.Status);
        var status = DotUi.Tag(state.Label, state.Tone);
        var trust = DotUi.Label("LatestReport", "dot-meta");
        var source = DotUi.Text(conversation.ReportTrust == DotMessageTrust.UserAccepted ? "UserAccepted" : "Authenticated");
        trust.Text += $" · {source}";
        trust.TextWrapping = TextWrapping.Wrap;
        var summary = DotUi.Body(report.Summary);
        summary.FontSize = 13.5;
        summary.LineHeight = 22;
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(report.Question is { Length: > 0 } ? trust : DotUi.Row(trust, status));
        body.Children.Add(summary);
        if (report.Question is { Length: > 0 } question)
        {
            var icon = new LineIcon { Data = IconGeometry.MessageSquareText, Width = 16, Height = 16 };
            var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 9,
                Children = { icon, DotUi.Body(DotUi.Text("DecisionRequested"), "dot-section") } };
            Grid.SetColumn(heading.Children[1], 1);
            var header = new Border { Child = DotUi.Row(heading, status), Padding = new Thickness(13, 12), BorderThickness = new Thickness(0, 0, 0, 1) };
            header[!Border.BorderBrushProperty] = new DynamicResourceExtension("ParleyBorderBrush");
            var reply = DotUi.Button("Reply", "primary");
            reply.HorizontalAlignment = HorizontalAlignment.Stretch;
            reply.HorizontalContentAlignment = HorizontalAlignment.Center;
            reply.Click += (_, _) =>
            {
                if (_detailsOpen && !_body.IsVisible)
                    ToggleDetails();
                _prompt.Focus();
            };
            var prompt = DotUi.Body(question, "strong");
            var content = new StackPanel { Margin = new Thickness(14, 12), Spacing = 8, Children = { prompt, reply, DotUi.Body(DotUi.Text("ReplyInConversation"), "dot-meta") } };
            var panel = new StackPanel { Children = { header, content } };
            var card = DotUi.Card(panel);
            card.Padding = new Thickness(0);
            card[!Border.BorderBrushProperty] = new DynamicResourceExtension("ParleyLine2Brush");
            body.Children.Add(card);
        }
        return body;
    }

    private bool CanTryExample() => !_busy && !_sending && _prompt.IsEnabled;

    private Control RenderSetup()
    {
        var connected = _state.Settings.Enabled;
        var action = !connected ? DotUi.Button("ConfigureConnection", "primary") :
            _selected is null ? DotUi.Button("NewConversation", "primary") : DotUi.Button("TryExample");
        action.HorizontalAlignment = HorizontalAlignment.Center;
        if (connected && _selected is not null)
            _tryExample = action;
        else
            action.IsEnabled = !connected || !_preview && !_busy;
        action.Click += (_, _) =>
        {
            if (!connected)
            {
                OpenConnection();
                return;
            }
            if (_selected is null)
            {
                NewConversation();
                return;
            }
            if (!CanTryExample())
                return;
            if (string.IsNullOrEmpty(_prompt.Text))
            {
                _prompt.Text = DotUi.Text("Example");
                _prompt.CaretIndex = _prompt.Text.Length;
            }
            _prompt.Focus();
        };
        var mark = DotUi.Mark(43);
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        var title = DotUi.Label(connected ? "IdleTitle" : "ConnectPersonalDot", "dot-heading");
        title.TextAlignment = TextAlignment.Center;
        var text = DotUi.Body(DotUi.Text(connected ? "EmptyConversation" : "ConnectHelp"));
        text.Classes.Add("muted");
        text.TextAlignment = TextAlignment.Center;
        var content = new StackPanel { MaxWidth = 364, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Children = { mark, title, text, action } };
        content.Classes.Add("dot-empty");
        return content;
    }

    private void RenderDetails(DotConversation? conversation)
    {
        var body = new StackPanel { Spacing = 10 };
        var close = DotUi.Icon("Details", IconGeometry.Close);
        close.Click += (_, _) => ToggleDetails();
        body.Children.Add(DotUi.Row(DotUi.Label("Details", "dot-section"), close));
        if (conversation is not null)
        {
            var rename = DotUi.Button("Rename", "quiet compact");
            rename.IsEnabled = !_busy && !_preview;
            var input = new TextBox { Text = conversation.Title, MaxLength = 256, PlaceholderText = DotUi.Text("RenamePrompt") };
            var apply = DotUi.Button("Apply", "primary compact");
            var edit = new StackPanel { Width = 260, Spacing = 6, Children = { DotUi.Label("RenamePrompt", "label"), input, apply } };
            var menu = new Flyout { Content = edit };
            rename.Flyout = menu;
            apply.Click += (_, _) =>
            {
                var title = input.Text?.Trim() ?? "";
                if (string.IsNullOrWhiteSpace(title))
                    return;
                menu.Hide();
                var request = new DotRenameRequest(conversation.Id, title);
                Run(async token => _state = await _service.RenameConversationAsync(request, token));
            };
            body.Children.Add(rename);
        }
        var connected = _state.ConnectionVerified ? "ConnectionVerified" : "NotConnected";
        var check = DotUi.Button("CheckStatus", "compact");
        check.Click += (_, _) => CheckStatus();
        check.IsEnabled = !_busy && !_preview && _state.Settings.Enabled;
        var connection = new StackPanel { Spacing = 6, Children =
        {
            DotUi.Label("Connection", "strong"), DotUi.Label(connected, "muted small"),
            DotUi.Body(DotUi.Text("AsynchronousChannel"), "small"), check
        }};
        body.Children.Add(DotUi.Card(connection));
        body.Children.Add(DotActivityView.Timeline(conversation));
        var context = Draft().Context;
        var change = DotUi.Button("EditContext", "quiet compact");
        change.Click += (_, _) => { SelectTab("Chat"); OpenContext(); };
        var contextBody = new StackPanel { Spacing = 6, Children =
        {
            DotUi.Row(DotUi.Label("ContextToSend", "strong"), change),
            DotUi.Body(context.Project is null ? DotUi.Text("NoProject") : Path.GetFileName(context.Project), "small"),
            DotUi.Body(context.Label, "muted small"), DotUi.Body(DotUi.Text("ContextHelp"), "muted small")
        }};
        for (var index = 0; index < context.Files.Count; index++)
            contextBody.Children.Add(DotUi.Body($"{context.Files[index].Name} · {context.Files[index].Bytes.Length / 1024} KB", "caption"));
        body.Children.Add(DotUi.Card(contextBody));
        var count = _state.Quarantine.Count;
        if (count > 0)
        {
            var held = new StackPanel { Spacing = 5, Children = { DotUi.Body($"{DotUi.Text("Quarantine")}: {count}. {DotUi.Text("QuarantineHelp")}", "warning small") } };
            var last = _state.Quarantine.TakeLast(5).ToArray();
            for (var index = 0; index < last.Length; index++)
                held.Children.Add(DotUi.Body($"{last[index].From} · {last[index].Reason}", "caption"));
            body.Children.Add(DotUi.Card(held));
        }
        if (conversation?.LatestReport is { } report)
            body.Children.Add(ReportCard(conversation, report));
        _details.Content = body;
    }

    private void RenderQuarantine(DotConversation conversation)
    {
        for (var index = 0; index < _state.Quarantine.Count; index++)
        {
            var mail = _state.Quarantine[index];
            if (!mail.CanAccept || mail.ConversationId != conversation.Id)
                continue;
            var accept = DotUi.Button("AcceptReply", "compact");
            accept.IsEnabled = !_preview;
            accept.Click += (_, _) =>
            {
                var request = new DotAcceptReplyRequest(mail.MessageId, mail.MailboxIdentity);
                Run(async token => _state = await _service.AcceptReplyAsync(request, token));
            };
            var text = new SelectableTextBlock { Text = mail.Text, TextWrapping = TextWrapping.Wrap };
            var body = new StackPanel { Spacing = 7, Children =
            {
                DotUi.Label("UnverifiedReply", "warning strong"), DotUi.Body(mail.From, "caption"), DotUi.Body(mail.Subject, "strong small"),
                DotUi.Body(DotUi.Text("AcceptHelp"), "muted small"), text, accept
            }};
            _messages.Children.Add(DotUi.Card(body));
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_closed)
            return;
        _closed = true;
        _timer.Stop();
        try { await _lifetime.CancelAsync(); }
        finally
        {
            try { await _operation; }
            finally { _lifetime.Dispose(); }
        }
    }
}
