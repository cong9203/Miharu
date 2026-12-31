using System.Diagnostics;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Universal Zero-Theme expanding Rescan / Refresh pill button:
/// compact <c>36×36</c> circular icon in idle state, smoothly expanding horizontally with explicit
/// numeric width interpolation into a pill showing <see cref="LoadingSpinner"/> + status label
/// while active, holding <c>Check</c> + <c>Completed</c> (or <c>WarningCircle</c> + <c>Failed</c>)
/// briefly when visible, then smoothly collapsing back to <c>36×36</c>.
/// </summary>
[PseudoClasses(":refreshing", ":completed", ":failed")]
[TemplatePart("PART_Button", typeof(Button))]
[TemplatePart("PART_PillBorder", typeof(Border))]
[TemplatePart("PART_IdleContent", typeof(Control))]
[TemplatePart("PART_ActiveContent", typeof(Control))]
[TemplatePart("PART_CompletedContent", typeof(Control))]
[TemplatePart("PART_FailedContent", typeof(Control))]
public partial class ExpandingRefreshButton : TemplatedControl
{
    private const double IdlePillWidth = 36.0;
    private const double ExpandedHorizontalPadding = 28.0; // 14px left + 14px right
    private static readonly TimeSpan MinActiveDisplayDuration = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan HoldDuration = TimeSpan.FromMilliseconds(1600);

    private enum VisualPhase
    {
        Idle,
        Active,
        Completed,
        Failed
    }

    private Button? _button;
    private Border? _pillBorder;
    private Control? _idleContent;
    private Control? _activeContent;
    private Control? _completedContent;
    private Control? _failedContent;

    private ICommand? _subscribedCommand;
    private DispatcherTimer? _phaseTimer;
    private VisualPhase _phase = VisualPhase.Idle;
    private long _activeStartTimestamp;
    private int _stateGeneration;
    private bool _hasSeenActiveTransition;

    /// <summary>
    /// Gets or sets the command invoked when the user clicks the button.
    /// </summary>
    [GeneratedStyledProperty]
    public partial ICommand? Command { get; set; }

    /// <summary>
    /// Gets or sets the optional parameter passed to <see cref="Command"/>.
    /// </summary>
    [GeneratedStyledProperty]
    public partial object? CommandParameter { get; set; }

    /// <summary>
    /// Gets or sets whether the scan/refresh operation is currently running.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = false)]
    public partial bool IsRefreshing { get; set; }

    /// <summary>
    /// Gets or sets whether the most recent operation ended in an error state.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = false)]
    public partial bool HasError { get; set; }

    /// <summary>
    /// Gets or sets the icon rendered in the idle <c>36×36</c> circular state.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = MiharuIconKind.ArrowsClockwise)]
    public partial MiharuIconKind IdleIcon { get; set; }

    /// <summary>
    /// Gets or sets the tooltip shown when idle.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = "Refresh")]
    public partial string IdleToolTip { get; set; }

    /// <summary>
    /// Gets or sets the concise status label displayed while actively refreshing/scanning.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = "Refreshing...")]
    public partial string ActiveText { get; set; }

    /// <summary>
    /// Gets or sets the concise label displayed briefly upon completion.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = "Completed")]
    public partial string CompletedText { get; set; }

    /// <summary>
    /// Gets or sets the concise label displayed briefly upon failure.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = "Failed")]
    public partial string FailedText { get; set; }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (_button is not null)
        {
            _button.Click -= OnButtonClick;
        }

        base.OnApplyTemplate(e);

        _button = e.NameScope.Find<Button>("PART_Button");
        _pillBorder = e.NameScope.Find<Border>("PART_PillBorder");
        _idleContent = e.NameScope.Find<Control>("PART_IdleContent");
        _activeContent = e.NameScope.Find<Control>("PART_ActiveContent");
        _completedContent = e.NameScope.Find<Control>("PART_CompletedContent");
        _failedContent = e.NameScope.Find<Control>("PART_FailedContent");

        if (_button is not null)
        {
            _button.Click += OnButtonClick;
        }

