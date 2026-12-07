using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Media.Transformation;
using Avalonia.Threading;

namespace Parley.Desktop.Appearance;

internal static class Motion
{
    private static readonly Easing EaseOut = Easing.Parse("0.16,1,0.3,1");
    private static readonly TransformOperations Rest = TransformOperations.Parse("translate(0px,0px) scale(1)");
    private static readonly TransformOperations Below = TransformOperations.Parse("translate(0px,8px) scale(1)");
    private static readonly TransformOperations Above = TransformOperations.Parse("translate(0px,-4px) scale(1)");
    private static readonly TransformOperations Right = TransformOperations.Parse("translate(16px,0px) scale(1)");
    private static readonly TransformOperations Small = TransformOperations.Parse("translate(0px,0px) scale(0.96)");

    internal static void EnterFromBelow(Visual target) => Play(target, (Below, 180));

    internal static void EnterFromAbove(Visual target) => Play(target, (Above, 180));

    internal static void EnterFromRight(Visual target) => Play(target, (Right, 220));

    internal static void ScaleIn(Visual target) => Play(target, (Small, 160));

    internal static void FadeIn(Visual target) => Play(target, (Rest, 150));

    private static void Play(Visual target, (TransformOperations From, int Milliseconds) motion)
    {
        var duration = TimeSpan.FromMilliseconds(motion.Milliseconds);
        var opacity = new DoubleTransition { Property = Visual.OpacityProperty, Duration = duration, Easing = EaseOut };
        var transform = new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = duration, Easing = EaseOut };
        var previous = target.Transitions;
        target.Transitions = null;
        target.Opacity = 0;
        target.RenderTransform = motion.From;
        target.Transitions = [opacity, transform];
        Dispatcher.UIThread.Post(() =>
        {
            target.Opacity = 1;
            target.RenderTransform = Rest;
            DispatcherTimer.RunOnce(() => target.Transitions = previous, duration);
        }, DispatcherPriority.Render);
    }
}
