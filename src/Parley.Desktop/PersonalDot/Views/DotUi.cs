using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.PersonalDot.Views;

internal static class DotUi
{
    internal static string Text(string key) => UiText.Get("Dot" + key);

    internal static TextBlock Label(string key, string classes = "") => Typography.Text(Text(key), classes);

    internal static TextBlock Body(string text, string classes = "body")
    {
        var label = Typography.Text(text, classes);
        label.TextWrapping = TextWrapping.Wrap;
        return label;
    }

    internal static Button Button(string key, string classes = "", Geometry? glyph = null)
    {
        var label = Text(key);
        var button = new Button { Content = label };
        button.Classes.Add("dot-action");
        button.Classes.AddRange(classes.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (glyph is not null)
        {
            var icon = new LineIcon { Data = glyph, Width = 14, Height = 14 };
            var text = Typography.Text(label, "");
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { icon, text } };
            button.Content = content;
        }
        AutomationProperties.SetName(button, label);
        return button;
    }

    internal static Button Icon(string key, Geometry glyph)
    {
        var icon = new LineIcon { Data = glyph, Width = 14, Height = 14 };
        var button = new Button { Content = icon };
        button.Classes.AddRange(["quiet", "icon", "compact", "subtle"]);
        LineIcon.Label(button, Text(key));
        return button;
    }

    internal static Control Mark(double size = 16)
    {
        var center = new Border { Width = size * .35, Height = size * .35, CornerRadius = new CornerRadius(size * .175), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        center[!Border.BackgroundProperty] = new DynamicResourceExtension("ParleyFrameBrush");
        var mark = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * .25), Child = center, VerticalAlignment = VerticalAlignment.Center };
        mark[!Border.BackgroundProperty] = new DynamicResourceExtension("ParleyTextBrush");
        return mark;
    }

    internal static Border Card(Control content, string background = "ParleySurfaceBrush")
    {
        var border = new Border { Child = content, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12) };
        border[!Border.BackgroundProperty] = new DynamicResourceExtension(background);
        border[!Border.BorderBrushProperty] = new DynamicResourceExtension("ParleyBorderBrush");
        return border;
    }

    internal static Border Tag(string value, string tone = "muted")
    {
        var label = Body(value, tone);
        label.FontSize = 10.5;
        label.LineHeight = 16;
        label.FontWeight = FontWeight.SemiBold;
        if (tone == "working")
            label[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("ParleyWorkingTextBrush");
        var tag = new Border
        {
            Child = label, CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center
        };
        var background = tone switch
        {
            "working" => "ParleyWorkingTintBrush",
            "success" => "ParleySuccessTintBrush",
            "warning" => "ParleyWarningTintBrush",
            "danger" => "ParleyDangerTintBrush",
            "info" => "ParleyInfoTintBrush",
            _ => "ParleyHoverBrush",
        };
        tag[!Border.BackgroundProperty] = new DynamicResourceExtension(background);
        return tag;
    }

    internal static Border TaskDetail(DotTaskReport task, IReadOnlyList<DotTaskReport> tasks)
    {
        var name = Body(task.Title, "dot-section");
        var agent = Body(task.Agent, "muted small");
        var title = new StackPanel { Spacing = 3, Children = { name, agent } };
        var bot = new LineIcon { Data = IconGeometry.Bot, Width = 18, Height = 18 };
        var state = DotGraphReportPresentation.TaskStatus(task.State);
        var badge = Tag(state.Label, state.Tone);
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8, Children = { bot, title, badge } };
        Grid.SetColumn(title, 1);
        Grid.SetColumn(badge, 2);
        var model = task.Model ?? Text("NotReported");
        var dependencies = task.DependsOn.Count == 0 ? Text("NoDependencies") :
            string.Join(", ", task.DependsOn.Select(id => tasks.FirstOrDefault(item => item.TaskId == id)?.Title ?? id));
        var fields = task.ReportedParent is { } parent ? Fields(("RelayParentRelation", parent), ("Model", model)) : Fields(("Model", model), ("Dependencies", dependencies));
        var result = Label("LastReport", "section-label faint");
        result.Text = result.Text?.ToUpperInvariant();
        result.FontSize = 10.5;
        result.LetterSpacing = .84;
        var body = new StackPanel { Spacing = 9, Children =
        {
            header, fields, result, Body(task.Notes ?? Text("NotReported"), "muted small"), Body(Text("ReportedOnly"), "dot-meta")
        }};
        return Card(body);
    }

    internal static Grid Fields(params (string Key, string Value)[] fields)
    {
        var grid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        for (var index = 0; index < fields.Length; index++)
        {
            var (key, value) = fields[index];
            var text = Body(value, "label");
            var content = new StackPanel { Spacing = 3, Children = { Label(key, "dot-meta"), text } };
            var card = Card(content, "ParleyCardBrush");
            card.Padding = new Thickness(10, 8);
            card.CornerRadius = new CornerRadius(7);
            grid.Children.Add(card);
        }
        void Arrange(int columns)
        {
            if (grid.ColumnDefinitions.Count == columns)
                return;
            grid.ColumnDefinitions = new ColumnDefinitions(columns == 1 ? "*" : "*,*");
            grid.RowDefinitions.Clear();
            for (var index = 0; index < fields.Length; index++)
            {
                if (index % columns == 0)
                    grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                Grid.SetColumn(grid.Children[index], index % columns);
                Grid.SetRow(grid.Children[index], index / columns);
            }
        }
        Arrange(2);
        grid.SizeChanged += (_, _) => Arrange(grid.Bounds.Width <= 380 ? 1 : 2);
        return grid;
    }

    internal static Grid Row(Control left, Control right)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Children = { left, right } };
        Grid.SetColumn(right, 1);
        return grid;
    }
}
