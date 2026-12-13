using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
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

    [AssemblyCleanup]
    public static async Task DisposeSessionAsync()
    {
        if (Session.IsValueCreated)
        {
            await Task.Run(Session.Value.Dispose);
        }
    }

    internal static Task RunAsync(Func<Task<bool>> test, CancellationToken token) => Session.Value.Dispatch(test, token);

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
