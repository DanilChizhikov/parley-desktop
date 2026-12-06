using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Shell;

internal sealed class SidePanelTabStrip : UserControl
{
    private readonly WrapPanel _panel = new() { ItemSpacing = 2, LineSpacing = 2 };
    private readonly Dictionary<ChatDetailsSection, (Button Button, TextBlock Count, string Label)> _tabs = [];

    internal ChatDetailsSection Selected { get; private set; } = ChatDetailsSection.Todos;

    internal event Action<ChatDetailsSection>? SectionSelected;

    public SidePanelTabStrip()
    {
        Content = _panel;
    }

    internal void SetSections(IReadOnlyList<ChatDetailsSection> sections)
    {
        _panel.Children.Clear();
        _tabs.Clear();
        for (var index = 0; index < sections.Count; index++)
        {
            var section = sections[index];
            var label = UiText.Get("Details" + section);
            var icon = new LineIcon { Data = Icon(section), Width = 15, Height = 15 };
            var count = new TextBlock { IsVisible = false, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.Medium };
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { icon, count } };
            var button = new Button { Content = content };
            button.Classes.Add("side-tab");
            LineIcon.Label(button, label);
            button.Click += (_, _) => Select(section, notify: true);
            _tabs.Add(section, (button, count, label));
            _panel.Children.Add(button);
        }

        Select(Selected, notify: false);
    }

    internal void Select(ChatDetailsSection section, bool notify)
    {
        if (!_tabs.ContainsKey(section))
        {
            return;
        }

        Selected = section;
        foreach (var pair in _tabs)
        {
            pair.Value.Button.Classes.Set("selected", pair.Key == section);
        }

        if (notify)
        {
            SectionSelected?.Invoke(section);
        }
    }

    internal void SetCount(ChatDetailsSection section, string? count)
    {
        if (!_tabs.TryGetValue(section, out var tab))
        {
            return;
        }

        tab.Count.Text = count;
        tab.Count.IsVisible = !string.IsNullOrEmpty(count);
        var label = string.IsNullOrEmpty(count) ? tab.Label : $"{tab.Label} · {count}";
        LineIcon.Label(tab.Button, label);
    }

    internal static Geometry Icon(ChatDetailsSection section) => section switch
    {
        ChatDetailsSection.Todos => IconGeometry.ListTodo,
        ChatDetailsSection.Plan => IconGeometry.Map,
        ChatDetailsSection.Tasks => IconGeometry.Activity,
        ChatDetailsSection.Agents => IconGeometry.Network,
        ChatDetailsSection.Mcp => IconGeometry.Plug,
        ChatDetailsSection.Skills => IconGeometry.Sparkles,
        ChatDetailsSection.Usage => IconGeometry.Usage,
        ChatDetailsSection.Presets => IconGeometry.Layers,
        _ => IconGeometry.Circle,
    };
}
