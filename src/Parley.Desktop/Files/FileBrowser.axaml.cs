using Avalonia.Automation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.TextMate;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Properties;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Files.Usages;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;
using TextMateSharp.Grammars;

namespace Parley.Desktop.Files;

public sealed partial class FileBrowser : UserControl, IDisposable
{
    private readonly Dictionary<string, char> _changes = new(WorkspacePaths.Comparer);
    private CancellationTokenSource? _rootLifetime;
    private CancellationTokenSource? _fileRead;
    private ProjectFiles? _files;
    private ProjectFileEntry? _selected;
    private TreeViewItem? _selectedItem;
    private FilePreview? _preview;
    private FileSystemWatcher? _watcher;
    private CancellationTokenSource? _diskCheck;
    private RegistryOptions? _languages;
    private TextMate.Installation? _highlighting;
    private bool _fileAction;
    private bool _restoringSelection;
    private bool _diskChanged;

    internal bool IsDirty => _preview is { State: FilePreviewState.Text } && Editor.IsModified;
    internal bool CanMerge => !IsDirty && !_fileAction;

    public FileBrowser()
    {
        InitializeComponent();
        _codeLens = new CodeLensRenderer(Editor, CodeLensLayer);
        BindCodeUsages();
        AutomationProperties.SetName(FileTree, UiText.Get("FileTree"));
        AutomationProperties.SetName(Editor, UiText.Get("FileEditor"));
        LineIcon.Label(OpenExternalButton, UiText.Get("OpenExternal"));
        LineIcon.Label(ReloadFileButton, UiText.Get("ReloadFile"));
        LineIcon.Label(SaveFileButton, UiText.Get("Save"));
        SaveFileButton.Content = UiText.Get("Save");
        ReloadConflictButton.Content = UiText.Get("ReloadFile");
        OverwriteConflictButton.Content = UiText.Get("OverwriteFile");
        LineIcon.Label(CloseFileButton, UiText.Get("CloseFile"));
        OpenExternalButton.Click += OpenExternal;
        ReloadFileButton.Click += (_, _) => RunFileActionAsync(ReloadAsync);
        SaveFileButton.Click += (_, _) => RunFileActionAsync(owner => SaveAsync(owner));
        ReloadConflictButton.Click += (_, _) => RunFileActionAsync(ReloadAsync);
        OverwriteConflictButton.Click += (_, _) => RunFileActionAsync(owner => SaveAsync(owner));
        CloseFileButton.Click += (_, _) => RunFileActionAsync(CloseIfAllowedAsync);
        FileTree.SelectionChanged += SelectFile;
        Editor.PropertyChanged += (_, args) =>
        {
            if (args.Property == TextEditor.IsModifiedProperty)
            {
                UpdateFileControls();
            }
        };
        AddHandler(KeyDownEvent, OnFileShortcut, RoutingStrategies.Tunnel);
        ActualThemeVariantChanged += (_, _) =>
        {
            _languages = null;
            ApplySyntax(_selected?.Name);
        };
        Editor.Options.EnableHyperlinks = false;
        EditorShortcuts.Bind(Editor);
        ShowMessage("FileBrowserEmpty");
        UpdateFileControls();
    }

    public void Dispose()
    {
        _usageIndex.Dispose();
        _codeLens.Dispose();
        _usageCursor.Dispose();
        StopWatching();
        _rootLifetime?.Cancel();
        _rootLifetime?.Dispose();
        _fileRead?.Cancel();
        _fileRead?.Dispose();
        _highlighting?.Dispose();
    }

    internal void SetRoot(string? root, string? projectName, IReadOnlyList<ProjectFolder>? folders = null)
    {
        if (IsDirty || WorkspacePaths.Equal(_files?.Root, root) && (_files is null || _files.Folders.SequenceEqual(folders ?? [])))
        {
            return;
        }

        _rootLifetime?.Cancel();
        _rootLifetime?.Dispose();
        _fileRead?.Cancel();
        _files = root is null ? null : new ProjectFiles(root, folders);
        _changes.Clear();
        _rootLifetime = root is null ? null : new CancellationTokenSource();
        SetUsageRoot(_files, _rootLifetime?.Token ?? default);
        ClearFile();
        FileTree.Items.Clear();
        if (_files is { Folders.Count: > 0 })
        {
            for (var index = 0; index < _files.Folders.Count; index++)
            {
                var folder = _files.Folders[index];
                var folderEntry = new ProjectFileEntry(folder.Alias, folder.Alias, true);
                var node = CreateItem(folderEntry);
                ToolTip.SetTip(node, folder.Path);
                FileTree.Items.Add(node);
            }
            return;
        }
        if (root is not null)
        {
            var name = projectName ?? Path.GetFileName(root);
            var entry = new ProjectFileEntry(name.Length == 0 ? root : name, string.Empty, true);
            var item = CreateItem(entry);
            FileTree.Items.Add(item);
            item.IsExpanded = true;
        }
    }

