using Avalonia.Automation;
using Avalonia.Controls;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Files;

internal sealed partial class WorktreeReviewDialog : Window
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly WorktreeReview _review;
    private readonly WorktreeMerge _merge;
    private CancellationTokenSource? _selection;

    internal WorktreeReviewDialog(WorktreeMerge merge, WorktreeReview review, bool writable)
    {
        _merge = merge;
        _review = review;
        InitializeComponent();
        Title = UiText.Get("ReviewWorktree");
        TargetText.Text = review.Target is { } target
            ? UiText.Format("MergeIntoBranch", target["refs/heads/".Length..])
            : UiText.Get("worktree_target_changed");
        AutomationProperties.SetName(ChangesList, UiText.Get("WorktreeChangedFiles"));
        AutomationProperties.SetName(PatchText, UiText.Get("WorktreeDiff"));
        CloseButton.Content = UiText.Get("CancelAction");
        MergeButton.Content = UiText.Get("MergeWorktree");
        MergeButton.IsEnabled = writable && review.Target is not null && review.Changes.Count > 0;
        ChangesList.ItemsSource = review.Changes.Select(ChangeLabel).ToArray();
        ChangesList.SelectionChanged += SelectChange;
        ChangesList.SelectedIndex = review.Changes.Count == 0 ? -1 : 0;
        if (review.Changes.Count == 0)
        {
            PatchText.Text = UiText.Get("WorktreeNoChanges");
        }

        CloseButton.Click += (_, _) => Close(false);
        MergeButton.Click += (_, _) => Close(true);
        Closed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
    }

    private async void SelectChange(object? sender, SelectionChangedEventArgs args)
    {
        _selection?.Cancel();
        var index = ChangesList.SelectedIndex;
        if (index < 0 || _lifetime.IsCancellationRequested)
        {
            return;
        }

        using var read = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _selection = read;
        PatchText.Text = UiText.Get("WorktreeDiffLoading");
        try
        {
            var patch = await _merge.PatchAsync(_review, _review.Changes[index], read.Token);
            if (!read.IsCancellationRequested)
            {
                PatchText.Text = patch ?? UiText.Get("WorktreeDiffUnavailable");
            }
        }
        catch (OperationCanceledException) when (read.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            if (!read.IsCancellationRequested)
            {
                PatchText.Text = UiText.Get("WorktreeDiffUnavailable");
            }
        }
        finally
        {
            if (ReferenceEquals(_selection, read))
            {
                _selection = null;
            }
        }
    }

    private static string ChangeLabel(WorktreeChange change)
    {
        var status = UiText.Get("WorktreeChange" + change.Status);
        return status + "  ·  " + change.Path;
    }
}
