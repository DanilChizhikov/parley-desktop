using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media.Transformation;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Parley.Desktop.Appearance;

internal static class Motion
{
    private static readonly Easing EaseOut = Easing.Parse("0.23,1,0.32,1");
    private static readonly TransformOperations Rest = TransformOperations.Parse("translate(0px,0px) scale(1)");
    private static readonly TransformOperations Below = TransformOperations.Parse("translate(0px,8px) scale(1)");
    private static readonly TransformOperations Above = TransformOperations.Parse("translate(0px,-4px) scale(1)");
    private static readonly TransformOperations Right = TransformOperations.Parse("translate(16px,0px) scale(1)");
    private static readonly TransformOperations Small = TransformOperations.Parse("translate(0px,0px) scale(0.96)");

    internal static bool Reduced { get; } = MotionPreference.Read();

    internal static void Configure(Styles styles)
    {
        if (!Reduced)
        {
            return;
        }

        for (var index = 0; index < styles.Count; index++)
        {
            if (styles[index] is not Avalonia.Themes.Fluent.FluentTheme)
            {
                RemoveAnimations(styles[index]);
            }
        }
    }

    internal static void EnterFromBelow(Visual target) => Play(target, (Below, 180));

    internal static void EnterFromAbove(Visual target) => Play(target, (Above, 180));

    internal static void EnterFromRight(Visual target) => Play(target, (Right, 220));

    internal static void ScaleIn(Visual target) => Play(target, (Small, 160));

    internal static void OpenDialog(Visual target) => Play(target, (Small, 200));

    internal static void FadeScrim(Visual target) => Play(target, (Rest, 180));

    internal static void FadeIn(Visual target) => Play(target, (Rest, 150));

    private static void Play(Visual target, (TransformOperations From, int Milliseconds) motion)
    {
        if (Reduced)
        {
            return;
        }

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

    private static void RemoveAnimations(IStyle style)
    {
        if (style is StyleInclude include)
        {
            RemoveAnimations(include.Loaded);
            return;
        }

        if (style is StyleBase rule)
        {
            rule.Animations.Clear();
            for (var index = rule.Setters.Count - 1; index >= 0; index--)
            {
                if (rule.Setters[index] is Setter setter && setter.Property == Animatable.TransitionsProperty)
                {
                    rule.Setters.RemoveAt(index);
                }
            }
        }

        for (var index = 0; index < style.Children.Count; index++)
        {
            RemoveAnimations(style.Children[index]);
        }
    }
}