    internal void SetChanges(string project, WorktreeReview? review)
    {
        _changes.Clear();
        if (review is not null && _files is not null)
        {
            var relative = Path.GetRelativePath(review.MainRoot, project);
            var projectPrefix = relative == "." ? string.Empty : relative.Replace(Path.DirectorySeparatorChar, '/') + "/";
            for (var index = 0; index < review.Changes.Count; index++)
            {
                var item = review.Changes[index];
                if (item.Path.StartsWith(projectPrefix, StringComparison.Ordinal))
                {
                    _changes[item.Path[projectPrefix.Length..].Replace('/', Path.DirectorySeparatorChar)] = item.Status;
                }
            }
        }
        UpdateTreeHeaders(FileTree);
    }

    private void UpdateTreeHeaders(ItemsControl parent)
    {
        for (var index = 0; index < parent.Items.Count; index++)
        {
            if (parent.Items[index] is TreeViewItem { Tag: ProjectFileEntry entry } item)
            {
                item.Header = EntryHeader(entry);
                UpdateTreeHeaders(item);
            }
        }
    }

    internal async Task<bool> CloseForWorkspaceChangeAsync(Window owner)
    {
        if (_fileAction)
        {
            return false;
        }

        SetFileAction(true);
        try
        {
            return await CloseIfAllowedAsync(owner);
        }
        finally
        {
            SetFileAction(false);
        }
    }

    internal async Task<bool> OpenReferenceAsync(ChatFileLink reference, Window owner)
    {
        if (_fileAction || _files is not { } files || _rootLifetime is not { } lifetime)
        {
            return false;
        }

        var path = reference.Path;
        if (Path.IsPathFullyQualified(path))
        {
            path = files.RelativePath(path);
        }

        var resolved = files.Resolve(path, directory: false);
        var entry = new ProjectFileEntry(Path.GetFileName(resolved), path, false);
        SetFileAction(true);
        try
        {
            if (!await ConfirmChangesAsync(owner) || !ReferenceEquals(_files, files) || !ReferenceEquals(_rootLifetime, lifetime))
            {
                return false;
            }

            _selectedItem = null;
            RestoreSelectedItem(null);
            await OpenPreviewAsync(entry, files, lifetime);
            if (_preview is { State: FilePreviewState.Text } && reference.Line > 0)
            {
                var line = Math.Min(reference.Line, Editor.Document.LineCount);
                Editor.CaretOffset = Editor.Document.GetLineByNumber(line).Offset;
                Dispatcher.UIThread.Post(() =>
                {
                    if (ReferenceEquals(_selected, entry))
                    {
                        Editor.ScrollToLine(line);
                        Editor.Focus();
                    }
                });
            }

            return true;
        }
        finally
        {
            SetFileAction(false);
        }
    }

    internal void EditPreviewFixture()
    {
        if (_preview is { State: FilePreviewState.Text })
        {
            Editor.Document.Insert(Editor.Document.TextLength, "\n// Updated in the editor.\n");
            UpdateFileControls();
        }
    }

    private async Task<bool> CloseIfAllowedAsync(Window owner)
    {
        if (!await ConfirmChangesAsync(owner))
        {
            return false;
        }

        ClearFile();
        return true;
    }

    private async Task<bool> ConfirmChangesAsync(Window owner)
    {
        if (!IsDirty || _selected is not { } entry)
        {
            return true;
        }

        var title = UiText.Get("UnsavedFile");
        var message = UiText.Format("UnsavedFileConfirmation", entry.RelativePath);
        var choice = await ChoiceDialog.ShowAsync(owner, (title, message),
            UiText.Get("Save"), UiText.Get("DiscardFileChanges"), UiText.Get("CancelAction"));
        return choice == 1 || choice == 0 && await SaveAsync(owner);
    }

