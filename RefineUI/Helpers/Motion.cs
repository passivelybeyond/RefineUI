using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace RefineUI.Helpers;

/// <summary>
/// Lightweight, Fluent-inspired WPF motion helpers (opacity + transform only,
/// respects Windows' ClientAreaAnimation accessibility setting).
/// </summary>
public static class Motion
{
    private static readonly CubicEase EaseOutCubic = new() { EasingMode = EasingMode.EaseOut };
    private static readonly QuinticEase EaseOutQuint = new() { EasingMode = EasingMode.EaseOut };

    public static readonly DependencyProperty RevealOnVisibleProperty =
        DependencyProperty.RegisterAttached(
            "RevealOnVisible",
            typeof(bool),
            typeof(Motion),
            new PropertyMetadata(false, OnRevealOnVisibleChanged));

    public static readonly DependencyProperty SlideDistanceProperty =
        DependencyProperty.RegisterAttached(
            "SlideDistance",
            typeof(double),
            typeof(Motion),
            new PropertyMetadata(10.0));

    public static readonly DependencyProperty EntranceOnLoadedProperty =
        DependencyProperty.RegisterAttached(
            "EntranceOnLoaded",
            typeof(bool),
            typeof(Motion),
            new PropertyMetadata(false, OnEntranceOnLoadedChanged));

    public static bool GetRevealOnVisible(DependencyObject obj) => (bool)obj.GetValue(RevealOnVisibleProperty);
    public static void SetRevealOnVisible(DependencyObject obj, bool value) => obj.SetValue(RevealOnVisibleProperty, value);

    public static double GetSlideDistance(DependencyObject obj) => (double)obj.GetValue(SlideDistanceProperty);
    public static void SetSlideDistance(DependencyObject obj, double value) => obj.SetValue(SlideDistanceProperty, value);

    public static bool GetEntranceOnLoaded(DependencyObject obj) => (bool)obj.GetValue(EntranceOnLoadedProperty);
    public static void SetEntranceOnLoaded(DependencyObject obj, bool value) => obj.SetValue(EntranceOnLoadedProperty, value);

    private static void OnRevealOnVisibleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;

        fe.IsVisibleChanged -= HandleIsVisibleChanged;
        if (e.NewValue is true)
        {
            EnsureTranslateTransform(fe);
            fe.IsVisibleChanged += HandleIsVisibleChanged;
        }
    }

    private static void OnEntranceOnLoadedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;

        fe.Loaded -= HandleEntranceLoaded;
        if (e.NewValue is true)
        {
            fe.RenderTransformOrigin = new Point(0.5, 0.5);
            fe.RenderTransform = new ScaleTransform(0.975, 0.975);
            fe.Opacity = 0;
            fe.Loaded += HandleEntranceLoaded;
        }
    }

    private static void HandleEntranceLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        fe.Loaded -= HandleEntranceLoaded;

        if (!SystemParameters.ClientAreaAnimation)
        {
            fe.Opacity = 1;
            fe.RenderTransform = new ScaleTransform(1, 1);
            return;
        }

        if (fe.RenderTransform is not ScaleTransform st)
        {
            st = new ScaleTransform(0.975, 0.975);
            fe.RenderTransform = st;
        }

        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = EaseOutCubic
        };
        var scaleX = new DoubleAnimation(0.975, 1, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = EaseOutQuint
        };
        var scaleY = new DoubleAnimation(0.975, 1, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = EaseOutQuint
        };

        fe.BeginAnimation(UIElement.OpacityProperty, fade);
        st.BeginAnimation(ScaleTransform.ScaleXProperty, scaleX);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, scaleY);
    }

    private static void HandleIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not FrameworkElement fe || e.NewValue is not true) return;

        if (!SystemParameters.ClientAreaAnimation)
        {
            fe.Opacity = 1;
            var idle = EnsureTranslateTransform(fe);
            idle.Y = 0;
            return;
        }

        var distance = GetSlideDistance(fe);
        var translate = EnsureTranslateTransform(fe);

        fe.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190))
        {
            EasingFunction = EaseOutCubic
        });

        translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(distance, 0, TimeSpan.FromMilliseconds(230))
        {
            EasingFunction = EaseOutQuint
        });
    }

    private static TranslateTransform EnsureTranslateTransform(FrameworkElement fe)
    {
        if (fe.RenderTransform is TranslateTransform existing && !existing.IsFrozen)
            return existing;

        var tt = new TranslateTransform();
        fe.RenderTransform = tt;
        return tt;
    }
}
