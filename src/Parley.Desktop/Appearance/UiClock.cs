using Avalonia.Threading;

namespace Parley.Desktop.Appearance;

internal static class UiClock
{
    private static readonly DispatcherTimer Timer = new(TimeSpan.FromSeconds(1), DispatcherPriority.Background, OnTick);
    private static event Action? Ticked;
    private static int _subscribers;

    internal static void Subscribe(Action listener)
    {
        Ticked += listener;
        _subscribers++;
        if (!Timer.IsEnabled)
        {
            Timer.Start();
        }
    }

    internal static void Unsubscribe(Action listener)
    {
        Ticked -= listener;
        _subscribers = Math.Max(0, _subscribers - 1);
        if (_subscribers == 0)
        {
            Timer.Stop();
        }
    }

    private static void OnTick(object? sender, EventArgs args) => Ticked?.Invoke();
}
