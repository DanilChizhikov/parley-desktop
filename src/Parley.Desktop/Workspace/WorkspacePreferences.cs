namespace Parley.Desktop.Workspace;

internal sealed record WorkspacePreferences
{
    public bool AutoMerge { get; init; }

    internal bool AllowsAutoMerge(AutoMergeMode mode) =>
        mode == AutoMergeMode.On || mode == AutoMergeMode.None && AutoMerge;
}
