using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class PlanningStyleTests
{
    [TestMethod]
    public void InterviewInstructionsStayInPlanAndOutOfTheTranscript()
    {
        var profile = new BackendProfile(BackendKind.Codex);
        var options = new ChatOptions { Planning = PlanningStyle.GuidedInterview };
        var serialized = JsonSerializer.Serialize(options);
        var restored = JsonSerializer.Deserialize<ChatOptions>(serialized)!;
        var submission = new ChatSubmission("Explore", profile, PermissionMode.Plan) { Options = restored };
        var prompt = ChatContext.Compose(submission, null);
        StringAssert.Contains(prompt, "GLOSSARY.md");
        StringAssert.Contains(prompt, "docs/adr/");
        StringAssert.Contains(prompt, "recommended answer");
        var displayed = ChatContext.DisplayPrompt(prompt);
        Assert.AreEqual(submission.Prompt, displayed);
        var edit = submission with { Mode = PermissionMode.AcceptEdits };
        var editPrompt = ChatContext.Compose(edit, null);
        Assert.AreEqual(edit.Prompt, editPrompt);
        var legacy = JsonSerializer.Deserialize<ChatOptions>("{}")!;
        Assert.AreEqual(PlanningStyle.None, legacy.Planning);
        Assert.IsFalse(legacy.Matches(restored));
    }

    [TestMethod]
    public async Task MenuSwitchesBetweenInterviewAndRegularPlan()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await DialogTests.RunAsync(VerifyAsync, timeout.Token);
    }

    private static Task<bool> VerifyAsync()
    {
        var picker = new ComboBox { ItemsSource = new[] { PermissionMode.Plan }, SelectedIndex = 0 };
        var selected = PlanningStyle.None;
        var menu = ComposerMenu.Modes(picker, _ => Assert.Fail(), (selected, style => selected = style));
        var rows = menu.Items.OfType<MenuItem>();
        var guided = rows.Single(row => AutomationProperties.GetName(row) == "Guided Interview");
        var click = new RoutedEventArgs(MenuItem.ClickEvent);
        guided.RaiseEvent(click);
        Assert.AreEqual(PlanningStyle.GuidedInterview, selected);
        var plan = rows.Single(row => AutomationProperties.GetName(row) == "Plan");
        var reset = new RoutedEventArgs(MenuItem.ClickEvent);
        plan.RaiseEvent(reset);
        Assert.AreEqual(PlanningStyle.None, selected);
        return Task.FromResult(true);
    }
}
