using System.Text;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat;

internal sealed class ChatLine(string label)
{
    internal string Label { get; } = label;
    internal StringBuilder Content { get; } = new();
    internal string Title => UiText.Get(Label);
}
