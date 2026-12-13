using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class SplitChatTests
{
    [TestMethod]
    public async Task ChangingFocusPreservesBothDraftsAndRoutesTheOtherPanesApproval()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        Func<Task<bool>> verify = () => VerifySplitAsync(timeout.Token);
        await DialogTests.RunAsync(verify, timeout.Token);
    }

    private static async Task<bool> VerifySplitAsync(CancellationToken token)
    {
        var directory = Directory.CreateTempSubdirectory("parley-split-");
        var window = new MainWindow(directory.FullName, preview: true)
        {
            StartScenario = PreviewScenario.Permission, StartSplit = true
        };
        window.Show();
        try
        {
            var active = window.FindControl<ChatPaneView>("ActiveChatPane")!;
            await UntilAsync(() => window.GetVisualDescendants().OfType<SplitChatPane>().Any() &&
                active.InteractionCard.IsVisible && active.PromptInput.IsEnabled, token);
            await Task.Delay(300, token);
            await UntilAsync(() => active.PromptInput.IsEnabled &&
                window.GetVisualDescendants().OfType<SplitChatPane>().Single().Pane.PromptInput.IsEnabled, token);
            var other = window.GetVisualDescendants().OfType<SplitChatPane>().Single().Pane;
            active.PromptInput.Text = "permission draft";
            other.PromptInput.Text = "markdown draft";
            Assert.IsTrue(other.PromptInput.Focus());
            await UntilAsync(() => active.PromptInput.Text == "markdown draft" && active.PromptInput.IsEnabled, token);

            other = window.GetVisualDescendants().OfType<SplitChatPane>().Single().Pane;
            Assert.AreEqual("permission draft", other.PromptInput.Text);
            Assert.IsTrue(other.InteractionCard.IsVisible);
            Assert.IsFalse(active.InteractionCard.IsVisible);
            var allow = other.Interaction.GetVisualDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, UiText.Get("AllowOnce")));
            var click = new RoutedEventArgs(Button.ClickEvent);
            allow.RaiseEvent(click);
            await UntilAsync(() => !other.InteractionCard.IsVisible, token);
            Assert.AreEqual("markdown draft", active.PromptInput.Text);
            Assert.AreEqual("permission draft", other.PromptInput.Text);
            Assert.IsFalse(window.FindControl<TextBlock>("WorkspaceError")!.IsVisible);
        }
        finally
        {
            window.Close();
        }
        return true;
    }

    private static async Task UntilAsync(Func<bool> condition, CancellationToken token)
    {
        while (!condition())
        {
            await Task.Delay(20, token);
        }
    }
}
