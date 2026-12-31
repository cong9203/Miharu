using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Solid opaque bottom-right toast notification presenter with zero live blur,
/// 120Hz <c>RequestAnimationFrame</c>-synchronized fade/slide motion, and zero focus stealing.
/// </summary>
public partial class ToastHost : UserControl
{
    private static readonly TransformOperations HiddenTransform =
        TransformOperations.Parse("translateY(12px)");
    private static readonly TransformOperations VisibleTransform =
        TransformOperations.Parse("translateY(0px)");

    private AppToastService? _subscribedService;
    private int _animationGeneration;

    public ToastHost()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_subscribedService is not null)
        {
            _subscribedService.PropertyChanged -= OnServicePropertyChanged;
            _subscribedService = null;
        }

        if (DataContext is AppToastService service)
        {
            _subscribedService = service;
            _subscribedService.PropertyChanged += OnServicePropertyChanged;
            ApplyVisibility(service.IsVisible);
        }
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _animationGeneration++;
        if (_subscribedService is not null)
        {
            _subscribedService.SetPointerHovered(false);
        }
    }

    private void OnServicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppToastService.IsVisible) && _subscribedService is not null)
        {
            ApplyVisibility(_subscribedService.IsVisible);
        }
    }

    private void ApplyVisibility(bool isVisible)
    {
        if (PART_ToastCard is null)
        {
            return;
        }

        int generation = ++_animationGeneration;

        if (isVisible)
        {
            if (PART_ToastCard.IsVisible && PART_ToastCard.Opacity >= 0.99)
            {
                return;
            }

            PART_ToastCard.RenderTransform = HiddenTransform;
            PART_ToastCard.Opacity = 0;
            PART_ToastCard.IsVisible = true;

            TopLevel? topLevel = TopLevel.GetTopLevel(this);
            void StartOpen()
            {
                if (generation != _animationGeneration || PART_ToastCard is null)
                {
                    return;
                }

                PART_ToastCard.Opacity = 1;
                PART_ToastCard.RenderTransform = VisibleTransform;

                // Clear transform after transition completes so static text stays pixel-crisp.
                DispatcherTimer.RunOnce(() =>
                {
                    if (generation == _animationGeneration && PART_ToastCard is not null && PART_ToastCard.IsVisible)
                    {
                        PART_ToastCard.RenderTransform = null;
                    }
                }, TimeSpan.FromMilliseconds(185));
            }

            if (topLevel is not null)
            {
                topLevel.RequestAnimationFrame(_ => StartOpen());
            }
            else
            {
                Dispatcher.UIThread.Post(StartOpen, DispatcherPriority.Render);
            }
        }
        else
        {
            if (!PART_ToastCard.IsVisible)
            {
                return;
            }

            PART_ToastCard.RenderTransform = HiddenTransform;
            PART_ToastCard.Opacity = 0;

            DispatcherTimer.RunOnce(() =>
            {
                if (generation == _animationGeneration && PART_ToastCard is not null)
                {
                    PART_ToastCard.IsVisible = false;
                    PART_ToastCard.RenderTransform = null;
                }
            }, TimeSpan.FromMilliseconds(165));
        }
    }

    private void OnToastPointerEntered(object? sender, PointerEventArgs e) =>
        _subscribedService?.SetPointerHovered(true);

    private void OnToastPointerExited(object? sender, PointerEventArgs e) =>
        _subscribedService?.SetPointerHovered(false);
}
