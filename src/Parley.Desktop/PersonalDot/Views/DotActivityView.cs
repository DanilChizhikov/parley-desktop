using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Parley.Desktop.Appearance;

namespace Parley.Desktop.PersonalDot.Views;

internal static class DotActivityView
{
    internal static Control Relay(DotWorkspaceState state, string status)
    {
        var relay = DotUi.Label("Relay", "strong");
        var identity = DotUi.Body(state.Settings.Enabled ? $"{DotUi.Text("Dotmail")} · {DotUi.Text(state.ConnectionVerified ? "ConnectionVerified" : "ConnectionUnverified")}" : DotUi.Text("NotConnected"), "small muted");
        var label = DotUi.Label(status, DotStatusPresentation.Tone(status) + " small");
        var body = new StackPanel { Spacing = 5, Children = { DotUi.Row(relay, label), identity } };
        if (state.Settings.Enabled && !string.IsNullOrWhiteSpace(state.Settings.Recipient))
            body.Children.Add(DotUi.Body(state.Settings.Recipient, "mono muted"));
        return DotUi.Card(body);
    }

    internal static Control Timeline(DotConversation? conversation)
    {
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(DotUi.Label("Activity", "strong"));
        var request = conversation?.Messages.LastOrDefault(message => message.Role == DotMessageRole.User);
        if (request is null)
        {
            body.Children.Add(DotUi.Body(DotUi.Text("NoRequestSent"), "muted small"));
            return DotUi.Card(body);
        }

        AddEvent(body, ("QueuedLocally", $"{DotUi.Text("RequestPrepared")} · {request.At.LocalDateTime:g}", "success"));
        if (request.Delivery == DotDeliveryStatus.Accepted)
            AddEvent(body, ("DeliveryConfirmed", DotUi.Text("DeliveryResolvedHelp"), "success"));
        else if (request.Delivery is DotDeliveryStatus.Uncertain or DotDeliveryStatus.Sending)
            AddEvent(body, (request.UncertaintyAbandoned ? "UncertaintySetAside" : "Uncertain", DotUi.Text("BeforeResend"), "warning"));
        else if (request.Delivery == DotDeliveryStatus.Rejected)
            AddEvent(body, ("Rejected", DotUi.Text("NotSent"), "danger"));

        var received = conversation!.Messages.Where(message => message.Role == DotMessageRole.Dot && message.RequestId == request.RequestId).ToArray();
        for (var index = Math.Max(0, received.Length - 3); index < received.Length; index++)
        {
            var message = received[index];
            var trust = message.Trust == DotMessageTrust.UserAccepted ? DotUi.Text("UserAccepted") : DotUi.Text("Authenticated");
            AddEvent(body, ("ReplyReceived", $"{trust} · {message.At.LocalDateTime:g}", "success"));
        }
        if (conversation.LatestReport is { } report && report.RequestId == request.RequestId)
        {
            var when = conversation.ReportAt?.LocalDateTime.ToString("g") ?? DotUi.Text("NotReported");
            var status = DotStatusPresentation.For(conversation);
            AddEvent(body, ("LatestReport", $"{DotUi.Text(status)} · {when}", DotStatusPresentation.Tone(status)));
            if (report.Status == DotReportStatus.Working)
                AddEvent(body, ("NextReplyPending", DotUi.Text("NoLiveTelemetry"), "info"));
            if (report.Status == DotReportStatus.Question)
                AddEvent(body, ("DecisionRequested", DotUi.Text("ReplyInConversation"), "warning"));
        }
        else if (request.Delivery == DotDeliveryStatus.Accepted && received.Length == 0)
            AddEvent(body, ("AwaitingReply", DotUi.Text("NoStatusReceived"), "info"));
        return DotUi.Card(body);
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
            Metric(tasks.Count, "Tasks", "strong"), Metric(running, "InProgress", "info"),
            Metric(completed, "Completed", "success"), Metric(waiting, "Waiting", "muted")
        }};
        var buttons = new WrapPanel();
        var taskButton = DotUi.Button("Tasks", "compact", IconGeometry.ListTodo);
        var graphButton = DotUi.Button("Graph", "compact", IconGeometry.Network);
        taskButton.Click += (_, _) => open("Tasks");
        graphButton.Click += (_, _) => open("Graph");
        buttons.Children.Add(taskButton);
        buttons.Children.Add(graphButton);
        var when = conversation.ReportAt?.LocalDateTime.ToString("g") ?? DotUi.Text("NotReported");
        var detail = DotUi.Body($"{DotUi.Text("LastReport")}: {when}", "caption");
        var title = DotUi.Label("Orchestration", "strong");
        var label = DotUi.Label("ReportedSnapshot", "caption");
        var body = new StackPanel { Spacing = 8, Children = { DotUi.Row(title, label), row, detail, buttons } };
        return DotUi.Card(body);
    }

    internal static Control Marker(string tone)
    {
        var marker = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center };
        var key = tone switch
        {
            "success" => "ParleySuccessBrush",
            "warning" => "ParleyWarningBrush",
            "danger" => "ParleyDangerBrush",
            "info" => "ParleyInfoBrush",
            _ => "ParleyMutedBrush",
        };
        marker[!Border.BackgroundProperty] = new DynamicResourceExtension(key);
        return marker;
    }

    private static void AddEvent(StackPanel panel, (string Title, string Detail, string Tone) entry)
    {
        var marker = Marker(entry.Tone);
        marker.VerticalAlignment = VerticalAlignment.Top;
        marker.Margin = new Thickness(3, 5, 0, 0);
        var rule = new Border { Width = 1, Margin = new Thickness(0, 16, 0, -8), HorizontalAlignment = HorizontalAlignment.Center };
        rule[!Border.BackgroundProperty] = new DynamicResourceExtension("ParleyBorderBrush");
        var lane = new Grid { Width = 15, Children = { rule, marker } };
        var text = new StackPanel { Spacing = 3, Children = { DotUi.Label(entry.Title, "label"), DotUi.Body(entry.Detail, "caption") } };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("15,*"), ColumnSpacing = 8, Children = { lane, text } };
        Grid.SetColumn(text, 1);
        panel.Children.Add(row);
    }

    private static Control Metric(int count, string key, string tone)
    {
        var number = DotUi.Body(count.ToString(), tone);
        var text = DotUi.Label(key, "small muted");
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 0, 14, 4), Children = { number, text } };
    }
}
