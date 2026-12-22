using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ChatShortcutTests
{
    [TestMethod]
    public async Task ShiftTabCyclesModeFromOutsideTheEditor()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(async () =>
        {
            var directory = Directory.CreateTempSubdirectory("parley-keys-");
            var window = new MainWindow(directory.FullName, preview: true);
            window.Show();
            try
            {
                var pane = window.FindControl<ChatPaneView>("ActiveChatPane")!;
                while (!pane.IsEffectivelyVisible || !pane.ModePicker.IsEnabled || pane.ModePicker.SelectedIndex < 0)
                {
                    await Task.Delay(25, timeout.Token);
                }
                var before = pane.ModePicker.SelectedIndex;
                var button = window.FindControl<Button>("PaletteButton")!;
                Assert.IsTrue(button.Focus());
                window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Shift);
                window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.Shift);
                while (pane.ModePicker.SelectedIndex == before)
                {
                    await Task.Delay(25, timeout.Token);
                }
                Assert.IsTrue(button.IsFocused);
                return true;
            }
            finally
            {
                window.Close();
            }
        }, timeout.Token);
    }

    [TestMethod]
    public async Task OptionBackspaceDeletesOneWordAndSupportsUndo()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await DialogTests.RunAsync(async () =>
        {
            var editor = new DraftEditor { Text = "один два" };
            var window = new Window { Content = editor };
            window.Show();
            try
            {
                await Task.Yield();
                editor.Focus();
                editor.CaretOffset = editor.Text.Length;
                var modifiers = OperatingSystem.IsMacOS() ? RawInputModifiers.Alt : RawInputModifiers.Control;
                window.KeyPressQwerty(PhysicalKey.Backspace, modifiers);
                window.KeyReleaseQwerty(PhysicalKey.Backspace, modifiers);
                Assert.AreEqual("один ", editor.Text);
                editor.Undo();
                Assert.AreEqual("один два", editor.Text);
                return true;
            }
            finally
            {
                window.Close();
            }
        }, timeout.Token);
    }
}