    internal event Action? FileSaved;

    private async Task<bool> SaveAsync(Window owner)
    {
        if (!IsDirty || _preview is not { Format: { } format } preview ||
            _selected is not { } entry || _files is not { } files || _rootLifetime is not { } lifetime)
        {
            return !IsDirty;
        }

        var token = lifetime.Token;
        var expected = preview.Revision;
        try
        {
            while (true)
            {
                var update = (Editor.Text, format, expected);
                var result = await files.SaveAsync(entry.RelativePath, update, token);
                if (result.Saved)
                {
                    _preview = preview with { Revision = result.Current };
                    Editor.IsModified = false;
                    SetDiskChanged(false);
                    FileSaved?.Invoke();
                    return true;
                }

                SetDiskChanged(true);
                var title = UiText.Get("FileChangedOnDisk");
                var message = UiText.Format("FileConflictConfirmation", entry.RelativePath);
                var choice = await ChoiceDialog.ShowAsync(owner, (title, message),
                    UiText.Get("ReloadFile"), UiText.Get("OverwriteFile"), UiText.Get("CancelAction"));
                if (choice == 0)
                {
                    await OpenPreviewAsync(entry, files, lifetime);
                    return true;
                }

                if (choice != 1)
                {
                    return false;
                }

                expected = result.Current;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException or System.Text.EncoderFallbackException)
        {
            ShowNotice("FileSaveFailed");
            return false;
        }
    }

    private async Task ReloadAsync(Window owner)
    {
        if (_selected is not { } entry || _files is not { } files || _rootLifetime is not { } lifetime)
        {
            return;
        }

        if (IsDirty)
        {
            var title = UiText.Get("ReloadFile");
            var message = UiText.Format("UnsavedFileConfirmation", entry.RelativePath);
            var choice = await ChoiceDialog.ShowAsync(owner, (title, message),
                UiText.Get("DiscardFileChanges"), UiText.Get("CancelAction"));
            if (choice != 0)
            {
                return;
            }
        }

        await OpenPreviewAsync(entry, files, lifetime);
    }

    private async void RunFileActionAsync(Func<Window, Task> action)
    {
        if (_fileAction || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        SetFileAction(true);
        try
        {
            await action(owner);
        }
        finally
        {
            SetFileAction(false);
        }
    }

    private void SetFileAction(bool active)
    {
        _fileAction = active;
        FileTree.IsEnabled = !active;
        UpdateFileControls();
    }

    private void OnFileShortcut(object? sender, KeyEventArgs args)
    {
        if (HandleUsageShortcut(args))
        {
            args.Handled = true;
            return;
        }

        if (args.Key == Key.S && args.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta && IsDirty)
        {
            RunFileActionAsync(owner => SaveAsync(owner));
            args.Handled = true;
        }
    }

    private TreeViewItem CreateItem(ProjectFileEntry entry)
    {
        var item = new TreeViewItem { Header = EntryHeader(entry), Tag = entry };
        if (entry.IsDirectory)
        {
            var placeholder = new TreeViewItem { Header = UiText.Get("FileTreeLoading"), IsEnabled = false };
            item.Items.Add(placeholder);
            item.Expanded += ExpandFolder;
        }

        return item;
    }

    private Grid EntryHeader(ProjectFileEntry entry)
    {
        var title = Typography.Text(entry.Name, "small");
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var symbol = new LineIcon { Data = entry.IsDirectory ? IconGeometry.Folder : IconGeometry.FileText, Width = 14, Height = 14 };
        symbol.Classes.Add("muted");
        Grid.SetColumn(title, 1);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 6, Children = { symbol, title } };
        if (_changes.TryGetValue(entry.RelativePath, out var status))
        {
            var mark = Typography.Text(status.ToString(), status == 'A' ? "path success" : "path question");
            Grid.SetColumn(mark, 2);
            row.Children.Add(mark);
        }
        return row;
    }

    private async void ExpandFolder(object? sender, RoutedEventArgs args)
    {
        if (!ReferenceEquals(sender, args.Source) ||
            sender is not TreeViewItem { Tag: ProjectFileEntry entry } item ||
            _files is not { } files || _rootLifetime is not { } lifetime)
        {
            return;
        }

        item.Expanded -= ExpandFolder;
        var token = lifetime.Token;
        try
        {
            var children = await files.ListAsync(entry.RelativePath, token);
            token.ThrowIfCancellationRequested();
            item.Items.Clear();
            for (var i = 0; i < children.Length; i++)
            {
                item.Items.Add(CreateItem(children[i]));
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            item.Items.Clear();
            item.Items.Add(new TreeViewItem { Header = UiText.Get("FileListFailed"), IsEnabled = false });
            item.Expanded += ExpandFolder;
        }
    }

    private async void SelectFile(object? sender, SelectionChangedEventArgs args)
    {
        if (_fileAction || _restoringSelection ||
            FileTree.SelectedItem is not TreeViewItem { Tag: ProjectFileEntry { IsDirectory: false } entry } item ||
            ReferenceEquals(item, _selectedItem) || _files is not { } files ||
            _rootLifetime is not { } lifetime || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        SetFileAction(true);
        try
        {
            if (!await ConfirmChangesAsync(owner))
            {
                RestoreSelectedItem(_selectedItem);
                return;
            }

            if (ReferenceEquals(_files, files) && ReferenceEquals(_rootLifetime, lifetime))
            {
                _selectedItem = item;
                await OpenPreviewAsync(entry, files, lifetime);
            }
        }
        finally
        {
            SetFileAction(false);
        }
    }

    private async Task OpenPreviewAsync(ProjectFileEntry entry, ProjectFiles files, CancellationTokenSource lifetime)
    {
        StopWatching();
        _fileRead?.Cancel();
        _fileRead?.Dispose();
        _fileRead = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = _fileRead.Token;
        _selected = entry;
        _preview = null;
        SetDiskChanged(false);
        ApplySyntax(null);
        ShowMessage("FileTreeLoading");
        try
        {
            var preview = await files.ReadAsync(entry.RelativePath, token);
            token.ThrowIfCancellationRequested();
            if (preview.State == FilePreviewState.Text)
            {
                Editor.Text = preview.Text;
                Editor.IsModified = false;
                _preview = preview;
                ApplySyntax(entry.Name);
                Editor.IsVisible = true;
                PreviewMessage.IsVisible = false;
                WatchFile(entry, files, token);
                UpdateUsageDocument();
            }
            else
            {
                ShowMessage(preview.State == FilePreviewState.TooLarge ? "FilePreviewTooLarge" : "FilePreviewBinary");
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            if (!token.IsCancellationRequested)
            {
                ShowMessage("FileReadFailed");
            }
        }
    }

    private void WatchFile(ProjectFileEntry entry, ProjectFiles files, CancellationToken token)
    {
        try
        {
            var path = files.Resolve(entry.RelativePath, directory: false);
            var directory = Path.GetDirectoryName(path)!;
            var watcher = new FileSystemWatcher(directory)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime
            };
            _watcher = watcher;
            FileSystemEventHandler changed = (_, args) =>
            {
                if (WorkspacePaths.Equal(args.FullPath, path))
                {
                    Dispatcher.UIThread.Post(() => ObserveDisk(entry, files, token));
                }
            };
            watcher.Changed += changed;
            watcher.Created += changed;
            watcher.Deleted += changed;
            watcher.Renamed += (_, args) =>
            {
                if (WorkspacePaths.Equal(args.OldFullPath, path) || WorkspacePaths.Equal(args.FullPath, path))
                {
                    Dispatcher.UIThread.Post(() => ObserveDisk(entry, files, token));
                }
            };
            watcher.Error += (_, _) => Dispatcher.UIThread.Post(() => ObserveDisk(entry, files, token));
            watcher.EnableRaisingEvents = true;
            ObserveDisk(entry, files, token);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetDiskChanged(true);
        }
    }

    private async void ObserveDisk(ProjectFileEntry entry, ProjectFiles files, CancellationToken document)
    {
        if (document.IsCancellationRequested)
        {
            return;
        }

        _diskCheck?.Cancel();
        _diskCheck?.Dispose();
        _diskCheck = CancellationTokenSource.CreateLinkedTokenSource(document);
        var token = _diskCheck.Token;
        try
        {
            await Task.Delay(120, token);
            var revision = await files.ReadRevisionAsync(entry.RelativePath, token);
            token.ThrowIfCancellationRequested();
            if (_preview is { } preview)
            {
                SetDiskChanged(revision != preview.Revision);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            if (!token.IsCancellationRequested)
            {
                SetDiskChanged(true);
            }
        }
    }

    private void StopWatching()
    {
        _watcher?.Dispose();
        _watcher = null;
        _diskCheck?.Cancel();
        _diskCheck?.Dispose();
        _diskCheck = null;
    }

    private void ClearFile()
    {
        StopWatching();
        _fileRead?.Cancel();
        _selected = null;
        _selectedItem = null;
        _preview = null;
        RestoreSelectedItem(null);
        ApplySyntax(null);
        ShowMessage(_files is null ? "FileBrowserUnavailable" : "FileBrowserEmpty");
        SetDiskChanged(false);
    }

    private void RestoreSelectedItem(TreeViewItem? item)
    {
        _restoringSelection = true;
        try
        {
            FileTree.SelectedItem = item;
        }
        finally
        {
            _restoringSelection = false;
        }
    }

    private void UpdateFileControls()
    {
        var location = _selected?.RelativePath ?? _files?.Root;
        FileLocation.Text = _selected is { } entry ? Path.GetDirectoryName(entry.RelativePath) : location;
        FileName.Text = _selected?.Name;
        FileName.IsVisible = _selected is not null;
        FileDirty.IsVisible = IsDirty;
        ToolTip.SetTip(FileLocation, location);
        OpenExternalButton.IsVisible = _selected is not null;
        OpenExternalButton.IsEnabled = !_fileAction;
        ReloadFileButton.IsVisible = _selected is not null;
        ReloadFileButton.IsEnabled = !_fileAction;
        CloseFileButton.IsVisible = _selected is not null;
        CloseFileButton.IsEnabled = !_fileAction;
        SaveFileButton.IsVisible = IsDirty;
        SaveFileButton.IsEnabled = IsDirty && !_fileAction;
        Editor.IsReadOnly = _fileAction || _preview is null;
    }

    private void SetDiskChanged(bool changed)
    {
        if (_diskChanged != changed || !changed)
        {
            _diskChanged = changed;
            ShowNotice(changed ? "FileChangedOnDisk" : null);
        }

        UpdateFileControls();
    }

    private void ShowNotice(string? key)
    {
        FileNotice.Text = key is null ? null : UiText.Get(key);
        FileNoticeBar.IsVisible = key is not null;
        FileConflictActions.IsVisible = key == "FileChangedOnDisk";
    }

    private async void OpenExternal(object? sender, RoutedEventArgs args)
    {
        if (_files is not { } files || _selected is not { } entry || TopLevel.GetTopLevel(this) is not { } window)
        {
            return;
        }

        var opened = false;
        try
        {
            var path = files.Resolve(entry.RelativePath, directory: false);
            var file = new FileInfo(path);
            opened = await window.Launcher.LaunchFileInfoAsync(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }

        if (!opened && ReferenceEquals(_files, files) && ReferenceEquals(_selected, entry))
        {
            ShowNotice("OpenExternalFailed");
        }
    }

    private void ApplySyntax(string? name)
    {
        _highlighting?.Dispose();
        _highlighting = null;
        if (name is null)
        {
            return;
        }

        var theme = ActualThemeVariant == DesktopThemes.Dracula ? ThemeName.Dracula
            : DesktopThemes.IsDark(ActualThemeVariant) ? ThemeName.DarkPlus : ThemeName.LightPlus;
        _languages ??= new RegistryOptions(theme);
        var extension = Path.GetExtension(name).ToLowerInvariant();
        var language = _languages.GetLanguageByExtension(extension);
        if (language is not null)
        {
            var scope = _languages.GetScopeByLanguageId(language.Id);
            _highlighting = Editor.InstallTextMate(_languages);
            _highlighting.SetGrammar(scope);
        }
    }

    private void ShowMessage(string key)
    {
        Editor.IsVisible = false;
        ClearUsageDocument();
        Editor.Text = string.Empty;
        PreviewMessage.Text = UiText.Get(key);
        PreviewMessage.IsVisible = true;
    }
}
