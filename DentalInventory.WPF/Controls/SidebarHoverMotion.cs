using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DentalInventory.WPF.Controls;

/// <summary>
/// The sidebar's single hover-motion policy. Each control keeps its own stable
/// transforms; mode, label, and selection layout remain the owner's concern.
/// </summary>
internal sealed class SidebarHoverMotion
{
    internal const double HoverScale = 1.04;
    internal const double IconOffset = 3;
    internal const int CloseMilliseconds = 300;
    internal static readonly TimeSpan SpringTime = TimeSpan.FromMilliseconds(550);
    private static readonly ConditionalWeakTable<FrameworkElement, SidebarHoverMotion> Motions = new();

    private readonly FrameworkElement _label;
    private readonly Func<bool> _animated;
    private readonly Func<bool> _canPop;
    private readonly Action _refresh;
    private readonly Action? _onPop;
    private readonly ScaleTransform _scale = new();
    private readonly TranslateTransform _shift = new();

    internal bool IsHovered { get; private set; }
    internal bool IsPopped => IsHovered && _canPop();

    private SidebarHoverMotion(FrameworkElement surface, FrameworkElement icon, FrameworkElement label,
        Func<bool> animated, Func<bool> canPop, Action refresh, Action? onPop, bool listenToMouse)
    {
        _label = label;
        _animated = animated;
        _canPop = canPop;
        _refresh = refresh;
        _onPop = onPop;
        surface.RenderTransformOrigin = new Point(.5, .5);
        surface.RenderTransform = _scale;
        icon.RenderTransform = _shift;

        if (listenToMouse)
        {
            surface.MouseEnter += (_, _) => SetHovered(true);
            surface.MouseLeave += (_, _) => SetHovered(false);
        }
        // A collapsed/disabled surface can disappear before receiving MouseLeave.
        // Clear transient clocks without touching an unloading visual tree.
        surface.IsVisibleChanged += (_, _) => { if (!surface.IsVisible) Reset(); };
        surface.IsEnabledChanged += (_, _) => { if (!surface.IsEnabled) Reset(); };
        surface.Unloaded += (_, _) => Reset();
    }

    internal static SidebarHoverMotion Attach(FrameworkElement surface, FrameworkElement icon, FrameworkElement label,
        Func<bool> animated, Func<bool> canPop, Action refresh, Action? onPop = null, bool listenToMouse = true)
        => Motions.GetValue(surface, _ => new SidebarHoverMotion(surface, icon, label,
            animated, canPop, refresh, onPop, listenToMouse));

    internal static SidebarHoverMotion? For(FrameworkElement surface)
        => Motions.TryGetValue(surface, out var motion) ? motion : null;

    internal void SetHovered(bool over)
    {
        if (over == IsHovered) return;
        IsHovered = over;
        var animated = _animated();
        var scale = over ? HoverScale : 1;
        AnimateDouble(_scale, ScaleTransform.ScaleXProperty, scale, 140, animated);
        AnimateDouble(_scale, ScaleTransform.ScaleYProperty, scale, 140, animated);
        AnimateDouble(_shift, TranslateTransform.XProperty, over ? IconOffset : 0, 180, animated);
        _label.BeginAnimation(UIElement.OpacityProperty, null);
        _label.Opacity = 1;
        _refresh();

        if (!over || !IsPopped || !animated) return;
        Bounce(_scale, HoverScale, 1.22, false);
        _onPop?.Invoke();
        _label.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(CloseMilliseconds))
            { FillBehavior = FillBehavior.Stop });
    }

    internal void Reset()
    {
        IsHovered = false;
        AnimateDouble(_scale, ScaleTransform.ScaleXProperty, 1, 0, false);
        AnimateDouble(_scale, ScaleTransform.ScaleYProperty, 1, 0, false);
        AnimateDouble(_shift, TranslateTransform.XProperty, 0, 0, false);
        _label.BeginAnimation(UIElement.OpacityProperty, null);
        _label.Opacity = 1;
    }

    // Same timing as the accepted navigation tile, including its gentle close.
    internal static void AnimateMargin(FrameworkElement element, Thickness margin, bool popped, bool animated)
    {
        if (animated && Equals(element.GetAnimationBaseValue(FrameworkElement.MarginProperty), margin)) return;
        var from = element.Margin;
        element.BeginAnimation(FrameworkElement.MarginProperty, null);
        element.Margin = margin;
        if (animated && from != margin)
            element.BeginAnimation(FrameworkElement.MarginProperty, new ThicknessAnimation(from, margin,
                popped ? SpringTime : TimeSpan.FromMilliseconds(CloseMilliseconds))
            {
                EasingFunction = popped ? new SpringCurve { EasingMode = EasingMode.EaseIn }
                    : new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
    }

    internal static void AnimateDouble(IAnimatable target, DependencyProperty property, double value,
        int milliseconds, bool animated, bool spring = false)
    {
        var element = (DependencyObject)target;
        var from = (double)element.GetValue(property);
        target.BeginAnimation(property, null);
        element.SetValue(property, value);
        if (animated && milliseconds > 0 && double.IsFinite(from) && from != value)
            target.BeginAnimation(property, new DoubleAnimation(from, value,
                spring ? SpringTime : TimeSpan.FromMilliseconds(milliseconds))
            {
                EasingFunction = spring ? new SpringCurve { EasingMode = EasingMode.EaseIn }
                    : new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
    }

    // Preserve the accepted selection/hover spring: cubic-bezier(.34,1.45,.5,1).
    internal sealed class SpringCurve : EasingFunctionBase
    {
        protected override double EaseInCore(double time)
        {
            static double Curve(double t, double a, double b) => 3 * (1-t) * (1-t) * t * a + 3 * (1-t) * t * t * b + t*t*t;
            double low = 0, high = 1;
            for (int i = 0; i < 24; i++)
            {
                double mid = (low + high) / 2;
                if (Curve(mid, .34, .5) < time) low = mid; else high = mid;
            }
            return Curve(low, 1.45, 1);
        }

        protected override Freezable CreateInstanceCore() => new SpringCurve();
    }

    internal static void Bounce(ScaleTransform scale, double rest, double peak, bool moving)
    {
        void Run(DependencyProperty property, double first, double second)
        {
            var frames = new DoubleAnimationUsingKeyFrames { Duration = SpringTime, FillBehavior = FillBehavior.Stop };
            var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
            foreach (var (value, at) in new[] { (first, .35), (second, .7), (rest, 1d) })
                frames.KeyFrames.Add(new EasingDoubleKeyFrame(value, KeyTime.FromPercent(at), ease));
            scale.SetValue(property, rest);
            scale.BeginAnimation(property, frames);
        }
        Run(ScaleTransform.ScaleYProperty, peak, moving ? .9 : .92);
        Run(ScaleTransform.ScaleXProperty, moving ? .9 : .92, moving ? 1.04 : 1.06);
    }

    // Deterministic Windows smoke-test seam (also verifies reduced motion).
    internal bool MatchesImmediateState(bool hovered) =>
        IsHovered == hovered && _scale.ScaleX == (hovered ? HoverScale : 1) &&
        _scale.ScaleY == (hovered ? HoverScale : 1) &&
        _shift.X == (hovered ? IconOffset : 0) && !_scale.HasAnimatedProperties &&
        !_shift.HasAnimatedProperties && _label.Opacity == 1;
}
