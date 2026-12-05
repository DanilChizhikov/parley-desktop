using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using AvaloniaEdit.TextMate;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;
using TextMateSharp.Grammars;

namespace Parley.Desktop.Files;

public sealed partial class FileBrowser : UserControl, IDisposable
{
    private CancellationTokenSource? _rootLifetime;
    private CancellationTokenSource? _fileRead;
    private ProjectFiles? _files;
    private ProjectFileEntry? _selected;
    private RegistryOptions? _languages;
    private TextMate.Installation? _highlighting;

    public FileBrowser()
    {
        InitializeComponent();
        OpenExternalButton.Content = UiText.Get("OpenExternal");
        OpenExternalButton.IsEnabled = false;
        OpenExternalButton.Click += OpenExternal;
        FileTree.SelectionChanged += SelectFile;
        ActualThemeVariantChanged += (_, _) =>
        {
            _languages = null;
            ApplySyntax(_selected?.Name);
        };
        Editor.Options.EnableHyperlinks = false;
        ShowMessage("FileBrowserEmpty");
    }

    public void Dispose()
    {
        _rootLifetime?.Cancel();
        _rootLifetime?.Dispose();
        _fileRead?.Cancel();
        _fileRead?.Dispose();
        _highlighting?.Dispose();
    }

    internal void SetRoot(string? root)
    {
        if (WorkspacePaths.Equal(_files?.Root, root))
        {
            return;
        }

        _rootLifetime?.Cancel();
        _rootLifetime?.Dispose();
        _fileRead?.Cancel();
        _files = root is null ? null : new ProjectFiles(root);
        _rootLifetime = root is null ? null : new CancellationTokenSource();
        _selected = null;
        FileTree.Items.Clear();
        FileLocation.Text = root;
        ToolTip.SetTip(FileLocation, root);
        OpenExternalButton.IsEnabled = false;
        ApplySyntax(null);
        ShowMessage(root is null ? "FileBrowserUnavailable" : "FileBrowserEmpty");
        if (root is not null)
        {
            var name = Path.GetFileName(root);
            var entry = new ProjectFileEntry(name.Length == 0 ? root : name, string.Empty, true);
            FileTree.Items.Add(CreateItem(entry));
        }
    }

    private TreeViewItem CreateItem(ProjectFileEntry entry)
    {
        var item = new TreeViewItem { Header = entry.Name, Tag = entry };
        if (entry.IsDirectory)
        {
            var placeholder = new TreeViewItem { Header = UiText.Get("FileTreeLoading"), IsEnabled = false };
            item.Items.Add(placeholder);
            item.Expanded += ExpandFolder;
        }

        return item;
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
        if (FileTree.SelectedItem is not TreeViewItem { Tag: ProjectFileEntry { IsDirectory: false } entry } ||
            _files is not { } files || _rootLifetime is not { } lifetime)
        {
            return;
        }

        _fileRead?.Cancel();
        _fileRead?.Dispose();
        _fileRead = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = _fileRead.Token;
        _selected = entry;
        FileLocation.Text = entry.RelativePath;
        ToolTip.SetTip(FileLocation, entry.RelativePath);
        OpenExternalButton.IsEnabled = true;
        ApplySyntax(null);
        ShowMessage("FileTreeLoading");
        try
        {
            var preview = await files.ReadAsync(entry.RelativePath, token);
            token.ThrowIfCancellationRequested();
            if (preview.State == FilePreviewState.Text)
            {
                Editor.Text = preview.Text;
                ApplySyntax(entry.Name);
                Editor.IsVisible = true;
                PreviewMessage.IsVisible = false;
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
            ToolTip.SetTip(OpenExternalButton, UiText.Get("OpenExternalFailed"));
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

        var theme = ActualThemeVariant == ThemeVariant.Dark ? ThemeName.DarkPlus : ThemeName.LightPlus;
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
        Editor.Text = string.Empty;
        PreviewMessage.Text = UiText.Get(key);
        PreviewMessage.IsVisible = true;
    }
}
