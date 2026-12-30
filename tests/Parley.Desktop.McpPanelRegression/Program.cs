using System.Reflection;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;
using Parley.Desktop.Configuration;
using Parley.Desktop.Properties;

namespace Parley.Desktop.McpPanelRegression;

internal static class Program
{
    private const string Servers = """
        {"mcpServers":{"fixture-alpha":{"transport":"stdio","command":"never-execute-fixture-alpha"},"fixture-beta":{"transport":"stdio","command":"never-execute-fixture-beta"}}}
        """;

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia()
        .With(new FontManagerOptions { DefaultFamilyName = "avares://Parley.Desktop/Assets/Fonts#Geist" })
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    public static async Task<int> Main(string[] args)
    {
        if (args.Length != 1 || !Path.IsPathFullyQualified(args[0]))
            return 2;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var session = HeadlessUnitTestSession.StartNew(typeof(Program), AvaloniaTestIsolationLevel.PerAssembly);
        try
        {
            await session.Dispatch(() => VerifyAsync(args[0], timeout.Token), timeout.Token).WaitAsync(timeout.Token);
            Console.WriteLine("MCP and Skills panel regression passed.");
            return 0;
        }
        finally
        {
            await Task.Run(session.Dispose).WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task<bool> VerifyAsync(string root, CancellationToken token)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "fixture"));
        var window = new MainWindow(folder.FullName, preview: true) { StartScenario = PreviewScenario.Empty, Width = 1350, Height = 850 };
        window.Show();
        window.SetRenderScaling(1);
        try
        {
            var mcp = window.FindControl<Button>("McpQuickButton")!;
            var skills = window.FindControl<Button>("SkillsQuickButton")!;
            var actions = window.FindControl<StackPanel>("DetailsActions")!;
            var content = window.FindControl<StackPanel>("ChatDetailsContent")!;
            var search = window.FindControl<TextBox>("ChatDetailsSearch")!;
            await UntilAsync(() => mcp.IsEffectivelyEnabled && skills.IsEffectivelyEnabled, token);
            var global = Path.Combine(folder.FullName, ".parley");
            var config = Path.Combine(global, "mcp.json");
            const bool missing = true;
            File.Delete(config);
            await RefreshFixtureConfigurationAsync(window, Path.Combine(folder.FullName, "parley-desktop"));
            Click(mcp);
            VerifyMcp(window, content, actions, missing);
            await WaitForLibraryAsync(window, token);
            VerifyMcp(window, content, actions, missing);

            for (var iteration = 0; iteration < 2; iteration++)
            {
                Filter(search, "nothing-matches");
                window.UpdateLayout();
                Assert.AreEqual(missing ? 1 : 0, Count(content, UiText.Get("McpEmpty")));
                Assert.AreEqual(missing ? 0 : 1, Count(content, UiText.Get("NoMatches")));
                Assert.AreEqual(4, actions.Children.Count);
                Filter(search, "fixture-alpha");
                window.UpdateLayout();
                Assert.AreEqual(missing ? 0 : 1, Count(content, "fixture-alpha"));
                Assert.AreEqual(0, Count(content, "fixture-beta"));
                Click(skills);
                window.UpdateLayout();
                Assert.AreEqual(1, Count(content, UiText.Get("SkillsEmpty")));
                Assert.AreEqual(2, actions.Children.Count);
                Click(mcp);
                VerifyMcp(window, content, actions, missing);
            }

            await File.WriteAllTextAsync(config, Servers, token);
            Click(Action(actions, "McpRefresh"));
            await UntilAsync(() => Count(content, "fixture-alpha") == 1 && Action(actions, "McpRefresh").IsEnabled, token);
            VerifyMcp(window, content, actions, missing: false);
            var staleEdit = content.GetVisualDescendants().OfType<Button>()
                .First(button => AutomationProperties.GetName(button) == UiText.Get("Edit"));
            var invalidate = typeof(MainWindow).GetMethod("InvalidateMcpLibrary", BindingFlags.Instance | BindingFlags.NonPublic)!;
            invalidate.Invoke(window, null);
            window.UpdateLayout();
            Assert.IsFalse(content.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetName(button) == UiText.Get("Edit")));
            Click(staleEdit);
            var form = typeof(MainWindow).GetField("_mcpForm", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Assert.IsNull(form.GetValue(window));
            await WaitForLibraryAsync(window, token);
            VerifyMcp(window, content, actions, missing: false);
            Filter(search, "not-a-server");
            Assert.AreEqual(1, Count(content, UiText.Get("NoMatches")));
            Filter(search, "fixture-alpha");
            Assert.AreEqual(1, Count(content, "fixture-alpha"));
            Assert.AreEqual(0, Count(content, "fixture-beta"));

            Click(skills);
            Assert.AreEqual(1, Count(content, UiText.Get("SkillsEmpty")));
            var skill = Directory.CreateDirectory(Path.Combine(global, "skills", "fixture-skill"));
            await File.WriteAllTextAsync(Path.Combine(skill.FullName, "SKILL.md"), "---\nname: fixture-skill\ndescription: isolated fixture\n---\nFixture instructions.", token);
            Click(Action(actions, "ReloadSkills"));
            await UntilAsync(() => Count(content, "/fixture-skill") == 1 && Action(actions, "ReloadSkills").IsEnabled, token);
            for (var iteration = 0; iteration < 2; iteration++)
            {
                Assert.AreEqual(1, Count(content, "/fixture-skill"));
                Assert.AreEqual(0, Count(content, UiText.Get("SkillsEmpty")));
                Assert.AreEqual(2, actions.Children.Count);
                Filter(search, "not-a-skill");
                window.UpdateLayout();
                Assert.AreEqual(0, Count(content, "/fixture-skill"));
                Assert.AreEqual(1, Count(content, UiText.Get("NoMatches")));
                Click(mcp);
                VerifyMcp(window, content, actions, missing: false);
                Click(skills);
            }
            return true;
        }
        finally
        {
            window.Close();
        }
    }

    private static void VerifyMcp(MainWindow window, StackPanel content, StackPanel actions, bool missing)
    {
        window.UpdateLayout();
        Assert.AreEqual(missing ? 1 : 0, Count(content, UiText.Get("McpEmpty")));
        Assert.AreEqual(missing ? 0 : 1, Count(content, "fixture-alpha"));
        Assert.AreEqual(missing ? 0 : 1, Count(content, "fixture-beta"));
        Assert.AreEqual(4, actions.Children.Count);
    }

    private static async Task RefreshFixtureConfigurationAsync(MainWindow window, string project)
    {
        var method = typeof(MainWindow).GetMethod("RefreshMcpConfigurationsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)method.Invoke(window, [project])!;
    }

    private static async Task WaitForLibraryAsync(MainWindow window, CancellationToken token)
    {
        var field = typeof(MainWindow).GetField("_mcpLibrary", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var cache = (McpLibraryReadState)field.GetValue(window)!;
        await UntilAsync(() => cache.Value is not null, token);
    }

    private static Button Action(StackPanel actions, string resource) => actions.Children.OfType<Button>()
        .Single(button => AutomationProperties.GetName(button) == UiText.Get(resource));

    private static int Count(StackPanel content, string text) => content.GetVisualDescendants().OfType<TextBlock>().Count(item => item.Text == text);

    private static void Filter(TextBox search, string text)
    {
        search.Text = text;
        search.RaiseEvent(new TextChangedEventArgs(TextBox.TextChangedEvent));
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task UntilAsync(Func<bool> condition, CancellationToken token)
    {
        while (!condition())
            await Task.Delay(20, token);
    }
}