        UpdateCommandSubscription(Command);
        UpdateButtonEnabled();

        if (IsRefreshing)
        {
            EnterActivePhase();
        }
        else
        {
            SnapToIdle();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        StopAndResetTimer();
        UpdateCommandSubscription(null);
        SnapToIdle();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateCommandSubscription(Command);
        UpdateButtonEnabled();

        if (IsRefreshing)
        {
            EnterActivePhase();
        }
        else
        {
            SnapToIdle();
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == CommandProperty || change.Property == CommandParameterProperty)
        {
            if (change.Property == CommandProperty)
            {
                UpdateCommandSubscription(change.GetNewValue<ICommand?>());
            }

            UpdateButtonEnabled();
        }
        else if (change.Property == IsVisibleProperty)
        {
            if (!IsVisible)
            {
                StopAndResetTimer();
                SnapToIdle();
            }
            else if (IsRefreshing)
            {
                EnterActivePhase();
            }
        }
        else if (change.Property == IsRefreshingProperty)
        {
            bool refreshing = change.GetNewValue<bool>();
            if (refreshing)
            {
                _hasSeenActiveTransition = true;
                EnterActivePhase();
            }
            else if (_hasSeenActiveTransition)
            {
                _hasSeenActiveTransition = false;
                HandleRefreshFinished();
            }
        }
        else if (change.Property == ActiveTextProperty ||
                 change.Property == CompletedTextProperty ||
                 change.Property == FailedTextProperty)
        {
            if (_phase != VisualPhase.Idle)
            {
                ApplyPhaseVisuals(_phase);
            }
        }
    }

    private void UpdateCommandSubscription(ICommand? nextCommand)
    {
        if (ReferenceEquals(_subscribedCommand, nextCommand))
        {
            return;
        }

        if (_subscribedCommand is not null)
        {
            _subscribedCommand.CanExecuteChanged -= OnCommandCanExecuteChanged;
        }

        _subscribedCommand = nextCommand;

        if (_subscribedCommand is not null)
        {
            _subscribedCommand.CanExecuteChanged += OnCommandCanExecuteChanged;
        }
    }

    private void OnCommandCanExecuteChanged(object? sender, EventArgs e) => UpdateButtonEnabled();

    private void UpdateButtonEnabled()
    {
        if (_button is null)
        {
            return;
        }

        bool canExecute = Command is null || Command.CanExecute(CommandParameter);
        _button.IsEnabled = IsEnabled && (canExecute || _phase == VisualPhase.Active);
    }

    private void OnButtonClick(object? sender, RoutedEventArgs e)
    {
        if (_phase == VisualPhase.Active || IsRefreshing)
        {
            return;
        }

        // Cancel any pending Completed/Failed hold timer immediately on rapid re-click.
        if (_phase is VisualPhase.Completed or VisualPhase.Failed)
        {
            StopAndResetTimer();
            _phase = VisualPhase.Idle;
            ApplyPhaseVisuals(VisualPhase.Idle);
        }

        if (Command is { } command && command.CanExecute(CommandParameter))
        {
            command.Execute(CommandParameter);
        }
    }

    private void EnterActivePhase()
    {
        StopAndResetTimer();
        _phase = VisualPhase.Active;
        _activeStartTimestamp = Stopwatch.GetTimestamp();
        ApplyPhaseVisuals(VisualPhase.Active);
        UpdateButtonEnabled();
    }

    private void HandleRefreshFinished()
    {
        StopAndResetTimer();

        if (!IsEffectivelyVisible || _pillBorder is null)
        {
            SnapToIdle();
            return;
        }

        double elapsedMs = _activeStartTimestamp != 0
            ? Stopwatch.GetElapsedTime(_activeStartTimestamp).TotalMilliseconds
            : MinActiveDisplayDuration.TotalMilliseconds;

        double remainingMs = MinActiveDisplayDuration.TotalMilliseconds - elapsedMs;
        int generation = _stateGeneration;

        if (remainingMs > 16.0)
        {
            ScheduleTimer(generation, TimeSpan.FromMilliseconds(remainingMs), () =>
            {
                if (_stateGeneration != generation || IsRefreshing || !IsEffectivelyVisible)
                {
                    return;
                }

                TransitionToResultAndHold(generation);
            });
            return;
        }

        TransitionToResultAndHold(generation);
    }

