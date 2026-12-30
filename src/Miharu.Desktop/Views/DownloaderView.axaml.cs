using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop.Views;

public partial class DownloaderView : UserControl
{
    public DownloaderView()
    {
        InitializeComponent();

        if (this.FindControl<TextBox>("PART_UrlInputTextBox") is { } urlBox)
        {
            urlBox.AddHandler(TextBox.PastingFromClipboardEvent, OnUrlPastingFromClipboard, RoutingStrategies.Tunnel);
        }
    }

    private void OnUrlPastingFromClipboard(object? sender, RoutedEventArgs e)
    {
        if (sender is not TextBox textBox)
        {
            return;
        }

        TopLevel? topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.Clipboard is not { } clipboard)
        {
            return;
        }

        // Handle synchronously so Avalonia does not perform a conflicting single-line paste while we await clipboard text.
        e.Handled = true;
        _ = PasteFromClipboardAsync(textBox, clipboard);
    }

    private static async Task PasteFromClipboardAsync(TextBox textBox, IClipboard clipboard)
    {
        try
        {
            string? text = await clipboard.TryGetTextAsync().ConfigureAwait(true);
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            string normalized = text.Contains('\n') || text.Contains('\r')
                ? string.Join(" ", text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                : text;

            string current = textBox.Text ?? string.Empty;
            int selStart = Math.Min(textBox.SelectionStart, textBox.SelectionEnd);
            int selEnd = Math.Max(textBox.SelectionStart, textBox.SelectionEnd);
            selStart = Math.Clamp(selStart, 0, current.Length);
            selEnd = Math.Clamp(selEnd, selStart, current.Length);

            string updated = current[..selStart] + normalized + current[selEnd..];
            textBox.Text = updated;
            textBox.CaretIndex = selStart + normalized.Length;
        }
        catch
        {
            // Ignore clipboard errors if OS clipboard is temporarily busy.
        }
    }

    private void OnUrlInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is DownloaderViewModel vm)
        {
            vm.AddUrlsCommand.Execute(null);
            e.Handled = true;
        }
    }
}
