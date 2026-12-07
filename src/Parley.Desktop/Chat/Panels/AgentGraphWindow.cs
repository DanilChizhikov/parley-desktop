using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Parley.Desktop.Chat.Blocks;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Panels;

internal sealed class AgentGraphWindow : Window
{
    private readonly Func<IReadOnlyList<AgentNode>> _read;
    private readonly TranscriptContext _context;
    private readonly AgentGraphCanvas _canvas = new();
    private readonly ContentControl _details = new() { HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
    private IReadOnlyList<AgentNode> _nodes = [];
    private bool _queued;

    internal AgentGraphWindow(Func<IReadOnlyList<AgentNode>> read, TranscriptContext context)
    {
        _read = read;
        _context = context;
        Title = UiText.Get("AgentsWindowTitle");
        Width = 980;
        Height = 620;
        MinWidth = 560;
        MinHeight = 340;
        Classes.Add("dialog");
        var scroller = new ScrollViewer { Content = _details, Padding = new Thickness(16) };
        var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("*,360"), Margin = new Thickness(12), ColumnSpacing = 12 };
        Grid.SetColumn(scroller, 1);
        layout.Children.Add(_canvas);
        layout.Children.Add(scroller);
        Content = layout;
        _canvas.NodeSelected += id =>
        {
            _canvas.Show(_nodes, id);
            ShowDetails(id);
        };
        Refresh();
    }

    internal void OnChatChanged(ProjectChat chat)
    {
        if (_queued)
        {
            return;
        }

        _queued = true;
        DispatcherTimer.RunOnce(() =>
        {
            _queued = false;
            Refresh();
        }, TimeSpan.FromMilliseconds(250));
    }

    private void Refresh()
    {
        _nodes = _read();
        _canvas.Show(_nodes, _canvas.Selected);
        ShowDetails(_canvas.Selected);
    }

    private void ShowDetails(string? id)
    {
        var node = _nodes.FirstOrDefault(item => item.Id == id) ?? _nodes.FirstOrDefault();
        _details.Content = node is null ? null : AgentDetailsView.Create(node, _context);
    }
}
