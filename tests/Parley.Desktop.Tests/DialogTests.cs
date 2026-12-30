using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Shell;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class DialogTests
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() =>
        HeadlessUnitTestSession.StartNew(typeof(DialogTests), AvaloniaTestIsolationLevel.PerAssembly));

    public static AppBuilder BuildAvaloniaApp()
    {
        var options = new AvaloniaHeadlessPlatformOptions();
        return AppBuilder.Configure<App>().UseHeadless(options);
    }

    [TestMethod]
    public async Task EscapeCancelsOnlyTheTopDialogAndRestoresFocus()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await RunAsync(VerifyDialogStackAsync, timeout.Token);
    }

    [TestMethod]
    public async Task ClosingAParentCancelsItsNestedConfirmation()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await RunAsync(VerifyParentClosureAsync, timeout.Token);
    }

    [TestMethod]
    public async Task HeadlessDispatchCompletionDoesNotRunOnUiThread()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var dispatched = RunAsync(async () =>
        {
            Assert.IsTrue(Dispatcher.UIThread.CheckAccess());
            entered.TrySetResult();
            await release.Task.WaitAsync(timeout.Token);
            return true;
        }, timeout.Token);
        try
        {
            await entered.Task.WaitAsync(timeout.Token);
            var continuation = dispatched.ContinueWith(_ => Dispatcher.UIThread.CheckAccess(), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            release.TrySetResult();
            Assert.IsFalse(await continuation.WaitAsync(timeout.Token), "A test continuation must not resume on the headless session dispatcher thread.");
        }
        finally
        {
            release.TrySetResult();
            await dispatched.WaitAsync(timeout.Token);
        }
    }

    [AssemblyCleanup]
    public static async Task DisposeSessionAsync()
    {
        if (!Session.IsValueCreated) return;
        Console.WriteLine("Disposing headless session.");
        Console.Out.Flush();
        await Session.Value.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30));
        Console.WriteLine("Headless session disposed.");
        Console.Out.Flush();
    }

    internal static Task RunAsync(Func<Task<bool>> test, CancellationToken token)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = CompleteAsync(Session.Value.Dispatch(test, token), completion);
        return completion.Task;
    }

    private static async Task CompleteAsync(Task dispatched, TaskCompletionSource completion)
    {
        try
        {
            await dispatched.ConfigureAwait(false);
            completion.SetResult();
        }
        catch (OperationCanceledException error) when (dispatched.IsCanceled) { completion.SetCanceled(error.CancellationToken); }
        catch (Exception error) { completion.SetException(error); }
    }

    private static async Task<bool> VerifyParentClosureAsync()
    {
        var directory = Directory.CreateTempSubdirectory("parley-dialog-");
        var window = new MainWindow(directory.FullName, preview: true) { StartScreen = "empty" };
        window.Show();
        var host = window.FindControl<DialogHost>("Dialogs")!;
        var shell = window.FindControl<Grid>("ShellGrid")!;
        var original = window.FindControl<Button>("EmptyWorkspaceAction")!;
        original.Focus();
        var parent = new DialogView<string?> { Title = "Parent" };
        var parentResult = parent.ShowDialog(window);
        var child = new DialogView<bool> { Title = "Confirmation" };
        var childResult = child.ShowDialog(window);

        parent.Close("complete");

        Assert.AreEqual("complete", await parentResult);
        Assert.IsFalse(await childResult);
        Assert.IsFalse(host.IsOpen);
        Assert.AreEqual(0, host.Children.Count);
        Assert.IsTrue(shell.IsEffectivelyEnabled);
        Assert.IsTrue(original.IsFocused);
        window.Close();
        return true;
    }

    private static async Task<bool> VerifyDialogStackAsync()
    {
        var directory = Directory.CreateTempSubdirectory("parley-dialog-");
        var window = new MainWindow(directory.FullName, preview: true) { StartScreen = "empty" };
        window.Show();
        var host = window.FindControl<DialogHost>("Dialogs")!;
        var shell = window.FindControl<Grid>("ShellGrid")!;
        var original = window.FindControl<Button>("EmptyWorkspaceAction")!;
        original.Focus();
        var workspace = new WorkspaceState();
        var index = new CommandPaletteIndex(workspace, _ => null, (false, true));
        var palette = new CommandPaletteDialog(index, false);
        var first = palette.ShowDialog(window);
        Assert.IsTrue(host.IsOpen);
        Assert.IsFalse(shell.IsEffectivelyEnabled);
        var confirm = new DialogView<int?> { Title = "Confirm" };
        var second = confirm.ShowDialog(window);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.IsTrue(second.IsCompleted);
        Assert.IsNull(await second);
        Assert.IsFalse(first.IsCompleted);
        Assert.IsTrue(palette.IsKeyboardFocusWithin);
        host.Dismiss();
        Assert.IsNull(await first);
        Assert.IsTrue(shell.IsEffectivelyEnabled);
        Assert.IsTrue(original.IsFocused);
        window.Close();
        return true;
    }
}
