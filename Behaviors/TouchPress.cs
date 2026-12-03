using System.Windows;

namespace StreamDak.Behaviors;

/// <summary>
/// État « appuyé » posé par le deck sur le bouton sous le doigt. Le deck traite le toucher lui-même (ADR 0013) : WPF ne voit jamais d'appui,
/// donc <c>IsPressed</c> reste faux au doigt. Les styles des touches réagissent à cette propriété comme à <c>IsPressed</c>, dès la pose du doigt.
/// </summary>
public static class TouchPress
{
    /// <summary>true tant qu'un doigt est posé sur ce bouton et peut encore l'activer.</summary>
    public static readonly DependencyProperty IsPressedProperty =
        DependencyProperty.RegisterAttached("IsPressed", typeof(bool), typeof(TouchPress), new PropertyMetadata(false));

    /// <summary>Lit <see cref="IsPressedProperty"/>.</summary>
    public static bool GetIsPressed(DependencyObject d) => (bool)d.GetValue(IsPressedProperty);
    /// <summary>Écrit <see cref="IsPressedProperty"/>.</summary>
    public static void SetIsPressed(DependencyObject d, bool value) => d.SetValue(IsPressedProperty, value);
}
