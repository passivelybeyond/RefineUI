using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace RefineUI.Helpers;

/// <summary>
/// Crisp WPF motion helpers using opacity and TranslateTransform only
/// (no ScaleTransform blur). Respects Windows ClientAreaAnimation.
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
            new PropertyMetadata(8.0));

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
            EnsureTranslateTransform(fe);
            fe.Opacity = SystemParameters.ClientAreaAnimation ? 0.2 : 1;
            fe.Loaded += HandleEntranceLoaded;
        }
    }

    private static void HandleEntranceLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        fe.Loaded -= HandleEntranceLoaded;

        var translate = EnsureTranslateTransform(fe);
        fe.Opacity = 1;
        translate.Y = 0;

        if (!SystemParameters.ClientAreaAnimation)
            return;

        fe.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(150))
        {
            EasingFunction = EaseOutCubic,
            FillBehavior = FillBehavior.Stop
        });

        translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = EaseOutQuint,
            FillBehavior = FillBehavior.Stop
        });
    }

    private static void HandleIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not FrameworkElement fe || e.NewValue is not true) return;

        // Avoid double-animating during initial window load.
        if (!fe.IsLoaded) return;

        var translate = EnsureTranslateTransform(fe);
        fe.Opacity = 1;
        translate.Y = 0;

        if (!SystemParameters.ClientAreaAnimation)
            return;

        var distance = GetSlideDistance(fe);

        fe.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150))
        {
            EasingFunction = EaseOutCubic,
            FillBehavior = FillBehavior.Stop
        });

        translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(distance, 0, TimeSpan.FromMilliseconds(190))
        {
            EasingFunction = EaseOutQuint,
            FillBehavior = FillBehavior.Stop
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
