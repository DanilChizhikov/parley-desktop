namespace Parley.Desktop.Workspace;

internal sealed record WorkspacePreferences
{
    public bool AutoMerge { get; init; }
    public bool UseWorktrees { get; init; } = true;
    public DesktopTheme Theme { get; init; } = DesktopTheme.System;

    internal bool AllowsAutoMerge(AutoMergeMode mode) =>
        mode == AutoMergeMode.On || mode == AutoMergeMode.None && AutoMerge;
}
