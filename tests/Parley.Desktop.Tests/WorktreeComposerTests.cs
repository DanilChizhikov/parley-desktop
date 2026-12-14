using Avalonia.Controls;
using Avalonia.Interactivity;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class WorktreeComposerTests
{
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task FirstSendCreatesOnlyTheSelectedWorkspace(bool isolated, bool loseHead)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await DialogTests.RunAsync(() => VerifyAsync(isolated, loseHead, timeout.Token), timeout.Token);
    }

    private static async Task<bool> VerifyAsync(bool isolated, bool loseHead, CancellationToken token)
    {
        var directory = Directory.CreateTempSubdirectory("parley-composer-");
        var window = new MainWindow(directory.FullName, preview: true) { StartScenario = PreviewScenario.Empty };
        window.Show();
        try
        {
            var pane = window.FindControl<ChatPaneView>("ActiveChatPane")!;
            await UntilAsync(() => pane.UseWorktree.IsVisible && pane.UseWorktree.IsEnabled && pane.PromptInput.IsEnabled, token);
            var project = Path.Combine(directory.FullName, "parley-desktop");
            var storage = Path.Combine(project, ".parley");
            Assert.IsFalse(Directory.Exists(Path.Combine(storage, "sessions")));
            Assert.IsFalse(pane.UseWorktree.IsChecked == true);
            Assert.IsFalse(pane.WorktreeBar.IsVisible);
            var store = new WorkspaceStore(directory.FullName, new OperatingSystemSessionFileLocks());
            if (isolated)
            {
                pane.UseWorktree.IsChecked = true;
                pane.UseWorktree.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await UntilAsync(() => pane.WorktreePreview.IsVisible, token);
                StringAssert.Contains(pane.WorktreeSource.Text, "main");
            }

            var draft = (await store.ReadAsync(token)).Projects.Single().Sessions.Single();
            Assert.AreEqual(isolated, draft.DraftWorktree);
            Assert.IsFalse(Directory.Exists(Path.Combine(storage, "worktrees")));
            if (loseHead)
            {
                var git = new GitCommands(new DesktopProcessRunner());
                string[] arguments = ["symbolic-ref", "HEAD", "refs/heads/unborn"];
                Assert.IsNotNull(await git.ReadAsync(project, arguments, token));
            }

            pane.PromptInput.Text = "Check this project";
            pane.SendButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (loseHead)
            {
                var error = window.FindControl<TextBlock>("WorkspaceError")!;
                await UntilAsync(() => error.IsVisible, token);
                Assert.AreEqual("Check this project", pane.PromptInput.Text);
                Assert.IsTrue(pane.UseWorktree.IsChecked == true);
                Assert.IsFalse(Directory.Exists(Path.Combine(storage, "sessions")));
                var retained = (await store.ReadAsync(token)).Projects.Single().Sessions.Single();
                Assert.AreEqual(draft.Id, retained.Id);
                Assert.IsTrue(retained.DraftWorktree == true);
                return true;
            }

            await UntilAsync(() => pane.WorktreeBar.IsVisible && !pane.UseWorktree.IsVisible, token);
            var saved = (await store.ReadAsync(token)).Projects.Single().Sessions.Single();
            Assert.IsNull(saved.DraftWorktree);
            Assert.AreEqual(isolated, saved.WorktreeBranch is not null);
            Assert.AreEqual(isolated, Directory.Exists(GitWorktrees.WorktreeFolder(project, saved.Id)));
            Assert.AreEqual(isolated, pane.ReviewWorktreeButton.IsVisible);
            await UntilAsync(() => !pane.CancelTurnButton.IsVisible, token);
            return true;
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task UntilAsync(Func<bool> ready, CancellationToken token)
    {
        while (!ready())
        {
            await Task.Delay(20, token);
        }
    }
}
