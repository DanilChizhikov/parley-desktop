using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AvaloniaEdit.Rendering;
using Parley.Desktop.Chat;
using Parley.Desktop.Files.Usages;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Files;

public sealed partial class FileBrowser
{
    private readonly UsageIndexSession _usageIndex = new(new UsageSourceReader(), new CodeUsageAnalysis());
    private readonly CodeLensRenderer _codeLens;
    private readonly Cursor _usageCursor = new(StandardCursorType.Hand);
    private Cursor? _editorCursor;
    private UsageQuery? _usageQuery;
    private UsageSource? _usageSource;
    private UsageIndex? _usageBoundIndex;
    private UsageLocation? _usageBack;
    private string? _usageBackText;
    private int? _usageContextOffset;
    private bool _usageNavigating;
    private bool _usageUnityRoot;

    private void BindCodeUsages()
    {
        var view = Editor.TextArea.TextView;
        _editorCursor = view.Cursor;
        view.ElementGenerators.Add(_codeLens);
        view.BackgroundRenderers.Add(_codeLens);
        view.AddHandler(PointerPressedEvent, OnUsagePointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        view.PointerMoved += OnUsagePointerMoved;
        view.PointerExited += (_, _) =>
        {
            _codeLens.Hover(null);
            view.Cursor = _editorCursor;
        };
        Editor.TextChanged += (_, _) => UpdateUsageDocument();
        view.KeyUp += (_, args) =>
        {
            if (!UsageModifier(args.KeyModifiers))
            {
                _codeLens.Hover(null);
                view.Cursor = _editorCursor;
            }
        };
        _usageIndex.Changed += ApplyUsageState;
        var label = UiText.Get(OperatingSystem.IsMacOS() ? "CodeUsageShortcutMac" : "CodeUsageShortcutOther");
        FindUsagesButton.Content = UiText.Get("CodeFindUsages");
        Appearance.LineIcon.Label(FindUsagesButton, label);
        Appearance.LineIcon.Label(UsageBackButton, UiText.Get("CodeUsageBack"));
        FindUsagesButton.Click += (_, _) => StartUsageSearch(Editor.CaretOffset, null, false);
        UsageBackButton.Click += (_, _) => RestoreUsageOrigin();
        UsageResults.Navigate += NavigateUsage;
        UsageResults.Closed += CloseUsageResults;
        UsageResults.Refresh += RefreshUsageResults;
        var find = new MenuItem { Header = UiText.Get("CodeFindUsages") };
        var declaration = new MenuItem { Header = UiText.Get("CodeUsageDeclaration") };
        var copy = new MenuItem { Header = UiText.Get("Copy") };
        var cut = new MenuItem { Header = UiText.Get("CodeUsageCut") };
        var paste = new MenuItem { Header = UiText.Get("CodeUsagePaste") };
        find.Click += (_, _) => StartUsageSearch(_usageContextOffset ?? Editor.CaretOffset, null, false);
        declaration.Click += (_, _) => NavigateDeclaration(_usageContextOffset ?? Editor.CaretOffset);
        copy.Click += (_, _) => Editor.Copy();
        cut.Click += (_, _) => Editor.Cut();
        paste.Click += (_, _) => Editor.Paste();
        var menu = new ContextMenu { Items = { find, declaration, new Separator(), cut, copy, paste } };
        menu.Opened += (_, _) =>
        {
            find.IsEnabled = CurrentUsageSource() is not null;
            declaration.IsEnabled = CurrentUsageSymbol(_usageContextOffset ?? Editor.CaretOffset)?.Declaration is not null;
            cut.IsEnabled = !Editor.IsReadOnly;
            paste.IsEnabled = !Editor.IsReadOnly;
        };
        menu.Closed += (_, _) => _usageContextOffset = null;
        view.ContextMenu = menu;
    }

    private void SetUsageRoot(ProjectFiles? files, CancellationToken token)
    {
        CloseUsageResults();
        _usageSource = null;
        _usageBoundIndex = null;
        _usageUnityRoot = files is not null && UsageSourceReader.IsUnityRoot(files);
        _usageIndex.SetRoot(files, token);
        _codeLens.Set(null, null);
    }

    private void ClearUsageDocument()
    {
        var discarded = _usageSource is not null && Editor.IsModified;
        _usageSource = null;
        _usageBoundIndex = null;
        _codeLens.Set(null, null);
        _usageIndex.ClearCurrent(discarded);
        FindUsagesButton.IsVisible = false;
    }

    private UsageSource? CurrentUsageSource() => _usageSource;

    private void UpdateUsageDocument(bool force = false)
    {
        if (_preview is not { State: FilePreviewState.Text } || _selected is not { } entry ||
            !UsageSourceReader.IsCSharp(entry.RelativePath) || UsageSourceReader.IsIgnored(entry.RelativePath, _usageUnityRoot))
        {
            ClearUsageDocument();
            return;
        }

        var source = new UsageSource(entry.RelativePath, Editor.Text);
        _usageSource = source;
        FindUsagesButton.IsVisible = true;
        _usageIndex.Update(source, force);
        ApplyUsageState();
    }

    private void RefreshUsageResults()
    {
        if (CurrentUsageSource() is not null)
        {
            UpdateUsageDocument(force: true);
        }
        else
        {
            _usageIndex.Refresh();
        }
    }

    private UsageSymbol? CurrentUsageSymbol(int offset)
    {
        var source = CurrentUsageSource();
        return source is not null ? _usageBoundIndex?.Find(source.Path, offset) : null;
    }

    private void ApplyUsageState()
    {
        var source = CurrentUsageSource();
        var index = _usageIndex.Index;
        if (source is not null && index?.Document(source.Path) is { } document &&
            string.Equals(source.Text, document.Text, StringComparison.Ordinal))
        {
            _usageBoundIndex = index;
            _codeLens.Set(index, source.Path);
        }
        else
        {
            _usageBoundIndex = null;
            _codeLens.Set(null, null);
        }

        if (_usageQuery is not { } query || !UsageResults.IsVisible)
        {
            return;
        }

        if (index is null)
        {
            var key = _usageIndex.State == UsageIndexState.Indexing ? "CodeUsageIndexing" : "CodeUsageUnavailable";
            UsageResults.ShowStatus(key, query.Name);
            return;
        }

        if (index.Document(query.Source.Path) is not { } origin ||
            !string.Equals(origin.Text, query.Source.Text, StringComparison.Ordinal))
        {
            UsageResults.ShowStatus("CodeUsageStale", query.Name);
            _usageQuery = query with { Quick = false };
            return;
        }

        var symbol = index.Find(query.Source.Path, query.Offset);
        if (symbol is null || query.Name is not null && !string.Equals(query.Name, symbol.Name, StringComparison.Ordinal))
        {
            UsageResults.ShowStatus("CodeUsageUnresolved", query.Name);
            _usageQuery = query with { Quick = false };
            return;
        }

        UsageResults.ShowSymbol(index, symbol);
        _usageQuery = query with { Name = symbol.Name, Quick = false };
        if (query.Quick && symbol.References.Count == 1)
        {
            var location = symbol.References[0];
            UsageResults.SelectLocation(location);
            NavigateUsage(location);
        }
    }

    private void StartUsageSearch(int offset, int? lensId, bool quick)
    {
        if (CurrentUsageSource() is not { } source || _fileAction)
        {
            return;
        }

        var index = _usageIndex.Index;
        var symbol = CurrentUsageSymbol(offset);
        if (lensId is { } id && index?.Document(source.Path) is { } document)
        {
            for (var i = 0; i < document.Declarations.Count; i++)
            {
                var declaration = document.Declarations[i];
                if (declaration.SymbolId == id)
                {
                    offset = declaration.Location.Offset;
                    symbol = index.Symbol(id);
                    break;
                }
            }
        }

        offset = Math.Clamp(offset, 0, source.Text.Length);
        _usageQuery = new UsageQuery(source, offset, symbol?.Name, quick);
        _usageBack = null;
        _usageBackText = null;
        UsageBackButton.IsVisible = false;
        UsageResults.Begin(source.Path);
        UpdateUsageDocument();
    }

    private void CloseUsageResults()
    {
        _usageQuery = null;
        _usageBack = null;
        _usageBackText = null;
        UsageResults.Reset();
        UsageBackButton.IsVisible = false;
    }

    private int? UsageOffset(Point point, TextView view)
    {
        if (Editor.Document is null)
        {
            return null;
        }

        var position = view.GetPositionFloor(point + view.ScrollOffset);
        if (position is not { } value)
        {
            return null;
        }

        var line = Editor.Document.GetLineByNumber(value.Line);
        return line.Offset + Math.Clamp(value.Column - 1, 0, line.Length);
    }

    private static bool UsageModifier(KeyModifiers modifiers) => modifiers ==
        (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control);

    private void OnUsagePointerPressed(object? sender, PointerPressedEventArgs args)
    {
        var view = Editor.TextArea.TextView;
        var point = args.GetPosition(view);
        var properties = args.GetCurrentPoint(view).Properties;
        if (properties.IsRightButtonPressed)
        {
            _usageContextOffset = UsageOffset(point, view);
            return;
        }

        if (!properties.IsLeftButtonPressed || _fileAction)
        {
            return;
        }

        var lens = _codeLens.Hit(point);
        if (lens is { } id)
        {
            args.Handled = true;
            StartUsageSearch(Editor.CaretOffset, id, false);
        }
        else if (UsageModifier(args.KeyModifiers) && CurrentUsageSource() is not null && UsageOffset(point, view) is { } offset)
        {
            args.Handled = true;
            StartUsageSearch(offset, null, true);
        }
    }

    private void OnUsagePointerMoved(object? sender, PointerEventArgs args)
    {
        var view = Editor.TextArea.TextView;
        var point = args.GetPosition(view);
        var binding = UsageModifier(args.KeyModifiers) && _usageSource is { } source && UsageOffset(point, view) is { } offset
            ? _usageBoundIndex?.Binding(source.Path, offset) : null;
        _codeLens.Hover(binding?.Location);
        var interactive = _codeLens.Hit(point) is not null || binding is not null;
        view.Cursor = interactive ? _usageCursor : _editorCursor;
    }

    private bool HandleUsageShortcut(KeyEventArgs args)
    {
        if (args.Key == Key.F7 && args.KeyModifiers == KeyModifiers.Alt && CurrentUsageSource() is not null)
        {
            StartUsageSearch(Editor.CaretOffset, null, false);
            return true;
        }

        if (args.Key == Key.Escape && UsageResults.IsVisible)
        {
            CloseUsageResults();
            return true;
        }

        return false;
    }

    private void NavigateDeclaration(int offset)
    {
        if (CurrentUsageSymbol(offset)?.Declaration is { } location)
        {
            NavigateUsage(location);
        }
    }

    private void RestoreUsageOrigin()
    {
        if (_usageBack is { } origin && _usageBackText is { } text)
        {
            NavigateUsage(origin, text);
        }
    }

    private async void NavigateUsage(UsageLocation location) => await NavigateUsageAsync(location, null);

    private async void NavigateUsage(UsageLocation location, string text) => await NavigateUsageAsync(location, text);

    private async Task NavigateUsageAsync(UsageLocation location, string? expected)
    {
        if (_usageNavigating || _fileAction || TopLevel.GetTopLevel(this) is not Window owner ||
            _files is not { } files || _rootLifetime is not { } lifetime)
        {
            return;
        }

        var index = _usageIndex.Index;
        var indexed = expected ?? index?.Document(location.Path)?.Text;
        if (indexed is null)
        {
            UsageResults.ShowStatus("CodeUsageStale");
            return;
        }

        var originSource = CurrentUsageSource();
        var originOffset = Editor.CaretOffset;
        if (_usageQuery is { } query)
        {
            originSource = query.Source;
            originOffset = query.Offset;
        }

        _usageNavigating = true;
        try
        {
            if (!WorkspacePaths.Equal(_selected?.RelativePath, location.Path))
            {
                var reference = new ChatFileLink(location.Path, 0);
                if (!await OpenReferenceAsync(reference, owner) ||
                    !ReferenceEquals(files, _files) || !ReferenceEquals(lifetime, _rootLifetime))
                {
                    return;
                }
            }

            if (_preview is not { State: FilePreviewState.Text } ||
                !string.Equals(Editor.Text, indexed, StringComparison.Ordinal) ||
                location.Offset < 0 || location.Offset + location.Length > Editor.Document.TextLength)
            {
                UsageResults.ShowStatus("CodeUsageStale");
                UpdateUsageDocument(force: true);
                return;
            }

            if (_usageBack is null && originSource is not null)
            {
                var start = Math.Clamp(originOffset, 0, originSource.Text.Length);
                _usageBack = new UsageLocation(originSource.Path, start, 0, 0, 0);
                _usageBackText = originSource.Text;
                UsageBackButton.IsVisible = true;
            }

            Editor.CaretOffset = location.Offset;
            Editor.Select(location.Offset, location.Length);
            var line = Editor.Document.GetLineByOffset(location.Offset);
            Editor.ScrollTo(line.LineNumber, location.Offset - line.Offset + 1);
            Editor.Focus();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            UsageResults.ShowStatus("CodeUsageStale");
        }
        finally
        {
            _usageNavigating = false;
        }
    }

    private sealed record UsageQuery(UsageSource Source, int Offset, string? Name, bool Quick);
}
