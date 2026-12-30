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
    private readonly AgentGraphScreen _screen;
    private bool _queued;
    private bool _closed;

    internal event Action<Guid>? OpenChat;
    internal event Action<AgentNode, StackPanel>? AddActions;
    internal event Action<double>? DetailsWidthChanged;

    internal AgentGraphWindow(Func<IReadOnlyList<AgentNode>> read, TranscriptContext context, double preferredDetailsWidth = 0)
    {
        _read = read;
        _context = context;
        _screen = new AgentGraphScreen(preferredDetailsWidth);
        _screen.DetailsWidthChanged += width => DetailsWidthChanged?.Invoke(width);
        Title = UiText.Get("AgentsWindowTitle");
        Width = 980;
        Height = 620;
        MinWidth = 560;
        MinHeight = 340;
        Classes.Add("dialog");
        Content = _screen;
        _screen.Closed += Close;
        _screen.OpenWindow += Activate;
        _screen.OpenChat += id => OpenChat?.Invoke(id);
        _screen.AddActions += (node, panel) => AddActions?.Invoke(node, panel);
        Closed += (_, _) => _closed = true;
        Opened += (_, _) => Refresh();
    }

    internal void OnChatChanged(ProjectChat chat)
    {
        if (_queued || _closed)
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
        if (!_closed)
        {
            var nodes = _read();
            var title = nodes.FirstOrDefault()?.Title ?? UiText.Get("NoChatOpen");
            _screen.Show(title, nodes, _context);
        }
    }
}
