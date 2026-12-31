using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ComposerMenuTests
{
    [TestMethod]
    public async Task MenusPreserveProfileSelectionAndPermissionBoundaries()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await DialogTests.RunAsync(VerifyAsync, timeout.Token);
    }

    private static Task<bool> VerifyAsync()
    {
        var initial = new BackendProfile(BackendKind.Claude);
        var other = new BackendProfile(BackendKind.Codex) { Name = "Review", Model = "review-model" };
        var picker = new ComboBox { ItemsSource = new[] { initial, other }, SelectedIndex = 0 };
        var configured = false;
        var providers = ComposerMenu.Providers(picker, () => configured = true);
        var entry = providers.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == other.Name);
        StringAssert.Contains(AutomationProperties.GetHelpText(entry), other.Model);
        Click(entry);
        Assert.AreSame(other, picker.SelectedItem);
        var configure = providers.Items.OfType<MenuItem>().Last();
        Click(configure);
        Assert.IsTrue(configured);
        var selected = PermissionMode.Manual;
        var modes = new ComboBox { ItemsSource = new[] { PermissionMode.Manual, PermissionMode.Plan }, SelectedIndex = 0 };
        var permissions = ComposerMenu.Modes(modes, mode => selected = mode);
        var items = permissions.Items.OfType<MenuItem>().ToArray();
        var bypass = UiText.Get("ModeBypassPermissions");
        var auto = UiText.Get("ModeAuto");
        var plan = UiText.Get("ModePlan");
        Assert.IsFalse(items.Single(item => AutomationProperties.GetName(item) == bypass).IsEnabled);
        Assert.IsFalse(items.Any(item => AutomationProperties.GetName(item) == auto));
        var planning = items.Single(item => AutomationProperties.GetName(item) == plan);
        Click(planning);
        Assert.AreEqual(PermissionMode.Plan, selected);
        return Task.FromResult(true);
    }

    private static void Click(MenuItem item)
    {
        var click = new RoutedEventArgs(MenuItem.ClickEvent);
        item.RaiseEvent(click);
    }
}
