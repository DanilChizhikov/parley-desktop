using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Settings;
using Parley.Desktop.Chat;
using Parley.Desktop.Shell;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class AzurThemeTests
{
    [TestMethod]
    public void ThemeClassificationIsSafeWhileInheritedVariantIsDetached()
    {
        Assert.IsFalse(DesktopThemes.IsDark(null));
        Assert.IsFalse(DesktopThemes.IsDark(ThemeVariant.Default));
        Assert.IsFalse(DesktopThemes.IsDark(ThemeVariant.Light));
        Assert.IsTrue(DesktopThemes.IsDark(ThemeVariant.Dark));
        Assert.IsTrue(DesktopThemes.IsDark(DesktopThemes.Dracula));
    }

    [TestMethod]
    [DataRow("Graphite", 5, true, "#2A2D31", "#6CC7EE")]
    [DataRow("Sunset", 6, true, "#35192F", "#7DDAD2")]
    [DataRow("Cherry", 7, false, "#F8EBEF", "#0B6F66")]
    [DataRow("Mint", 8, false, "#EDF7EF", "#0C7050")]
    public async Task AzurThemesHaveCompleteAccessibleResourcesAndPersist(string name, int id, bool dark, string frame, string accent)
    {
        var theme = Enum.Parse<DesktopTheme>(name);
        Assert.AreEqual(id, (int)theme);
        var variant = DesktopThemes.Variant(theme);
        Assert.AreEqual(dark, DesktopThemes.IsDark(variant));
        Assert.AreEqual(dark ? ThemeVariant.Dark : ThemeVariant.Light, variant.InheritVariant);

        using var folder = new TemporaryDirectory();
        var store = new WorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var original = await store.ReadAsync(default);
        Assert.AreEqual(DesktopTheme.Dark, original.Preferences.Theme);
        Assert.AreEqual(DesktopTheme.System, new WorkspacePreferences().Theme);
        await store.UpdateAsync(state => state with { Preferences = state.Preferences with { Theme = theme } }, default);
        var reopened = await new WorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks()).ReadAsync(default);
        Assert.AreEqual(theme, reopened.Preferences.Theme);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder.Path, "workspace.json")));
        Assert.AreEqual(name, json.RootElement.GetProperty("Preferences").GetProperty("Theme").GetString());

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(() =>
        {
            var app = Application.Current!;
            var dictionaries = app.Resources.MergedDictionaries
                .Select(resource => resource is ResourceInclude include ? include.Loaded : resource)
                .OfType<IResourceDictionary>().ToArray();
            var standard = (IResourceDictionary)dictionaries.Single(dictionary => dictionary.ThemeDictionaries.ContainsKey(ThemeVariant.Dark)).ThemeDictionaries[ThemeVariant.Dark];
            var azur = (IResourceDictionary)dictionaries.Single(dictionary => dictionary.ThemeDictionaries.ContainsKey(variant)).ThemeDictionaries[variant];
            CollectionAssert.AreEquivalent(standard.Keys.ToArray(), azur.Keys.ToArray());

            Color Brush(string key)
            {
                Assert.IsTrue(app.TryGetResource(key, variant, out var value), key);
                Assert.IsInstanceOfType<ISolidColorBrush>(value, key);
                return ((ISolidColorBrush)value!).Color;
            }

            Assert.AreEqual(Color.Parse(frame), Brush("ParleyFrameBrush"));
            Assert.AreEqual(Color.Parse(accent), Brush("ParleyPrimaryBrush"));
            foreach (var foreground in new[] { "ParleyTextBrush", "ParleyMutedBrush", "ParleyFaintBrush" })
            {
                foreach (var background in new[] { "ParleyFrameBrush", "ParleyCardBrush", "ParleySurfaceBrush" })
                    Assert.IsTrue(Contrast(Brush(foreground), Brush(background)) >= 4.5, foreground + " on " + background);
            }
            Assert.IsTrue(Contrast(Brush("ParleyOnPrimaryBrush"), Brush("ParleyPrimaryBrush")) >= 4.5);
            foreach (var background in new[] { "ParleyFrameBrush", "ParleyCardBrush", "ParleySurfaceBrush" })
                Assert.IsTrue(Contrast(Brush("ParleyWorkingBrush"), Brush(background)) >= 3, "Working indicator on " + background);
            var editor = new PreferencesEditor(reopened.Preferences, true, null);
            Assert.IsTrue(editor.FindControl<RadioButton>(name + "Option")!.IsChecked == true);
            return Task.FromResult(true);
        }, timeout.Token);
    }

    [TestMethod]
    public async Task AppearancePickerSelectsAllThemesAndRestoresSystemWithResponsiveLayout()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await DialogTests.RunAsync(async () =>
        {
            var folder = Directory.CreateTempSubdirectory("parley-azur-themes-");
            var window = new MainWindow(folder.FullName, preview: true)
                { StartScenario = PreviewScenario.Empty, StartSettings = SettingsCategory.Appearance, Width = 1500 };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                PreferencesEditor? editor = null;
                while ((editor = window.GetVisualDescendants().OfType<PreferencesEditor>().FirstOrDefault()) is null)
                    await Task.Delay(20, timeout.Token);
                var store = new WorkspaceStore(folder.FullName, new OperatingSystemSessionFileLocks());
                var choices = new[] { DesktopTheme.Graphite, DesktopTheme.Sunset, DesktopTheme.Cherry, DesktopTheme.Mint, DesktopTheme.System };
                foreach (var theme in choices)
                {
                    var option = editor.FindControl<RadioButton>(theme + "Option")!;
                    var point = option.TranslatePoint(new Point(option.Bounds.Width / 2, option.Bounds.Height / 2), window);
                    Assert.IsNotNull(point);
                    window.MouseDown(point.Value, MouseButton.Left);
                    window.MouseUp(point.Value, MouseButton.Left);
                    while ((await store.ReadAsync(timeout.Token)).Preferences.Theme != theme)
                        await Task.Delay(20, timeout.Token);
                    Assert.IsTrue(option.IsChecked == true);
                    Assert.AreEqual(DesktopThemes.Variant(theme), window.RequestedThemeVariant);
                }

                var grid = editor.FindControl<Grid>("ThemeCards")!;
                Assert.AreEqual(2, grid.RowDefinitions.Count);
                editor.Width = 380;
                while (grid.RowDefinitions.Count != 4)
                    await Task.Delay(20, timeout.Token);
                var mint = editor.FindControl<RadioButton>("MintOption")!;
                Assert.AreEqual(3, Grid.GetRow(mint));
                Assert.AreEqual(1, Grid.GetColumn(mint));
                editor.Width = 600;
                while (grid.RowDefinitions.Count != 2)
                    await Task.Delay(20, timeout.Token);
                Assert.AreEqual(1, Grid.GetRow(mint));
                Assert.AreEqual(3, Grid.GetColumn(mint));
                return true;
            }
            finally
            {
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }, timeout.Token);
    }

    private static double Contrast(Color a, Color b)
    {
        var first = Luminance(a);
        var second = Luminance(b);
        return (Math.Max(first, second) + .05) / (Math.Min(first, second) + .05);
    }

    private static double Luminance(Color color)
    {
        static double Linear(byte value)
        {
            var srgb = value / 255d;
            return srgb <= .04045 ? srgb / 12.92 : Math.Pow((srgb + .055) / 1.055, 2.4);
        }
        return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
    }
}
