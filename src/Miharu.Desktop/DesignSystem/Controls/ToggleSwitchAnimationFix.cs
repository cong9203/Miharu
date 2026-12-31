using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Fixes Avalonia 12.2.2's hidden-tab <see cref="ToggleSwitch"/> transition lifecycle bug where
/// pre-warmed tabs mounted with <c>IsVisible="False"</c> fire <c>OnLoaded</c> before
/// <c>OnApplyTemplate</c>, leaving <c>PART_MovingKnobs.Transitions</c> permanently <c>null</c>.
/// Also assigns a fresh per-instance <see cref="Transitions"/> collection to avoid sharing mutable
/// transition instances across controls in a <c>ControlTheme</c>.
/// </summary>
public static class ToggleSwitchAnimationFix
{
    private static readonly TimeSpan SlideDuration = TimeSpan.FromMilliseconds(200);
    private static readonly CubicEaseOut SlideEasing = new();

    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ToggleSwitch, bool>(
            "IsEnabled",
            typeof(ToggleSwitchAnimationFix),
            defaultValue: false);

    static ToggleSwitchAnimationFix()
    {
        IsEnabledProperty.Changed.AddClassHandler<ToggleSwitch>(OnIsEnabledChanged);
    }

    public static bool GetIsEnabled(ToggleSwitch element) => element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(ToggleSwitch element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(ToggleSwitch toggleSwitch, AvaloniaPropertyChangedEventArgs e)
    {
        toggleSwitch.TemplateApplied -= OnTemplateApplied;
        if (e.NewValue is true)
        {
            toggleSwitch.TemplateApplied += OnTemplateApplied;
        }
    }

    private static void OnTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        if (sender is not ToggleSwitch toggleSwitch)
        {
            return;
        }

        Grid? movingKnobs = e.NameScope.Find<Grid>("PART_MovingKnobs");
        if (movingKnobs is null)
        {
            return;
        }

        // Wait one Loaded tick so the initial Canvas.Left position snaps cleanly without a false
        // OFF -> ON slide when revealing a tab containing already-checked switches.
        Dispatcher.UIThread.Post(() =>
        {
            if (!GetIsEnabled(toggleSwitch) || !toggleSwitch.IsAttachedToVisualTree())
            {
                return;
            }

            Transitions knobTransitions = CreateKnobTransitions();
            toggleSwitch.KnobTransitions = knobTransitions;
            movingKnobs.Transitions = CreateKnobTransitions();
        }, DispatcherPriority.Loaded);
    }

    private static Transitions CreateKnobTransitions() =>
    [
        new DoubleTransition
        {
            Property = Canvas.LeftProperty,
            Duration = SlideDuration,
            Easing = SlideEasing
        }
    ];
}
