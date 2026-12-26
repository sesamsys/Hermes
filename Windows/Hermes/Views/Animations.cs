using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media.Animation;

namespace Hermes.Views;

/// <summary>
/// The chat's small animations (ViewHelpers and ChatViewController+Animations on macOS): a new
/// message zooms in, a status crossfades, a poll's options grow, shrink and pop. On the
/// Composition layer where they can be (off the UI thread); a poll option's width is a layout
/// property, so that one is a storyboard.
/// </summary>
public static class Animations
{
    /// <summary>
    /// A spring like the Mac's (stiffness 300, mass 1): its undamped period, 2π/√300 seconds.
    /// The damping ratio is the Mac's damping over 2√300.
    /// </summary>
    private static readonly TimeSpan SpringPeriod = TimeSpan.FromSeconds(2 * Math.PI / Math.Sqrt(300));

    private static float DampingRatio(double macDamping) => (float)(macDamping / (2 * Math.Sqrt(300)));

    /// <summary>A new message arriving: it zooms up from half its size around its center, fading in (animateAppearance).</summary>
    public static void ZoomIn(UIElement element)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        KeepCentered(visual);
        visual.StartAnimation("Scale", Spring(compositor, 0.5f, DampingRatio(18)));
        visual.StartAnimation("Opacity", Fade(compositor, 0, 1, TimeSpan.FromSeconds(0.18), compositor.CreateCubicBezierEasingFunction(new(0, 0), new(0.58f, 1))));
    }

    /// <summary>A poll option clicked: it gives a little and springs back (PollOptionBubble's pop).</summary>
    public static void Pop(UIElement element)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        KeepCentered(visual);
        visual.StartAnimation("Scale", Spring(visual.Compositor, 0.94f, DampingRatio(12)));
    }

    /// <summary>Something that just appeared fades in (a poll's new choice).</summary>
    public static void FadeIn(UIElement element, double seconds = 0.35)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        visual.StartAnimation("Opacity", Fade(compositor, 0, 1, TimeSpan.FromSeconds(seconds), compositor.CreateCubicBezierEasingFunction(new(0, 0), new(0.58f, 1))));
    }

    /// <summary>Scales around the middle, whatever size layout gives it.</summary>
    private static void KeepCentered(Visual visual)
    {
        var center = visual.Compositor.CreateExpressionAnimation("Vector3(this.Target.Size.X / 2, this.Target.Size.Y / 2, 0)");
        visual.StartAnimation("CenterPoint", center);
    }

    private static SpringVector3NaturalMotionAnimation Spring(Compositor compositor, float from, float dampingRatio)
    {
        var spring = compositor.CreateSpringVector3Animation();
        spring.InitialValue = new Vector3(from, from, 1);
        spring.FinalValue = Vector3.One;
        spring.DampingRatio = dampingRatio;
        spring.Period = SpringPeriod;
        return spring;
    }

    private static ScalarKeyFrameAnimation Fade(Compositor compositor, float from, float to, TimeSpan duration, CompositionEasingFunction easing)
    {
        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, from);
        fade.InsertKeyFrame(1, to, easing);
        fade.Duration = duration;
        return fade;
    }

    // MARK: - Fading in and out instead of appearing (FadeVisibility)

    /// <summary>
    /// Instead of Visibility on a status caption: a change fades it in or out (0.35 s, as on
    /// macOS); two in the same place crossfade. Only changes for the same message animate: a
    /// row reused for another one (the list recycles rows) shows its state at once.
    /// </summary>
    // Object rather than Visibility, with no default value: the first value, whatever it is,
    // registers the element (IsLiveChange), so its first real change animates.
    public static readonly DependencyProperty FadeVisibilityProperty = DependencyProperty.RegisterAttached(
        "FadeVisibility", typeof(object), typeof(Animations), new PropertyMetadata(null, FadeVisibilityChanged));

    public static object? GetFadeVisibility(DependencyObject element) => element.GetValue(FadeVisibilityProperty);

    public static void SetFadeVisibility(DependencyObject element, object? value) => element.SetValue(FadeVisibilityProperty, value);

    private static readonly TimeSpan FadeDuration = TimeSpan.FromSeconds(0.35);

    /// <summary>The message an element shows, and when it got it.</summary>
    private sealed class Shown
    {
        public object? Context;
        public long Since;
    }

    private static readonly ConditionalWeakTable<FrameworkElement, Shown> Tracked = new();

    /// <summary>
    /// Whether a value changed for the message the element has been showing (animate), rather
    /// than with it (a row reused for another message, or just created: the bindings update in
    /// the same moment as the message, so within 100 ms of it).
    /// </summary>
    private static bool IsLiveChange(FrameworkElement element)
    {
        if (!Tracked.TryGetValue(element, out var shown))
        {
            shown = new Shown { Context = element.DataContext, Since = Environment.TickCount64 };
            Tracked.Add(element, shown);
            element.DataContextChanged += (_, args) =>
            {
                shown.Context = args.NewValue;
                shown.Since = Environment.TickCount64;
            };
            return false;
        }
        return element.IsLoaded && ReferenceEquals(shown.Context, element.DataContext) && Environment.TickCount64 - shown.Since > 100;
    }

    private static void FadeVisibilityChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not FrameworkElement element)
        {
            return;
        }
        var visible = args.NewValue is Visibility.Visible;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        if (!IsLiveChange(element))
        {
            visual.StopAnimation("Opacity");
            visual.Opacity = 1;
            element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        var compositor = visual.Compositor;
        if (visible)
        {
            element.Visibility = Visibility.Visible;
            visual.StartAnimation("Opacity", Fade(compositor, 0, 1, FadeDuration, compositor.CreateCubicBezierEasingFunction(new(0, 0), new(0.58f, 1))));
            return;
        }
        // Out where it was, then gone (unless it was shown again meanwhile).
        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        visual.StartAnimation("Opacity", Fade(compositor, 1, 0, FadeDuration, compositor.CreateCubicBezierEasingFunction(new(0.42f, 0), new(1, 1))));
        batch.End();
        batch.Completed += (_, _) => element.DispatcherQueue.TryEnqueue(() =>
        {
            if (GetFadeVisibility(element) is not Visibility.Visible)
            {
                element.Visibility = Visibility.Collapsed;
                visual.Opacity = 1;
            }
        });
    }

    // MARK: - A width that grows or shrinks (AnimatedWidth)

    /// <summary>
    /// Instead of Width on a poll option: a change animates to it (0.35 s, overshooting a little
    /// before it settles, as PollBubblesView's bounce); the same rule about reused rows applies.
    /// </summary>
    public static readonly DependencyProperty AnimatedWidthProperty = DependencyProperty.RegisterAttached(
        "AnimatedWidth", typeof(double), typeof(Animations), new PropertyMetadata(double.NaN, AnimatedWidthChanged));

    public static double GetAnimatedWidth(DependencyObject element) => (double)element.GetValue(AnimatedWidthProperty);

    public static void SetAnimatedWidth(DependencyObject element, double value) => element.SetValue(AnimatedWidthProperty, value);

    private static void AnimatedWidthChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not FrameworkElement element)
        {
            return;
        }
        var from = (double)args.OldValue;
        var to = (double)args.NewValue;
        // The width it settles at, under the animation (which stops there).
        element.Width = to;
        if (!IsLiveChange(element) || double.IsNaN(from) || Math.Abs(from - to) < 0.5)
        {
            return;
        }
        var grow = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = FadeDuration,
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 },
            EnableDependentAnimation = true,
            FillBehavior = FillBehavior.Stop,
        };
        Storyboard.SetTarget(grow, element);
        Storyboard.SetTargetProperty(grow, "Width");
        var storyboard = new Storyboard();
        storyboard.Children.Add(grow);
        storyboard.Begin();
    }
}
