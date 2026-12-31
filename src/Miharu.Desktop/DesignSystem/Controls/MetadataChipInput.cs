using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Miharu.Core.Models;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Zero-Theme, Native AOT-safe inline chip input control for metadata fields (<c>Tags</c>,
/// <c>Characters</c>, <c>Author</c>, and single-value <c>Series</c>).
/// Renders selected values as compact pill chips with inline remove buttons beside a flowing
/// borderless <see cref="TextBox"/> inside a single rounded container matching Design System tokens.
/// </summary>
public sealed partial class MetadataChipInput : TemplatedControl
{
    private WrapPanel? _chipsPanel;
    private TextBox? _inputTextBox;
    private Border? _outerBorder;
    private bool _isUpdatingText;
    private bool _isUpdatingInputText;

    /// <summary>
    /// Canonical comma-separated value (multi-value mode) or single trimmed value (single-value mode).
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = "", DefaultBindingMode = Avalonia.Data.BindingMode.TwoWay)]
    public partial string? Text { get; set; }

    /// <summary>
    /// When <see langword="true"/>, multiple deduplicated chips can be entered (<c>Tags</c>, <c>Characters</c>, <c>Author</c>).
    /// When <see langword="false"/>, at most one chip is stored (<c>Series</c>); committing a new value replaces it.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = true)]
    public partial bool IsMultiValue { get; set; }

    /// <summary>
    /// Placeholder text shown when both the chip list and inline input box are empty.
    /// </summary>
    [GeneratedStyledProperty]
    public partial string? PlaceholderText { get; set; }

    static MetadataChipInput()
    {
        TextProperty.Changed.AddClassHandler<MetadataChipInput>(static (c, _) => c.OnTextPropertyChanged());
        IsMultiValueProperty.Changed.AddClassHandler<MetadataChipInput>(static (c, _) => c.RebuildChips());
        PlaceholderTextProperty.Changed.AddClassHandler<MetadataChipInput>(static (c, _) => c.UpdatePlaceholder());
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        DetachTemplateHandlers();
        base.OnApplyTemplate(e);

        _outerBorder = e.NameScope.Find<Border>("PART_Border");
        _chipsPanel = e.NameScope.Find<WrapPanel>("PART_ChipsPanel");
        _inputTextBox = e.NameScope.Find<TextBox>("PART_InputTextBox");

        AttachTemplateHandlers();
        RebuildChips();
        UpdatePlaceholder();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        DetachTemplateHandlers();
        AttachTemplateHandlers();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachTemplateHandlers();
        base.OnDetachedFromVisualTree(e);
    }

    private void AttachTemplateHandlers()
    {
        if (_outerBorder is not null)
        {
            _outerBorder.PointerPressed += OnOuterBorderPointerPressed;
        }

        if (_inputTextBox is not null)
        {
            _inputTextBox.AddHandler(KeyDownEvent, OnInputKeyDown, RoutingStrategies.Tunnel);
            _inputTextBox.TextChanged += OnInputTextChanged;
            _inputTextBox.LostFocus += OnInputLostFocus;
            _inputTextBox.GotFocus += OnInputGotFocus;
        }
    }

    private void DetachTemplateHandlers()
    {
        if (_outerBorder is not null)
        {
            _outerBorder.PointerPressed -= OnOuterBorderPointerPressed;
        }

        if (_inputTextBox is not null)
        {
            _inputTextBox.RemoveHandler(KeyDownEvent, OnInputKeyDown);
            _inputTextBox.TextChanged -= OnInputTextChanged;
            _inputTextBox.LostFocus -= OnInputLostFocus;
            _inputTextBox.GotFocus -= OnInputGotFocus;
        }
    }

    private void OnTextPropertyChanged()
    {
        if (_isUpdatingText)
        {
            return;
        }

        RebuildChips();
        UpdatePlaceholder();
    }

    private void OnOuterBorderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.Handled && _inputTextBox is not null && e.Source == _outerBorder)
        {
            _inputTextBox.Focus();
            e.Handled = true;
        }
    }

    private void OnInputGotFocus(object? sender, FocusChangedEventArgs e) => PseudoClasses.Set(":focus-within", true);

    private void OnInputLostFocus(object? sender, RoutedEventArgs e)
    {
        PseudoClasses.Set(":focus-within", false);
        CommitPendingInput(clearInput: true);
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || _inputTextBox is null)
        {
            return;
        }

        // Let Japanese/CJK/Vietnamese IME handle composition keys cleanly.
        if (e.Key == Key.ImeProcessed)
        {
            return;
        }

        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
        {
            if (!string.IsNullOrWhiteSpace(_inputTextBox.Text))
            {
                CommitPendingInput(clearInput: true);
                e.Handled = true;
            }

            return;
        }

        if (e.Key == Key.OemComma && IsMultiValue && e.KeyModifiers == KeyModifiers.None)
        {
            if (!string.IsNullOrWhiteSpace(_inputTextBox.Text))
            {
                CommitPendingInput(clearInput: true);
                e.Handled = true;
            }

            return;
        }

        if (e.Key == Key.Back && string.IsNullOrEmpty(_inputTextBox.Text) && e.KeyModifiers == KeyModifiers.None)
        {
            List<string> tokens = GetCurrentTokens();
            if (tokens.Count > 0)
            {
                tokens.RemoveAt(tokens.Count - 1);
                SetTokens(tokens);
                e.Handled = true;
            }
        }
    }

    private void OnInputTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_isUpdatingInputText || _inputTextBox is null)
        {
            return;
        }

        string current = _inputTextBox.Text ?? string.Empty;
        if (IsMultiValue && current.IndexOfAny([',', ';', '|', '\r', '\n']) >= 0)
        {
            // Supports pasting comma/newline/semicolon-separated tags as well as IME-committed commas.
            CommitDelimitedInput(current);
        }
        else if (!IsMultiValue && current.IndexOfAny(['\r', '\n']) >= 0)
        {
            CommitSingleInput(current.Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal));
        }

        UpdatePlaceholder();
    }

    private void CommitPendingInput(bool clearInput)
    {
        if (_inputTextBox is null)
        {
            return;
        }

        string pending = _inputTextBox.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(pending))
        {
            if (clearInput && pending.Length > 0)
            {
                ClearInputText();
            }

            return;
        }

        if (IsMultiValue)
        {
            CommitDelimitedInput(pending);
        }
        else
        {
            CommitSingleInput(pending);
        }
    }

    private void CommitDelimitedInput(string raw)
    {
        string[] parts = raw.Split([',', ';', '|', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        ClearInputText();

        if (parts.Length == 0)
        {
            return;
        }

        List<string> tokens = GetCurrentTokens();
        var seen = new HashSet<string>(tokens, StringComparer.OrdinalIgnoreCase);
        bool changed = false;

        foreach (string part in parts)
        {
            if (!string.IsNullOrWhiteSpace(part) && seen.Add(part))
            {
                tokens.Add(part);
                changed = true;
            }
        }

        if (changed)
        {
            SetTokens(tokens);
        }
    }

    private void CommitSingleInput(string raw)
    {
        string trimmed = raw.Trim();
        ClearInputText();

        if (string.IsNullOrEmpty(trimmed))
        {
            return;
        }

        SetTokens([trimmed]);
    }

    private void ClearInputText()
    {
        if (_inputTextBox is null)
        {
            return;
        }

        _isUpdatingInputText = true;
        try
        {
            _inputTextBox.Text = string.Empty;
        }
        finally
        {
            _isUpdatingInputText = false;
        }
    }

    private List<string> GetCurrentTokens()
    {
        string? raw = Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        if (!IsMultiValue)
        {
            return [raw.Trim()];
        }

        return BatchMetadataMerger.ParseTokens(raw);
    }

    private void SetTokens(List<string> tokens)
    {
        string nextText = IsMultiValue
            ? string.Join(", ", tokens)
            : tokens.Count > 0 ? tokens[0] : string.Empty;

        _isUpdatingText = true;
        try
        {
            Text = nextText;
        }
        finally
        {
            _isUpdatingText = false;
        }

        RebuildChips();
        UpdatePlaceholder();
    }

    private void RemoveToken(string token)
    {
        List<string> tokens = GetCurrentTokens();
        int idx = tokens.FindIndex(t => string.Equals(t, token, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            tokens.RemoveAt(idx);
            SetTokens(tokens);
        }

        _inputTextBox?.Focus();
    }

    private void RebuildChips()
    {
        if (_chipsPanel is null || _inputTextBox is null)
        {
            return;
        }

        // Remove existing chip borders while keeping the inline TextBox instance alive to preserve focus.
        for (int i = _chipsPanel.Children.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(_chipsPanel.Children[i], _inputTextBox))
            {
                _chipsPanel.Children.RemoveAt(i);
            }
        }

        List<string> tokens = GetCurrentTokens();
        int insertIndex = 0;
        foreach (string token in tokens)
        {
            _chipsPanel.Children.Insert(insertIndex++, CreateChipElement(token));
        }

        if (!_chipsPanel.Children.Contains(_inputTextBox))
        {
            _chipsPanel.Children.Add(_inputTextBox);
        }
    }

    private Control CreateChipElement(string value)
    {
        var label = new TextBlock
        {
            Text = value,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 220
        };
        label.Classes.Add("chip-input-label");

        var removeIcon = new MiharuIcon
        {
            Kind = MiharuIconKind.X,
            IconSize = 10,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        var removeButton = new Button
        {
            Content = removeIcon,
            Focusable = false,
            Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Center
        };
        removeButton.Classes.Add("chip-input-remove");
        removeButton.Click += (_, e) =>
        {
            e.Handled = true;
            RemoveToken(value);
        };
        ToolTip.SetTip(removeButton, $"Remove {value}");

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };
        row.Children.Add(label);
        row.Children.Add(removeButton);

        var pill = new Border
        {
            Child = row,
            VerticalAlignment = VerticalAlignment.Center
        };
        pill.Classes.Add("chip-input-pill");
        return pill;
    }

    private void UpdatePlaceholder()
    {
        if (_inputTextBox is null)
        {
            return;
        }

        bool hasChips = GetCurrentTokens().Count > 0;
        _inputTextBox.PlaceholderText = hasChips
            ? (IsMultiValue ? "Add..." : "Replace...")
            : PlaceholderText;
    }
}