    private void TransitionToResultAndHold(int generation)
    {
        VisualPhase resultPhase = HasError ? VisualPhase.Failed : VisualPhase.Completed;
        _phase = resultPhase;
        ApplyPhaseVisuals(resultPhase);
        UpdateButtonEnabled();

        ScheduleTimer(generation, HoldDuration, () =>
        {
            if (_stateGeneration != generation || IsRefreshing)
            {
                return;
            }

            _phase = VisualPhase.Idle;
            ApplyPhaseVisuals(VisualPhase.Idle);
            UpdateButtonEnabled();
        });
    }

    private void SnapToIdle()
    {
        _hasSeenActiveTransition = false;
        _activeStartTimestamp = 0;
        _phase = VisualPhase.Idle;

        SetContentVisible(_idleContent, true);
        SetContentVisible(_activeContent, false);
        SetContentVisible(_completedContent, false);
        SetContentVisible(_failedContent, false);

        PseudoClasses.Set(":refreshing", false);
        PseudoClasses.Set(":completed", false);
        PseudoClasses.Set(":failed", false);

        if (_pillBorder is not null)
        {
            _pillBorder.Width = IdlePillWidth;
        }

        UpdateButtonEnabled();
        ToolTip.SetTip(this, IdleToolTip);
    }

    private void ApplyPhaseVisuals(VisualPhase phase)
    {
        SetContentVisible(_idleContent, phase == VisualPhase.Idle);
        SetContentVisible(_activeContent, phase == VisualPhase.Active);
        SetContentVisible(_completedContent, phase == VisualPhase.Completed);
        SetContentVisible(_failedContent, phase == VisualPhase.Failed);

        PseudoClasses.Set(":refreshing", phase == VisualPhase.Active);
        PseudoClasses.Set(":completed", phase == VisualPhase.Completed);
        PseudoClasses.Set(":failed", phase == VisualPhase.Failed);

        if (_pillBorder is null)
        {
            return;
        }

        double targetWidth = phase switch
        {
            VisualPhase.Active => MeasureExpandedWidth(_activeContent),
            VisualPhase.Completed => MeasureExpandedWidth(_completedContent),
            VisualPhase.Failed => MeasureExpandedWidth(_failedContent),
            _ => IdlePillWidth
        };

        _pillBorder.Width = targetWidth;

        string tip = phase switch
        {
            VisualPhase.Active => ActiveText,
            VisualPhase.Completed => CompletedText,
            VisualPhase.Failed => FailedText,
            _ => IdleToolTip
        };
        ToolTip.SetTip(this, tip);
    }

    private static double MeasureExpandedWidth(Control? content)
    {
        if (content is null)
        {
            return IdlePillWidth;
        }

        content.Measure(Size.Infinity);
        double desired = Math.Ceiling(content.DesiredSize.Width + ExpandedHorizontalPadding);
        return Math.Max(IdlePillWidth, desired);
    }

    private static void SetContentVisible(Control? control, bool visible)
    {
        if (control is not null)
        {
            control.IsVisible = visible;
        }
    }

    private void ScheduleTimer(int generation, TimeSpan interval, Action callback)
    {
        _phaseTimer?.Stop();
        _phaseTimer = new DispatcherTimer
        {
            Interval = interval
        };
        _phaseTimer.Tick += (_, _) =>
        {
            _phaseTimer?.Stop();
            if (_stateGeneration == generation)
            {
                callback();
            }
        };
        _phaseTimer.Start();
    }

    private void StopAndResetTimer()
    {
        _stateGeneration++;
        if (_phaseTimer is not null)
        {
            _phaseTimer.Stop();
            _phaseTimer = null;
        }
    }
}
