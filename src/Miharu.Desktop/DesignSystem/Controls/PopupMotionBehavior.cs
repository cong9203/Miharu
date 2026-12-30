using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Native AOT-safe attached behavior adding a crisp 120Hz open animation
/// (pure <c>Opacity</c> + subtle <c>translateY(-4px → 0px)</c>, <c>150ms CubicEaseOut</c>)
/// to any <see cref="Popup"/> or <see cref="ContextMenu"/> surface with zero Frame-0 flash
/// and zero allocations per open.
/// </summary>
public static class PopupMotionBehavior
{
    private static readonly TimeSpan OpenDuration = TimeSpan.FromMilliseconds(150);

    private static readonly TransformOperations StartTransform = TransformOperations.Parse("translateY(-4px)");
    private static readonly TransformOperations EndTransform = TransformOperations.Parse("translateY(0px)");

    private static readonly Transitions OpenTransitions =
    [
        new DoubleTransition
        {
            Property = Visual.OpacityProperty,
            Duration = OpenDuration,
            Easing = new CubicEaseOut()
        },
        new TransformOperationsTransition
        {
            Property = Visual.RenderTransformProperty,
            Duration = OpenDuration,
            Easing = new CubicEaseOut()
        }
    ];

    private static readonly ConditionalWeakTable<Control, MotionState> States = new();

    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>(
            "IsEnabled",
            typeof(PopupMotionBehavior),
            defaultValue: false);

    static PopupMotionBehavior()
    {
        IsEnabledProperty.Changed.AddClassHandler<Control>(OnIsEnabledChanged);
    }

    public static bool GetIsEnabled(Control control) => control.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(Control control, bool value) => control.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(Control control, AvaloniaPropertyChangedEventArgs e)
    {
        bool enabled = e.GetNewValue<bool>();
        if (enabled)
        {
            control.AttachedToVisualTree += OnAttachedToVisualTree;
            control.DetachedFromVisualTree += OnDetachedFromVisualTree;

            if (control.IsAttachedToVisualTree())
            {
                PlayOpenAnimation(control);
            }
            else
            {
                ResetToHiddenState(control);
            }
        }
        else
        {
            control.AttachedToVisualTree -= OnAttachedToVisualTree;
            control.DetachedFromVisualTree -= OnDetachedFromVisualTree;

            if (States.TryGetValue(control, out MotionState? state))
            {
                state.Generation++;
            }

            control.Transitions = null;
            control.Opacity = 1.0;
            control.RenderTransform = EndTransform;
        }
    }

    private static void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Control control)
        {
            PlayOpenAnimation(control);
        }
    }

    private static void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Control control)
        {
            if (States.TryGetValue(control, out MotionState? state))
            {
                state.Generation++;
            }

            ResetToHiddenState(control);
        }
    }

    private static void ResetToHiddenState(Control control)
    {
        control.Transitions = null;
        control.Opacity = 0.0;
        control.RenderTransform = StartTransform;
    }

    private static void PlayOpenAnimation(Control control)
    {
        MotionState state = States.GetOrCreateValue(control);
        int generation = ++state.Generation;

        // Guarantee Frame 0 starts completely invisible with no transition active.
        ResetToHiddenState(control);

        TopLevel? topLevel = TopLevel.GetTopLevel(control);
        if (topLevel is not null)
        {
            topLevel.RequestAnimationFrame(_ => StartTransition(control, state, generation));
        }
        else
        {
            Dispatcher.UIThread.Post(() => StartTransition(control, state, generation), DispatcherPriority.Render);
        }
    }

    private static void StartTransition(Control control, MotionState state, int generation)
    {
        if (state.Generation != generation || !control.IsAttachedToVisualTree())
        {
            return;
        }

        control.Transitions = OpenTransitions;
        control.Opacity = 1.0;
        control.RenderTransform = EndTransform;
    }

    private sealed class MotionState
    {
        public int Generation;
    }
}
