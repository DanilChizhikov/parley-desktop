using Microsoft.VisualStudio.TestTools.UnitTesting;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AvaloniaEdit;
using Parley.Core;
using Parley.Core.Codex;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Cards;
using Parley.Desktop.Properties;
using Parley.Desktop.Chat.Launch;
using Parley.Desktop.Files;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class MultiFolderTests
{
    [TestMethod]
    public async Task DurableRetirementMarkerBlocksMembershipInFreshStoreWithoutSharedLock()
    {
        using var temp = new TemporaryDirectory();
        var root = Directory.CreateDirectory(Path.Combine(temp.Path, "shared")).FullName;
        var unrelatedRoot = Directory.CreateDirectory(Path.Combine(temp.Path, "unrelated")).FullName;
        var first = Directory.CreateDirectory(Path.Combine(temp.Path, "first")).FullName;
        var second = Directory.CreateDirectory(Path.Combine(temp.Path, "second")).FullName;
        var profile = new BackendProfile(BackendKind.Claude);
        var folders = ProjectFolder.Add(ProjectFolder.Add([], first), second);
        var locks = new OperatingSystemSessionFileLocks();
        var persistence = new ChatPersistence(root, locks);
        var token = CancellationToken.None;
        var saved = await persistence.CreateAsync(profile, token);
        var project = new WorkspaceProject(root, profile) { Folders = folders, Sessions = [saved] };
        var unrelated = new WorkspaceProject(unrelatedRoot, profile) { Folders = folders };
        var store = new WorkspaceStore(temp.Path, locks);
        await store.UpdateAsync(state => state.Put(project).Put(unrelated), token);
        await using var owner = await persistence.AcquireAsync(saved, token);
        // The actual quarantine marker persists, but no shared project
        // membership handle exists, as after the Desktop process exits.
        var marker = await persistence.MarkRetirementAsync(owner, token);
        var fresh = new WorkspaceStore(temp.Path, new OperatingSystemSessionFileLocks());
        var detached = project with { Folders = [folders[1]] };
        await Assert.ThrowsExactlyAsync<IOException>(() => fresh.UpdateAsync(state => state.Put(detached), token));
        await Assert.ThrowsExactlyAsync<IOException>(() => fresh.UpdateAsync(state => state.Remove(root), token));
        await fresh.UpdateAsync(state => state.Put(unrelated with { Folders = [folders[1]] }), token);
        await fresh.UpdateAsync(state => state.Put(project with { DisplayName = "Metadata only" }), token);
        await persistence.ClearRetirementAsync(owner, marker);
        await fresh.UpdateAsync(state => state.Put(detached), token);
        var restored = await store.ReadAsync(token);
        Assert.AreEqual(1, restored.Find(root)!.Folders.Count);
        Assert.AreEqual(1, restored.Find(unrelatedRoot)!.Folders.Count);
    }

    [TestMethod]
    public async Task SharedCodexPlanReviewKeepsExplicitReviewAndFeedbackWithoutUnsupportedEdits()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await DialogTests.RunAsync(() =>
        {
            using var temp = new TemporaryDirectory();
            var context = new RequestCardContext(temp.Path, false) { AllowAcceptEdits = false };
            var card = new PlanReviewCard((_, _) => { }, context, () => { });
            var actions = card.Children.OfType<Button>().Select(button => button.Content).ToArray();
            Assert.IsTrue(actions.Contains(UiText.Get("ApprovePlanReview")));
            Assert.IsFalse(actions.Contains(UiText.Get("ApproveEdits")));
            Assert.IsTrue(actions.Contains(UiText.Get("DiscardPlanReview")));
            var pending = new PlanReviewCard((_, _) => { }, context, () => { }, canApprove: false);
            var waitingActions = pending.Children.OfType<Button>().Select(button => button.Content).ToArray();
            Assert.IsFalse(waitingActions.Contains(UiText.Get("ApprovePlanReview")));
            Assert.IsFalse(waitingActions.Contains(UiText.Get("ApproveEdits")));
            Assert.IsTrue(waitingActions.Contains(UiText.Get("DiscardPlanReview")));
            return Task.FromResult(true);
        }, timeout.Token);
    }

    [TestMethod]
    public async Task MembershipChangesWaitForEveryIndependentStoreUse()
    {
        using var temp = new TemporaryDirectory();
        var first = Directory.CreateDirectory(Path.Combine(temp.Path, "first")).FullName;
        var second = Directory.CreateDirectory(Path.Combine(temp.Path, "second")).FullName;
        var folders = ProjectFolder.Add(ProjectFolder.Add([], first), second);
        var project = new WorkspaceProject(temp.Path, new BackendProfile(BackendKind.None)) { Folders = folders };
        var left = new WorkspaceStore(temp.Path, new OperatingSystemSessionFileLocks());
        var right = new WorkspaceStore(temp.Path, new OperatingSystemSessionFileLocks());
        var token = CancellationToken.None;
        await left.UpdateAsync(state => state.Put(project), token);
        var stale = new ProjectFolderAccess(project, left);
        using var one = await stale.AcquireUseAsync(token);
        using var two = await new ProjectFolderAccess(project, right).AcquireUseAsync(token);
        var detached = project with { Folders = [folders[1]] };
        var reconnected = project with { Folders = [folders[0] with { Alias = "renamed" }, folders[1]] };
        await Assert.ThrowsExactlyAsync<IOException>(() => right.UpdateAsync(state => state.Put(detached), token));
        await Assert.ThrowsExactlyAsync<IOException>(() => right.UpdateAsync(state => state.Put(reconnected), token));
        await Assert.ThrowsExactlyAsync<IOException>(() => right.UpdateAsync(state => state.Remove(project.Root), token));
        await right.UpdateAsync(state => state.Put(project with { DisplayName = "Ordinary metadata" }), token);
        one.Dispose();
        await Assert.ThrowsExactlyAsync<IOException>(() => right.UpdateAsync(state => state.Put(detached), token));
        two.Dispose();
        await right.UpdateAsync(state => state.Put(detached), token);
        await Assert.ThrowsExactlyAsync<IOException>(() => stale.VerifyAsync(token));
        Assert.AreEqual(1, (await left.ReadAsync(token)).Find(project.Root)!.Folders.Count);
    }

    [TestMethod]
    public void LegacySharedCodexDoesNotOfferOrRetainUnsupportedEditMode()
    {
        var supported = ProjectFolderAccess.SupportsCodexEdits;
        Assert.AreEqual(supported, MainWindow.ComposerModes(BackendKind.Codex, false, true).Contains(PermissionMode.AcceptEdits));
        Assert.IsTrue(MainWindow.ComposerModes(BackendKind.Codex, false, false).Contains(PermissionMode.AcceptEdits));
        Assert.IsTrue(MainWindow.ComposerModes(BackendKind.Claude, false, true).Contains(PermissionMode.AcceptEdits));
        Assert.AreEqual(supported ? PermissionMode.AcceptEdits : PermissionMode.Manual,
            ProjectFolderAccess.NormalizeMode(BackendKind.Codex, true, PermissionMode.AcceptEdits));
        Assert.AreEqual(PermissionMode.Plan, ProjectFolderAccess.NormalizeMode(BackendKind.Codex, true, PermissionMode.Plan));
    }

    [TestMethod]
    public async Task ManagingFoldersPreservesDetachedFilesAndRenamesTheProject()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await DialogTests.RunAsync(async () =>
        {
            using var temp = new TemporaryDirectory();
            var one = Directory.CreateDirectory(Path.Combine(temp.Path, "first")).FullName;
            var two = Directory.CreateDirectory(Path.Combine(temp.Path, "second")).FullName;
            var folders = ProjectFolder.Add([], one);
            folders = ProjectFolder.Add(folders, two);
            var profile = new BackendProfile(BackendKind.None);
            var project = new WorkspaceProject(temp.Path, profile) { DisplayName = "Original", Folders = folders };
            var preview = Directory.CreateTempSubdirectory("parley-project-dialog-");
            var window = new MainWindow(preview.FullName, preview: true) { StartScreen = "empty", Width = 760, Height = 520 };
            window.Show();
            try
            {
                var dialog = new ProjectFoldersDialog(window, project);
                var pending = dialog.ShowDialog(window);
                window.UpdateLayout();
                var name = dialog.GetVisualDescendants().OfType<TextBox>().Single();
                name.Text = "Updated";
                var buttons = dialog.GetVisualDescendants().OfType<Button>();
                var remove = buttons.First(item => Equals(item.Content, "Remove"));
                var detach = new RoutedEventArgs(Button.ClickEvent);
                remove.RaiseEvent(detach);
                var save = buttons.Single(item => Equals(item.Content, "Save changes"));
                var click = new RoutedEventArgs(Button.ClickEvent);
                save.RaiseEvent(click);
                var result = await pending;
                Assert.AreEqual("Updated", result?.Name);
                Assert.AreEqual("second", result?.Folders.Single().Alias);
                Assert.IsTrue(Directory.Exists(one));
                return true;
            }
            finally
            {
                window.Close();
            }
        }, timeout.Token);
    }

    [TestMethod]
    public async Task FilesShowsIndependentRootsAndOpensQualifiedReferences()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var token = timeout.Token;
        await DialogTests.RunAsync(async () =>
        {
            using var temp = new TemporaryDirectory();
            var left = Directory.CreateDirectory(Path.Combine(temp.Path, "left")).FullName;
            var right = Directory.CreateDirectory(Path.Combine(temp.Path, "right")).FullName;
            var path = Path.Combine(right, "notes.txt");
            var other = Path.Combine(left, "notes.txt");
            await File.WriteAllTextAsync(path, "right", token);
            await File.WriteAllTextAsync(other, "left", token);
            var folders = ProjectFolder.Add([], left);
            folders = ProjectFolder.Add(folders, right);
            using var browser = new FileBrowser();
            var window = new Window { Content = browser, Width = 760, Height = 520 };
            window.Show();
            try
            {
                browser.SetRoot(temp.Path, "Shared", folders);
                var tree = browser.FindControl<TreeView>("FileTree")!;
                Assert.AreEqual(2, tree.Items.Count);
                var editor = browser.FindControl<TextEditor>("Editor")!;
                var first = new ChatFileLink("left/notes.txt", 0);
                await browser.OpenReferenceAsync(first, window);
                Assert.AreEqual("left", editor.Text);
                var second = new ChatFileLink(path, 0);
                await browser.OpenReferenceAsync(second, window);
                Assert.AreEqual("right", editor.Text);
                return true;
            }
            finally
            {
                window.Close();
            }
        }, token);
    }

    [TestMethod]
    public async Task FolderToolsRespectPlanAndDetachedRoots()
    {
        using var temp = new TemporaryDirectory();
        var folder = Directory.CreateDirectory(Path.Combine(temp.Path, "client")).FullName;
        var guide = Path.Combine(folder, "AGENTS.md");
        await File.WriteAllTextAsync(guide, "Run client tests.");
        var roots = ProjectFolder.Add([], folder);
        var profile = new BackendProfile(BackendKind.OpenAi);
        var project = new WorkspaceProject(temp.Path, profile) { Folders = roots };
        var locks = new OperatingSystemSessionFileLocks();
        var store = new WorkspaceStore(temp.Path, locks);
        var token = CancellationToken.None;
        await store.UpdateAsync(state => state.Put(project), token);
        var access = new ProjectFolderAccess(project, store);
        var codex = new CodexOptions();
        access.ConfigureCodex(codex);
        var property = typeof(CodexOptions).GetProperty("AdditionalWritableRoots");
        Assert.AreEqual(property is not null, ProjectFolderAccess.SupportsCodexEdits);
        if (property is not null)
        {
            var configured = (IReadOnlyList<string>)property.GetValue(codex)!;
            Assert.AreEqual(roots[0].Path, configured.Single());
        }
        var instructions = await access.InstructionsAsync(token);
        StringAssert.Contains(instructions, "Run client tests.");
        var arguments = ClaudeArgumentBuilder.Build(null, access.Paths);
        Assert.AreEqual("--add-dir", arguments[^2]);
        Assert.AreEqual(roots[0].Path, arguments[^1]);
        var tools = new FolderTools(access);
        var builtIn = new DesktopSessionTools(folders: tools);
        var registry = new ToolRegistry(builtIn);
        var persistence = new ChatPersistence(temp.Path, locks);
        var savedChat = await persistence.CreateAsync(profile, token);
        await using var owner = await persistence.AcquireAsync(savedChat, token);
        var policy = new SessionToolPolicy(owner, registry, builtIn);
        var readOnly = policy.AdvertisedTools(PermissionMode.Plan);
        var editable = policy.AdvertisedTools(PermissionMode.AcceptEdits);
        Assert.IsTrue(readOnly.Any(tool => tool.Name == "project_read"));
        Assert.IsFalse(readOnly.Any(tool => tool.Name == "project_write"));
        Assert.IsTrue(editable.Any(tool => tool.Name == "project_write"));
        var path = Path.Combine(folder, "new.txt");
        var write = new ToolCall("w", "project_write", """{"path":"client/new.txt","text":"test","revision":""}""");
        var denied = await tools.RunAsync(write, PermissionMode.Plan, token);
        Assert.IsFalse(File.Exists(path));
        var saved = await tools.RunAsync(write, PermissionMode.AcceptEdits, token);
        var contents = await File.ReadAllTextAsync(path);
        Assert.AreEqual("test", contents);
        var conflict = await tools.RunAsync(write, PermissionMode.AcceptEdits, token);
        Assert.IsTrue(conflict.IsError);
        Assert.IsTrue(denied.IsError);
        Assert.IsFalse(saved.IsError);
        await store.UpdateAsync(state => state.Remove(temp.Path), token);
        await Assert.ThrowsExactlyAsync<IOException>(() => access.VerifyAsync(token));
    }

    [TestMethod]
    public async Task SameNamedFoldersRoundTripAndResolveIndependently()
    {
        using var temp = new TemporaryDirectory();
        var one = Directory.CreateDirectory(Path.Combine(temp.Path, "one", "src")).FullName;
        var two = Directory.CreateDirectory(Path.Combine(temp.Path, "two", "src")).FullName;
        var first = Path.Combine(one, "README.md");
        var second = Path.Combine(two, "README.md");
        await File.WriteAllTextAsync(first, "one");
        await File.WriteAllTextAsync(second, "two");
        var folders = ProjectFolder.Add([], one);
        folders = ProjectFolder.Add(folders, two);
        var profile = new BackendProfile(BackendKind.None);
        var root = Path.Combine(temp.Path, "shared");
        var project = new WorkspaceProject(root, profile) { DisplayName = "Shared", Folders = folders };
        var locks = new OperatingSystemSessionFileLocks();
        var store = new WorkspaceStore(temp.Path, locks);
        var token = CancellationToken.None;
        await store.UpdateAsync(state => state.Put(project), token);
        var state = await store.ReadAsync(token);
        var restored = state.Find(root)!;
        Assert.AreEqual("Shared", restored.Name);
        var files = new ProjectFiles(root, restored.Folders);
        var roots = await files.ListAsync("", token);
        Assert.HasCount(2, roots);
        Assert.AreNotEqual(roots[0].Name, roots[1].Name);
        var entries = await files.ListAsync(roots[1].RelativePath, token);
        var relative = files.RelativePath(second);
        Assert.AreEqual(relative, entries.Single().RelativePath);
        var preview = await files.ReadAsync(relative, token);
        Assert.AreEqual("two", preview.Text);
        var edit = ("updated", preview.Format!, preview.Revision);
        await files.SaveAsync(relative, edit, token);
        var unchanged = await File.ReadAllTextAsync(first);
        var updated = await File.ReadAllTextAsync(second);
        Assert.AreEqual("one", unchanged);
        Assert.AreEqual("updated", updated);
        Assert.ThrowsExactly<IOException>(() => files.Resolve("src/../two/README.md", false));
        Assert.ThrowsExactly<IOException>(() => files.Resolve("src/.parley/session", false));
        Assert.ThrowsExactly<IOException>(() => files.RelativePath(temp.Path));
        Assert.ThrowsExactly<IOException>(() => ProjectFolder.Add(folders, two));
    }
}
