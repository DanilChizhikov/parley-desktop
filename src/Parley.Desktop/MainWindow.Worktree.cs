using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private (Guid Id, WorktreeReview? Review)? _worktreeChanges;
    private CancellationTokenSource? _changesCancellation;

    private async Task<string?> ReadDraftBaseAsync(string root, CancellationToken token)
    {
        try
        {
            return await _worktrees.ReadBaseAsync(root, token);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or AgentBackendException)
        {
            return null;
        }
    }

    private void BindDraftWorktree(ChatPaneView pane, Func<ProjectChat?> current)
    {
        pane.UseWorktree.Content = UiText.Get("Worktree");
        AutomationProperties.SetName(pane.UseWorktree, UiText.Get("Worktree"));
        pane.UseWorktree.Click += (_, _) =>
        {
            if (current() is not { IsDraft: true } chat || _working)
            {
                pane.UseWorktree.IsChecked = current()?.Session.DraftWorktree == true;
                return;
            }

            var enabled = pane.UseWorktree.IsChecked == true;
            RunAsync(async () =>
            {
                await UpdateProjectAsync(chat.Root, project => project with
                {
                    Sessions = project.Sessions.Select(item => item.Id == chat.Session.Id && item.DraftWorktree.HasValue
                        ? item with { DraftWorktree = enabled } : item).ToArray()
                });
                chat.SetDraftWorktree(enabled);
            });
        };
    }

    private void RenderDraftWorktree(ChatPaneView pane, ProjectChat chat)
    {
        var option = pane.UseWorktree;
        option.IsVisible = chat.IsDraft && _workspace.Find(chat.Root)?.IsMultiFolder != true;
        pane.WorktreePreview.IsVisible = chat.Session.DraftWorktree == true;
        if (!chat.IsDraft)
        {
            return;
        }

        var profile = chat.Session.NextProfile ?? chat.Session.Profile;
        var available = chat.DraftBase is not null && ChatPersistence.CanUseWorktree(profile.Kind);
        option.IsChecked = chat.Session.DraftWorktree == true;
        option.IsEnabled = !_busyVisible && (available || option.IsChecked == true);
        ToolTip.SetTip(option, UiText.Get(available ? "WorktreeHint" : "WorktreeUnsupported"));
        pane.WorktreeSource.Text = available
            ? UiText.Format("WorktreeSource", chat.DraftBase!) : UiText.Get("WorktreeUnsupported");
    }

    private async Task ReadMainBranchAsync(ProjectNavigationRow row)
    {
        try
        {
            string[] args = ["symbolic-ref", "--short", "HEAD"];
            var branch = await _worktrees.Commands.ReadAsync(row.Root, args, _lifetime.Token);
            row.SetMainBranch(branch?.Trim() ?? string.Empty);
        }
        catch (OperationCanceledException) when (_closing)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or AgentBackendException)
        {
            row.SetMainBranch(string.Empty);
        }
    }

    private async Task WorktreeActionAsync(string root, Guid id, string action)
    {
        await SelectSessionAsync(root, id);
        await _selectionLoad;
        if (Chat is not { WorktreeAvailable: true } chat || chat.Session.Id != id || !WorkspacePaths.Equal(chat.Root, root))
        {
            return;
        }
        switch (action)
        {
            case "ReviewWorktree":
                await ReviewWorktreeAsync();
                break;
            case "OpenFolder":
                await OpenWorktreeAsync();
                break;
            case "RemoveWorktree":
                await RemoveWorktreeAsync();
                break;
        }
    }

    private async Task ShowNewWorktreeAsync(string? root)
    {
        var projects = _workspace.Projects.Where(item => !item.IsMultiFolder).ToArray();
        if (projects.Length == 0 || root is not null && _workspace.Find(root)?.IsMultiFolder == true)
        {
            return;
        }

        var single = _workspace with { Projects = projects };
        var context = (single, root, _roleCatalog.Roles.Values.AsEnumerable());
        var dialog = new NewWorktreeChatDialog(context, _worktrees.Commands);
        if (await dialog.ShowDialog(this) is not { } request ||
            !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        var draft = (request.Profile, _workspace.Preferences.DefaultPermission, request.Prompt);
        var chat = await OpenDraftCoreAsync(request.Project, draft, (request.Role, request.Worktree, null));
        ProjectPane.SelectedItem = ChatTab;
        ShowWorkspaceScreen();
        if (request.Prompt.Length > 0)
        {
            await SendAsync();
        }
        else
        {
            PromptInput.Focus();
        }
    }

    private void RefreshWorktreeChanges(ProjectChat? chat, bool invalidate = false)
    {
        if (chat is not { WorktreeAvailable: true, IsRunning: false } || _closing)
        {
            _changesCancellation?.Cancel();
            _changesCancellation = null;
            _worktreeChanges = null;
            return;
        }

        var id = chat.Session.Id;
        if (!invalidate && _worktreeChanges?.Id == id)
        {
            return;
        }

        _changesCancellation?.Cancel();
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _changesCancellation = cancellation;
        _worktreeChanges = (id, null);
        _ = LoadWorktreeChangesAsync(chat, cancellation);
    }

    private async Task LoadWorktreeChangesAsync(ProjectChat chat, CancellationTokenSource cancellation)
    {
        try
        {
            var review = await _merge.SnapshotAsync(chat.Root, chat.Worktree, cancellation.Token);
            if (!cancellation.IsCancellationRequested)
            {
                _worktreeChanges = (chat.Session.Id, review);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is AgentBackendException or IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            if (ReferenceEquals(_changesCancellation, cancellation))
            {
                _changesCancellation = null;
                if (!_closing && ReferenceEquals(chat, Chat))
                {
                    RenderChatDetails(chat, force: DetailsTabs.Selected == ChatDetailsSection.Changes);
                    RenderReviewBadge(chat);
                    FilePane.SetChanges(chat.Root, _worktreeChanges?.Review);
                    if (_rows.TryGetValue(chat.Root, out var row))
                    {
                        row.SetChanges(chat.Session.Id, _worktreeChanges?.Review);
                    }
                }
            }
            cancellation.Dispose();
        }
    }

    private void RenderReviewBadge(ProjectChat? chat)
    {
        var count = chat is not null && _worktreeChanges?.Id == chat.Session.Id ? _worktreeChanges?.Review?.Changes.Count : null;
        ReviewChangeCount.Text = count?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        ReviewChangeBadge.IsVisible = count is > 0;
        DetailsTabs.SetCount(ChatDetailsSection.Changes, count is > 0 ? ReviewChangeCount.Text : null);
    }

    private void RenderChanges(ProjectChat chat)
    {
        var review = _worktreeChanges?.Id == chat.Session.Id ? _worktreeChanges?.Review : null;
        if (review is null || review.Changes.Count == 0)
        {
            var resource = _changesCancellation is not null ? "WorktreeDiffLoading"
                : review is null && chat.HasWorktree ? "WorktreeChangesUnavailable" : "WorktreeNoChanges";
            ChatDetailsContent.Children.Add(EmptyDetail(IconGeometry.GitCompare, UiText.Get(resource)));
            return;
        }

        var target = review.Target is { } branch ? branch["refs/heads/".Length..] : null;
        var merge = new Button
        {
            Content = target is null ? UiText.Get("ReviewWorktree") : UiText.Format("ReviewAndMergeInto", target),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        merge.Classes.Add("primary");
        merge.Click += (_, _) => RunAsync(ReviewWorktreeAsync);
        ChatDetailsContent.Children.Add(merge);
        var autoMerge = Typography.Text($"{AutoMergeLabel.Text} · {AutoMergePicker.SelectedItem}", "caption");
        ChatDetailsContent.Children.Add(autoMerge);
        for (var index = 0; index < review.Changes.Count; index++)
        {
            var change = review.Changes[index];
            var status = Typography.Text(change.Status.ToString(), change.Status switch
            {
                'A' => "path success", 'D' => "path danger", _ => "path question"
            });
            var path = Path.GetDirectoryName(change.Path);
            var title = Typography.Text(Path.GetFileName(change.Path), "small");
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            var location = Typography.Text(path, "path");
            location.TextTrimming = TextTrimming.CharacterEllipsis;
            var name = new StackPanel { Children = { title, location } };
            var counts = WorktreeCounts(change.Added, change.Removed);
            var item = DetailRow(status, name, counts);
            ChatDetailsContent.Children.Add(item);
        }
    }

    internal static StackPanel WorktreeCounts(int? added, int? removed)
    {
        var plus = Typography.Text(added is { } a ? $"+{a}" : null, "path success");
        var minus = Typography.Text(removed is { } d ? $"−{d}" : null, "path danger");
        return new StackPanel { Spacing = 5, Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Children = { plus, minus } };
    }
}
