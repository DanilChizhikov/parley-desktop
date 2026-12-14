using Avalonia.Automation;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat.Blocks;
using Parley.Desktop.Chat.Presentation;
using Avalonia.Controls;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;

using Parley.Desktop.Shell;

namespace Parley.Desktop.Files;

internal sealed partial class WorktreeReviewDialog : DialogView<bool>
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
        MaxWidth = 960;
        MaxHeight = 640;
        LineIcon.Label(DismissButton, UiText.Get("CloseDialog"));
        DismissButton.Click += (_, _) => Close();
        ReviewHint.Text = UiText.Get("ReviewHint");
        RawPatch.Content = UiText.Get("RawPatch");
        RawPatch.IsCheckedChanged += (_, _) => UpdatePatchMode();
        Placement = DialogPlacement.Center;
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
        DiffHost.Content = null;
        UpdatePatchMode();
        PatchText.Text = UiText.Get("WorktreeDiffLoading");
        try
        {
            var patch = await _merge.PatchAsync(_review, _review.Changes[index], read.Token);
            if (!read.IsCancellationRequested)
            {
                PatchText.Text = patch ?? UiText.Get("WorktreeDiffUnavailable");
                if (UnifiedDiffParser.LooksLikeDiff(patch))
                {
                    var diff = UnifiedDiffParser.Parse(patch);
                    var path = _review.Changes[index].Path;
                    DiffHost.Content = DiffView.Create(diff, path);
                    UpdatePatchMode();
                }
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

    private void UpdatePatchMode()
    {
        RawPatch.IsVisible = DiffHost.Content is not null;
        DiffHost.IsVisible = RawPatch.IsVisible && RawPatch.IsChecked != true;
        PatchText.IsVisible = !DiffHost.IsVisible;
    }

    private static Control ChangeLabel(WorktreeChange change)
    {
        var tone = change.Status switch { 'A' => "success", 'D' => "danger", _ => "question" };
        var symbol = Typography.Text(change.Status.ToString(), "path " + tone);
        var fileName = Path.GetFileName(change.Path);
        var name = Typography.Text(fileName, "small");
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var counts = MainWindow.WorktreeCounts(change.Added, change.Removed);
        Grid.SetColumn(name, 1);
        Grid.SetColumn(counts, 2);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 6,
            Children = { symbol, name, counts } };
        ToolTip.SetTip(row, change.Path);
        AutomationProperties.SetName(row, change.Path);
        return row;
    }
}
