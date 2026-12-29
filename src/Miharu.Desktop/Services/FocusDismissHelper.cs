using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Miharu.Desktop.Services;

/// <summary>
/// Dismisses stuck accent focus rings on <see cref="TextBox"/> and <see cref="ComboBox"/> controls
/// when the user clicks outside on empty background space or light-dismisses an open dropdown,
/// without interfering with button clicks, text selection, scrollbar drags, or keyboard Tab navigation.
/// </summary>
public static class FocusDismissHelper
{
    private static int s_comboBoxHookRegistered;

    public static void Attach(Interactive root)
    {
        ArgumentNullException.ThrowIfNull(root);
        EnsureComboBoxDropDownHook();
        root.AddHandler(InputElement.PointerPressedEvent, OnPreviewPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    public static void Detach(Interactive root)
    {
        ArgumentNullException.ThrowIfNull(root);
        root.RemoveHandler(InputElement.PointerPressedEvent, OnPreviewPointerPressed);
    }

    private static void EnsureComboBoxDropDownHook()
    {
        if (Interlocked.Exchange(ref s_comboBoxHookRegistered, 1) != 0)
        {
            return;
        }

        // When a ComboBox dropdown closes (e.g., via outside-click light-dismiss where the popup
        // consumes the first pointer press before the Window tunnel sees it, or after picking an item
        // with the pointer), clear pointer-initiated focus immediately so the accent ring never sticks.
        ComboBox.IsDropDownOpenProperty.Changed.AddClassHandler<ComboBox>(OnComboBoxDropDownOpenChanged);
    }

    private static void OnComboBoxDropDownOpenChanged(ComboBox comboBox, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.OldValue is not true || e.NewValue is not false)
        {
            return;
        }

        if (comboBox.Classes.Contains(":focus-visible"))
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (comboBox.IsFocused && !comboBox.IsDropDownOpen && !comboBox.Classes.Contains(":focus-visible"))
            {
                TopLevel.GetTopLevel(comboBox)?.FocusManager?.Focus(null);
            }
        }, DispatcherPriority.Input);
    }

    private static void OnPreviewPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Visual root)
        {
            return;
        }

        IFocusManager? focusManager = TopLevel.GetTopLevel(root)?.FocusManager;
        if (focusManager is null)
        {
            return;
        }

        IInputElement? focusedElement = focusManager.GetFocusedElement();
        Control? focusedInput = FindOwningInputControl(focusedElement as Visual);
        if (focusedInput is null)
        {
            return;
        }

        Visual? hitVisual = e.Source as Visual;
        if (IsInsideControl(hitVisual, focusedInput))
        {
            return;
        }

        if (IsInsideOpenPopupOrMenu(hitVisual))
        {
            return;
        }

        // Let Avalonia transfer focus cleanly when clicking directly into another TextBox or ComboBox.
        if (FindOwningInputControl(hitVisual) is not null)
        {
            return;
        }

        focusManager.Focus(null);
    }

    private static Control? FindOwningInputControl(Visual? visual)
    {
        Visual? current = visual;
        while (current is not null)
        {
            if (current is TextBox textBox)
            {
                return textBox;
            }

            if (current is ComboBox comboBox)
            {
                return comboBox;
            }

            current = current.GetVisualParent();
        }

        return null;
    }

    private static bool IsInsideControl(Visual? hitVisual, Visual target)
    {
        Visual? current = hitVisual;
        while (current is not null)
        {
            if (ReferenceEquals(current, target))
            {
                return true;
            }

            current = current.GetVisualParent();
        }

        return false;
    }

    private static bool IsInsideOpenPopupOrMenu(Visual? hitVisual)
    {
        Visual? current = hitVisual;
        while (current is not null)
        {
            if (current is PopupRoot or OverlayPopupHost or ContextMenu or MenuItem or ComboBoxItem)
            {
                return true;
            }

            current = current.GetVisualParent();
        }

        return false;
    }
}
