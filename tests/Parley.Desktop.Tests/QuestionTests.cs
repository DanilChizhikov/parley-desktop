using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Cards;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class QuestionTests
{
    private const string Input = """
        {"questions":[{"id":"a","question":"First?","options":[{"label":"A"},{"label":"B"}]},
        {"id":"b","question":"Second?","multiSelect":true,"options":[{"label":"C"},{"label":"D"}]}]}
        """;

    [TestMethod]
    public async Task PlanForwardsQuestionsAndReviewWithOriginalInputs()
    {
        using var temp = new TemporaryDirectory();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var profile = new BackendProfile(BackendKind.Claude) { Executable = Environment.ProcessPath };
        var locks = new OperatingSystemSessionFileLocks();
        var store = new ChatPersistence(temp.Path, locks);
        var saved = await store.CreateAsync(profile, deadline.Token);
        await using var access = await store.AcquireAsync(saved, deadline.Token);
        JsonNode? answer = null;
        var reviewed = false;

        IReadOnlyList<string> Respond(JsonObject request)
        {
            if ((string?)request["type"] == "control_request")
            {
                var id = request["request_id"]!.ToJsonString();
                return [$$$$"""{"type":"control_response","response":{"subtype":"success","request_id":{{{{id}}}},"response":{}}}"""];
            }

            if ((string?)request["type"] == "user")
            {
                var input = JsonNode.Parse(Input)!.ToJsonString();
                return [$$$$"""{"type":"control_request","request_id":"q","request":{"subtype":"can_use_tool","tool_name":"AskUserQuestion","input":{{{{input}}}}}}"""];
            }

            if ((string?)request["response"]?["request_id"] == "q")
            {
                answer = request["response"]?["response"]?["updatedInput"];
                return ["""{"type":"control_request","request_id":"review","request":{"subtype":"can_use_tool","tool_name":"ExitPlanMode","input":{"plan":"Read README"}}}"""];
            }

            return ["""{"type":"result","subtype":"success","session_id":"replay"}"""];
        }

        await using var replay = new ReplayProcess(Respond);
        using var http = new HttpClient();
        var factory = new BackendFactory(replay, http, null);
        var host = new ChatHost(_ => ValueTask.CompletedTask, (pending, added) =>
        {
            if (added && pending.Call.Name == "AskUserQuestion")
            {
                var form = new ApprovalForm(pending.Call);
                var answers = new Dictionary<string, string[]> { ["b"] = ["D", "Other value"] };
                var decision = form.Answer(answers);
                pending.Respond(decision);
            }
            else if (added)
            {
                reviewed = pending.Call.IsPlanReview;
                var denial = new ApprovalDecision(false);
                pending.Respond(denial);
            }

            return ValueTask.CompletedTask;
        });
        var backend = factory.Create(profile);
        var binding = access.CreateBinding();
        await using var session = new AgentSession(backend, host, binding);
        var tools = new DesktopSessionTools();
        var registry = new ToolRegistry(tools);
        var policy = new SessionToolPolicy(access, registry, tools);
        var context = access.Metadata.CreateContext();
        var turn = new TurnRequest("Plan", context, PermissionMode.Plan) { ToolPolicy = policy };
        var result = await session.RunTurnAsync(turn, deadline.Token);

        Assert.AreEqual(TurnStatus.Completed, result.Status, result.ErrorCode);
        Assert.IsTrue(reviewed);
        Assert.IsTrue(JsonNode.DeepEquals(JsonNode.Parse(Input)!["questions"], answer?["questions"]));
        Assert.AreEqual("""{"Second?":["D","Other value"]}""", answer?["answers"]?.ToJsonString());
    }

    [TestMethod]
    public void FreeTextUsesTheHostMessage()
    {
        var call = new ToolCall("prompt", "ask_user", """{"question":"Which folder?"}""");
        var form = new ApprovalForm(call);
        var answers = new Dictionary<string, string[]> { ["question"] = ["src"] };

        var decision = form.Answer(answers);

        Assert.AreEqual("src", decision.Message);
        Assert.IsNull(decision.UpdatedArgumentsJson);
    }

    [TestMethod]
    public async Task PagesKeepSelectionsAndSkipOnlyTheCurrentQuestion()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await DialogTests.RunAsync(VerifyPagesAsync, timeout.Token);
    }

    private static async Task<bool> VerifyPagesAsync()
    {
        var call = new ToolCall("question", "AskUserQuestion", Input);
        var request = new ApprovalRequest(Guid.NewGuid(), call);
        var pending = new PendingApproval(request);
        var form = new ApprovalForm(call);
        var context = new RequestCardContext(".", false);
        var card = new QuestionCard(pending, form, context);
        var window = new Window { Content = card, Width = 480, Height = 400 };
        window.Show();
        try
        {
            ToggleButton[] Options() => card.GetVisualDescendants().OfType<ToggleButton>()
                .Where(button => button.Classes.Contains("option-toggle")).ToArray();
            void Press(string caption)
            {
                var button = card.GetVisualDescendants().OfType<Button>().Single(item => Equals(item.Content, caption));
                var click = new RoutedEventArgs(Button.ClickEvent);
                button.RaiseEvent(click);
            }

            Options()[1].IsChecked = true;
            card.Advance();
            window.UpdateLayout();
            Options()[0].IsChecked = true;
            Options()[2].IsChecked = true;
            card.GetVisualDescendants().OfType<TextBox>().Single().Text = "Custom";
            card.Previous();
            window.UpdateLayout();
            Assert.IsTrue(Options()[1].IsChecked);
            Press("Skip");
            window.UpdateLayout();
            Assert.IsTrue(Options()[0].IsChecked);
            card.Advance();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var decision = await pending.WaitAsync(timeout.Token);
            Assert.AreEqual("""{"answers":{"b":["C","Custom"]}}""", decision.UpdatedArgumentsJson);
        }
        finally
        {
            window.Close();
        }

        return true;
    }
}
