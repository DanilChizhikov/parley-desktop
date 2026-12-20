using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ModelPopoverTests
{
    [TestMethod]
    public async Task ChangingEffortKeepsTheSliderInPlace()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await DialogTests.RunAsync(VerifyPickerAsync, timeout.Token);
    }

    private static async Task<bool> VerifyPickerAsync()
    {
        var anchor = new Button { Content = "Model" };
        var window = new Window { Width = 700, Height = 500, Content = anchor };
        window.Show();
        try
        {
            var astra = new BackendModel("astra", "Astra", null) { SupportsPersistent = true };
            var sol = new BackendModel("sol", "Sol", null);
            var catalog = new BackendModelCatalog([astra, sol], ["low", "medium", "high", "xhigh", "max", "ultra"]);
            var profile = new BackendProfile(BackendKind.Codex) { Model = "astra", Effort = "high" };
            var popup = new ModelPopover(profile, catalog, catalog.Models);
            popup.Show(anchor, _ => { });
            await Task.Yield();
            popup.UpdateLayout();
            var slider = popup.FindControl<Slider>("LevelSlider")!;
            var title = popup.FindControl<TextBlock>("LevelTitle")!;
            var warning = popup.FindControl<TextBlock>("Warning")!;
            var bar = popup.FindControl<Grid>("Bar")!;
            var bounds = bar.Bounds;
            var size = popup.Bounds.Size;
            Assert.IsTrue(bounds.Width > 0);
            var fixedMode = popup.FindControl<RadioButton>("FixedMode")!;
            var persistentMode = popup.FindControl<RadioButton>("PersistentMode")!;
            var fixedSelection = (ISelectionItemProvider)ControlAutomationPeer.CreatePeerForElement(fixedMode)!;
            var persistentSelection = (ISelectionItemProvider)ControlAutomationPeer.CreatePeerForElement(persistentMode)!;
            Assert.IsTrue(fixedMode.Bounds.Width > 110);
            Assert.AreEqual(fixedMode.Bounds.Width, persistentMode.Bounds.Width);
            Assert.AreEqual("High", title.Text);
            Assert.AreEqual(22d, title.LineHeight);
            Assert.AreEqual(5d, slider.Maximum);
            for (var i = 0; i <= slider.Maximum; i++)
            {
                slider.Value = i;
                popup.UpdateLayout();
                Assert.AreEqual(i == 5, warning.IsVisible);
                Assert.AreEqual(size, popup.Bounds.Size);
                Assert.AreEqual(bounds, bar.Bounds);
            }
            Assert.IsTrue(fixedSelection.IsSelected);
            Assert.IsFalse(persistentSelection.IsSelected);
            persistentSelection.Select();
            popup.UpdateLayout();
            Assert.IsTrue(persistentSelection.IsSelected);
            Assert.IsFalse(fixedSelection.IsSelected);
            Assert.IsFalse(bar.IsVisible);
            Assert.IsFalse(warning.IsVisible);
            Assert.AreEqual(size, popup.Bounds.Size);
            fixedSelection.Select();
            Assert.IsTrue(fixedSelection.IsSelected);
            Assert.AreEqual("Ultra", title.Text);
            popup.FindControl<ComboBox>("Picker")!.SelectedItem = sol;
            Assert.IsFalse(popup.FindControl<Border>("Segments")!.IsVisible);
            Assert.AreEqual("Ultra", title.Text);
            slider.Value = 0;
            Assert.AreEqual("Light", title.Text);
        }
        finally
        {
            window.Close();
        }
        return true;
    }

    [TestMethod]
    public async Task ClaudeAnimationFollowsMaxOnly()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await DialogTests.RunAsync(VerifyClaudeAsync, timeout.Token);
    }

    private static Task<bool> VerifyClaudeAsync()
    {
        var opus = new BackendModel("opus", "Opus", null) { SupportsUltracode = true };
        var older = new BackendModel("older", "Older", null) { ReasoningEfforts = ["low", "high"] };
        var catalog = new BackendModelCatalog([opus, older], ["low", "medium", "high", "xhigh", "max"]);
        var profile = new BackendProfile(BackendKind.Claude) { Model = "opus", Effort = "high" };
        var popup = new ModelPopover(profile, catalog, catalog.Models);
        var slider = popup.FindControl<Slider>("LevelSlider")!;
        var toggle = popup.FindControl<ToggleSwitch>("UltracodeSwitch")!;
        var warning = popup.FindControl<TextBlock>("Warning")!;
        toggle.IsChecked = true;
        Assert.AreEqual(2d, slider.Value);
        Assert.IsFalse(warning.IsVisible);
        slider.Value = 4;
        Assert.IsTrue(warning.IsVisible);
        Assert.IsTrue(toggle.IsChecked);
        toggle.IsChecked = false;
        Assert.IsTrue(warning.IsVisible);
        popup.FindControl<ComboBox>("Picker")!.SelectedItem = older;
        Assert.IsFalse(popup.FindControl<Border>("UltracodeRow")!.IsVisible);
        Assert.IsFalse(warning.IsVisible);
        Assert.AreEqual(1d, slider.Maximum);
        return Task.FromResult(true);
    }
}
