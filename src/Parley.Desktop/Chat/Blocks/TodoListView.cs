using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Blocks;

internal static class TodoListView
{
    internal static Control Create(IReadOnlyList<ChatTodo> todos, bool showStatus = false)
    {
        var list = new StackPanel { Spacing = 4 };
        for (var index = 0; index < todos.Count; index++)
        {
            var row = Row(todos[index], showStatus);
            list.Children.Add(row);
        }

        return list;
    }

    private static Control Row(ChatTodo todo, bool showStatus)
    {
        var active = todo.Status == ChatTodoStatus.InProgress;
        var completed = todo.Status == ChatTodoStatus.Completed;
        var text = active && !string.IsNullOrWhiteSpace(todo.ActiveText) ? todo.ActiveText : todo.Text;
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = Typography.BodyLine };
        label.Classes.Set("muted", completed);
        if (completed)
        {
            label.TextDecorations = TextDecorations.Strikethrough;
        }

        Control icon = active
            ? new LoadingSpinner { Width = 14, Height = 14 }
            : new LineIcon { Data = completed ? IconGeometry.CircleCheck : IconGeometry.Circle, Width = 16, Height = 16 };
        if (completed)
        {
            var check = new LineIcon { Data = IconGeometry.Check, Width = 11, Height = 11, StrokeWidth = 3,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            icon = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Child = check };
            icon.Classes.Add("todo-done");
        }
        icon.Classes.Add(active ? "status-running" : "todo-status");
        icon.Classes.Set("completed", completed);
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 2, 0, 0);
        var status = UiText.Get("Todo" + todo.Status);
        AutomationProperties.SetName(label, text + " · " + status);
        ToolTip.SetTip(label, status);
        Grid.SetColumn(label, 1);
        var state = Typography.Text(status, "caption faint");
        state.IsVisible = showStatus;
        state.VerticalAlignment = VerticalAlignment.Top;
        state.Margin = new Thickness(0, 3, 0, 0);
        Grid.SetColumn(state, 2);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("16,*,Auto"), ColumnSpacing = 8, MinHeight = 28,
            Children = { icon, label, state } };
    }
}
