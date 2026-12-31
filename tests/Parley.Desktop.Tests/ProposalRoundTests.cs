using Microsoft.VisualStudio.TestTools.UnitTesting;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Cards;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ProposalRoundTests
{
    private const string Round = """
        ```parley-proposals
        [{"title":"Storage","why":"Offline","a":"Files","b":"SQLite","c":"Memory"},
         {"title":"Export","why":"Sharing","a":"JSON","b":"CSV","c":"XML"}]
        ```
        """;

    [TestMethod]
    public void ShortAnswersAndUndoPreserveOpenChoicesAcrossRounds()
    {
        var first = ProposalRound.Parse(Round, null)!;
        Assert.IsFalse(first.TryReply("3C"));
        Assert.IsTrue(first.TryReply("2b"));
        Assert.AreEqual(1, first.Open);
        var feedback = first.Feedback("Check compatibility", false);
        StringAssert.Contains(feedback, "CSV");
        StringAssert.Contains(feedback, "Check compatibility");
        StringAssert.Contains(feedback, "open");
        var next = ProposalRound.Parse(Round, first)!;
        Assert.AreEqual('B', next.Items[1].Choice);
        next.Items[1].Choice = null;
        Assert.AreEqual(2, next.Open);
        var final = next.Feedback("", true);
        StringAssert.Contains(final, "Files");
        StringAssert.Contains(final, "JSON");
        StringAssert.Contains(final, "final plan");
        Assert.AreEqual(0, next.Open);
    }

    [TestMethod]
    public async Task ProposalActionsOnlyRequestASeparatePlanReview()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await DialogTests.RunAsync(VerifyCardAsync, timeout.Token);
    }

    private static Task<bool> VerifyCardAsync()
    {
        var round = ProposalRound.Parse(Round, null)!;
        string? submitted = null;
        var card = new ProposalReviewCard(round, text => submitted = text);
        var input = card.Footer.Children.OfType<TextBox>().Single();
        input.Text = "2b";
        var send = card.Footer.Children.OfType<Button>().First();
        var click = new RoutedEventArgs(Button.ClickEvent);
        send.RaiseEvent(click);
        Assert.AreEqual('B', round.Items[1].Choice);
        Assert.IsNull(submitted);
        var finish = card.Footer.Children.OfType<Button>().Last();
        var accept = new RoutedEventArgs(Button.ClickEvent);
        finish.RaiseEvent(accept);
        StringAssert.Contains(submitted, "final plan");
        StringAssert.Contains(submitted, "CSV");
        Assert.IsFalse(card.Footer.IsEnabled);
        return Task.FromResult(true);
    }

    [TestMethod]
    public void ChangedAlternativesRequireANewDecision()
    {
        var previous = ProposalRound.Parse(Round, null)!;
        previous.TryReply("1A");
        var changed = Round.Replace("Files", "Cloud");
        var next = ProposalRound.Parse(changed, previous)!;
        Assert.AreEqual(2, next.Open);
        Assert.IsNull(ProposalRound.Parse("# Final plan", previous));
        Assert.IsNull(ProposalRound.Parse("```parley-proposals\n[null]\n```", null));
        Assert.IsNull(ProposalRound.Parse("```parley-proposals\n[invalid]\n```", null));
    }
}
