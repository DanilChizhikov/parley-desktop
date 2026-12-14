using Avalonia.Controls;
using Avalonia.Media;

namespace Parley.Desktop.Appearance;

internal static class Typography
{
    internal const double Micro = 10;
    internal const double Caption = 11;
    internal const double Small = 12;
    internal const double Body = 13;
    internal const double Title = 15;
    internal const double BodyLine = 20;
    internal const double SmallLine = 16;

    internal static FontFamily Mono { get; } = FontFamily.Parse("avares://Parley.Desktop/Assets/Fonts#Geist Mono");

    internal static TextBlock Text(string? text, string classes)
    {
        var block = new TextBlock { Text = text, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        var names = classes.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        block.Classes.AddRange(names);
        return block;
    }
}
