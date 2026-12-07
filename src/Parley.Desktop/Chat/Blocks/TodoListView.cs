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
    internal static Control Create(IReadOnlyList<ChatTodo> todos)
    {
        var list = new StackPanel { Spacing = 4 };
        for (var index = 0; index < todos.Count; index++)
        {
            var row = Row(todos[index]);
            list.Children.Add(row);
        }

        return list;
    }

    internal static Control Row(ChatTodo todo)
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
        icon.Classes.Add("todo-status");
        icon.Classes.Set("completed", completed);
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 2, 0, 0);
        var status = UiText.Get("Todo" + todo.Status);
        AutomationProperties.SetName(label, text + " · " + status);
        ToolTip.SetTip(label, status);
        Grid.SetColumn(label, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("20,*"), ColumnSpacing = 6, Children = { icon, label } };
    }
}
