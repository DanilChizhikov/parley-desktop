using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Parley.Desktop.Appearance;

namespace Parley.Desktop.PersonalDot.Views;

internal static class DotActivityView
{
    internal static Control Relay(DotWorkspaceState state, string status, Action configure)
    {
        var subtitle = DotUi.Label("ExternalRelay", "dot-meta");
        var identity = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center,
            Children = { DotUi.Mark(16), DotUi.Label("Name", "strong small"), subtitle } };
        var connected = DotUi.Label(state.ConnectionVerified ? !string.IsNullOrEmpty(state.Settings.RelayEndpoint) ? "RelayReachable" : "RelayConnected" : "NotConnected", "small muted");
        var settings = DotUi.Icon("ConnectionSettings", IconGeometry.Settings);
        settings.Click += (_, _) => configure();
        var details = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center,
            Children = { Marker(state.ConnectionVerified ? "success" : "warning"), connected, settings } };
        ToolTip.SetTip(details, DotUi.Text(status));
        var row = DotUi.Row(identity, details);
        var strip = new Border { Child = row, Padding = new Thickness(12, 8), BorderThickness = new Thickness(0, 0, 0, 1) };
        strip[!Border.BorderBrushProperty] = new DynamicResourceExtension("ParleyBorderBrush");
        strip.SizeChanged += (_, _) => subtitle.IsVisible = strip.Bounds.Width > 430;
        return strip;
    }

    internal static Control Timeline(DotConversation? conversation, bool showTask = false)
    {
        var body = new StackPanel { Spacing = 8 };
        if (!showTask)
            body.Children.Add(DotUi.Label("Activity", "dot-section"));
        var request = conversation?.Messages.LastOrDefault(message => message.Role == DotMessageRole.User);
        if (request is null)
        {
            body.Children.Add(DotUi.Body(DotUi.Text("NoRequestSent"), "muted small"));
            return DotUi.Card(body);
        }

        if (showTask)
        {
            var status = DotStatusPresentation.For(conversation!);
            var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, Children = { DotUi.Mark(), DotUi.Label("ExternalTask", "dot-section") } };
            var tag = DotUi.Tag(DotUi.Text(status), DotStatusPresentation.Tone(status));
            var header = new Border { Child = DotUi.Row(title, tag), Padding = new Thickness(13, 12), Margin = new Thickness(-14, -12, -14, 4), BorderThickness = new Thickness(0, 0, 0, 1) };
            header[!Border.BorderBrushProperty] = new DynamicResourceExtension("ParleyBorderBrush");
            body.Children.Add(header);
            var fields = DotUi.Fields(("Transport", DotUi.Text(conversation!.RelayMode ? "HttpsRelay" : "EmailRelay")), ("Execution", DotUi.Text("Managed")),
                ("ScopeSent", request.ContextLabel), ("Updates", DotUi.Text("AsyncReplies")));
            body.Children.Add(fields);
        }
        var events = new List<(string Title, string Detail, string Tone)>();
        events.Add(("QueuedLocally", $"{DotUi.Text("RequestPrepared")} · {request.At.LocalDateTime:g}", "success"));
        if (request.Delivery == DotDeliveryStatus.Queued)
            events.Add(("WaitingToSend", DotUi.Text("NotDelivered"), "working"));
        else if (request.Delivery == DotDeliveryStatus.Accepted)
            events.Add((conversation!.RelayMode ? "RelayAcceptedOnly" : "DeliveryConfirmed", DotUi.Text(conversation.RelayMode ? "RelayAcceptedHelp" : "DeliveryResolvedHelp"), "success"));
        else if (request.Delivery is DotDeliveryStatus.Uncertain or DotDeliveryStatus.Sending)
            events.Add((request.UncertaintyAbandoned ? "UncertaintySetAside" : "Uncertain", DotUi.Text("BeforeResend"), "warning"));
        else if (request.Delivery == DotDeliveryStatus.Rejected)
            events.Add(("Rejected", DotUi.Text("NotSent"), "danger"));

        var received = conversation!.Messages.Where(message => message.Role is DotMessageRole.Dot or DotMessageRole.Progress && message.RequestId == request.RequestId).ToArray();
        for (var index = Math.Max(0, received.Length - 3); index < received.Length; index++)
        {
            var message = received[index];
            var trust = DotUi.Text(conversation.RelayMode ? "RelayEvidence" : message.Trust == DotMessageTrust.UserAccepted ? "UserAccepted" : "Authenticated");
            events.Add((message.Role == DotMessageRole.Progress ? "RelayProgress" : "ReplyReceived", $"{trust} · {message.At.LocalDateTime:g}", "success"));
        }
        if (conversation.LatestReport is { } report && report.RequestId == request.RequestId)
        {
            var when = conversation.ReportAt?.LocalDateTime.ToString("g") ?? DotUi.Text("NotReported");
            var status = DotStatusPresentation.For(conversation);
            events.Add(("LatestReport", $"{DotUi.Text(status)} · {when}", DotStatusPresentation.Tone(status)));
            if (report.Status == DotReportStatus.Working)
                events.Add(("NextReplyPending", DotUi.Text("NoLiveTelemetry"), "working"));
            if (report.Status == DotReportStatus.Question)
                events.Add(("DecisionRequested", DotUi.Text("ReplyInConversation"), "warning"));
        }
        else if (request.Delivery == DotDeliveryStatus.Accepted && received.Length == 0)
            events.Add(("AwaitingReply", DotUi.Text("NoStatusReceived"), "working"));
        for (var index = 0; index < events.Count; index++)
            AddEvent(body, events[index], index < events.Count - 1);
        var card = DotUi.Card(body);
        if (showTask)
        {
            card.Padding = new Thickness(14, 12);
            card[!Border.BorderBrushProperty] = new DynamicResourceExtension("ParleyLine2Brush");
        }
        return card;
    }

    internal static Control Orchestration(DotConversation conversation, Action<string> open)
    {
        var report = conversation.LatestReport;
        var tasks = report?.Tasks ?? [];
        var completed = tasks.Count(task => task.State == "completed");
        var running = tasks.Count(task => task.State is "running" or "review");
        var waiting = tasks.Count(task => task.State is "queued" or "waiting" or "blocked");
        var row = new WrapPanel { Children =
        {
            Metric(tasks.Count, "Tasks", "strong"), Metric(running, "InProgress", "working"),
            Metric(completed, "TaskCompleted", "success"), Metric(waiting, "Waiting", "muted")
        }};
        var buttons = new WrapPanel();
        var taskButton = DotUi.Button("Tasks", "compact", IconGeometry.ListTodo);
        var graphButton = DotUi.Button("Graph", "compact", IconGeometry.Network);
        taskButton.Click += (_, _) => open("Tasks");
        graphButton.Click += (_, _) => open("Graph");
        taskButton.Margin = new Thickness(0, 0, 8, 0);
        buttons.Children.Add(taskButton);
        buttons.Children.Add(graphButton);
        var when = conversation.ReportAt?.LocalDateTime.ToString("g") ?? DotUi.Text("NotReported");
        var detail = DotUi.Body($"{DotUi.Text("LastReport")}: {when}", "dot-meta");
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new LineIcon { Data = IconGeometry.Network, Width = 14, Height = 14 }, DotUi.Label("Orchestration", "dot-section") } };
        var label = DotUi.Tag(DotUi.Text("ReportedSnapshot"));
        var body = new StackPanel { Spacing = 8, Children = { DotUi.Row(title, label), row, DotUi.Row(detail, buttons) } };
        return DotUi.Card(body);
    }

    internal static Control ConversationMarker(string tone)
    {
        if (tone == "working")
        {
            var spinner = new LineIcon { Data = IconGeometry.Loader, Width = 12, Height = 12 };
            spinner[!LineIcon.ForegroundProperty] = new DynamicResourceExtension("ParleyWorkingBrush");
            return spinner;
        }
        var marker = Marker(tone);
        if (tone == "muted")
            marker.Opacity = .55;
        if (tone != "warning")
            return marker;
        var ring = new Border { Child = marker, CornerRadius = new CornerRadius(6) };
        ring[!Border.BackgroundProperty] = new DynamicResourceExtension("ParleyWarningTintBrush");
        return ring;
    }

    internal static Control Marker(string tone)
    {
        var marker = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center };
        var key = tone switch
        {
            "success" => "ParleyDoneBrush",
            "warning" => "ParleyWarningBrush",
            "danger" => "ParleyDangerBrush",
            "info" => "ParleyInfoBrush",
            "working" => "ParleyWorkingBrush",
            _ => "ParleyFaintBrush",
        };
        marker[!Border.BackgroundProperty] = new DynamicResourceExtension(key);
        return marker;
    }

    private static void AddEvent(StackPanel panel, (string Title, string Detail, string Tone) entry, bool hasNext)
    {
        var done = entry.Tone == "success";
        var icon = new LineIcon { Width = 10, Height = 10, Data = done ? IconGeometry.Check :
            entry.Tone is "danger" or "warning" ? IconGeometry.CircleAlert : IconGeometry.Clock };
        var brush = entry.Tone switch
        {
            "success" => "ParleyDoneBrush",
            "working" => "ParleyWorkingBrush",
            "warning" => "ParleyWarningBrush",
            "danger" => "ParleyDangerBrush",
            _ => "ParleyInfoBrush",
        };
        icon[!LineIcon.ForegroundProperty] = new DynamicResourceExtension(brush);
        var marker = new Border { Width = 15, Height = 15, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0), Child = icon };
        marker[!Border.BorderBrushProperty] = new DynamicResourceExtension(done ? "ParleySuccessEdgeBrush" : brush);
        marker[!Border.BackgroundProperty] = new DynamicResourceExtension(done ? "ParleySuccessTintBrush" : "ParleyCardBrush");
        var lane = new Grid { Width = 15, Children = { marker } };
        if (hasNext)
        {
            var connector = new Border { Width = 1, Margin = new Thickness(0, 19, 0, -10), HorizontalAlignment = HorizontalAlignment.Center };
            connector[!Border.BackgroundProperty] = new DynamicResourceExtension("ParleyLine2Brush");
            lane.Children.Add(connector);
        }
        var text = new StackPanel { Spacing = 2, Children = { DotUi.Body(DotUi.Text(entry.Title), "label"), DotUi.Body(entry.Detail, "dot-meta") } };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("15,*"), ColumnSpacing = 11, Margin = new Thickness(0, 3), Children = { lane, text } };
        Grid.SetColumn(text, 1);
        panel.Children.Add(row);
    }

    private static Control Metric(int count, string key, string tone)
    {
        var number = DotUi.Body(count.ToString(), tone);
        number.FontSize = 11.5;
        number.FontWeight = FontWeight.SemiBold;
        if (tone == "working")
            number[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("ParleyWorkingTextBrush");
        var text = DotUi.Label(key, "small muted");
        text.FontSize = 11.5;
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 0, 14, 4), Children = { number, text } };
    }
}
