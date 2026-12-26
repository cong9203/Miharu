using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// ViewModel for the in-view <see cref="GlassSurface"/> Metadata Editor modal on Series Details.
/// Supports editing Title, Author (Writer / Penciller), Release Year, Tags, Characters, and Summary,
/// plus reloading values from <c>ComicInfo.xml</c> on disk or inside the first archive.
/// </summary>
public sealed partial class EditMetadataViewModel : ObservableObject
{
    private readonly Series _originalSeries;
    private readonly LibraryOrchestrator _orchestrator;
    private readonly Action<Series> _onSaved;
    private readonly Action _onCancelled;

    private bool _reloadedFromComicInfo;
    private bool _suppressReloadReset;

    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    private string _writer;

    [ObservableProperty]
    private string _penciller;

    [ObservableProperty]
    private string _yearText;

    [ObservableProperty]
    private string _tags;

    [ObservableProperty]
    private string _characters;

    [ObservableProperty]
    private string _summary;

    [ObservableProperty]
    private string? _validationError;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private bool _isSaving;

    [ObservableProperty]
    private bool _isReloading;

    public EditMetadataViewModel(
        Series series,
        LibraryOrchestrator orchestrator,
        Action<Series> onSaved,
        Action onCancelled)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(onSaved);
        ArgumentNullException.ThrowIfNull(onCancelled);

        _originalSeries = series;
        _orchestrator = orchestrator;
        _onSaved = onSaved;
        _onCancelled = onCancelled;

        _title = series.Title;
        _writer = series.Writer ?? string.Empty;
        _penciller = series.Penciller ?? string.Empty;
        _yearText = series.Year.HasValue ? series.Year.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;
        _tags = series.Tags ?? string.Empty;
        _characters = series.Characters ?? string.Empty;
        _summary = series.Summary ?? string.Empty;
    }

    public bool HasValidationError => !string.IsNullOrWhiteSpace(ValidationError);

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    public bool CanInteract => !IsSaving && !IsReloading;

    partial void OnTitleChanged(string value) => MarkUserModified();
    partial void OnWriterChanged(string value) => MarkUserModified();
    partial void OnPencillerChanged(string value) => MarkUserModified();
    partial void OnYearTextChanged(string value) => MarkUserModified();
    partial void OnTagsChanged(string value) => MarkUserModified();
    partial void OnCharactersChanged(string value) => MarkUserModified();
    partial void OnSummaryChanged(string value) => MarkUserModified();

    partial void OnValidationErrorChanged(string? value) => OnPropertyChanged(nameof(HasValidationError));

    partial void OnStatusMessageChanged(string? value) => OnPropertyChanged(nameof(HasStatusMessage));

    partial void OnIsSavingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanInteract));
        SaveCommand.NotifyCanExecuteChanged();
        ReloadFromComicInfoCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsReloadingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanInteract));
        SaveCommand.NotifyCanExecuteChanged();
        ReloadFromComicInfoCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanInteract))]
    private async Task SaveAsync()
    {
        ValidationError = null;
        StatusMessage = null;

        string trimmedTitle = (Title ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmedTitle))
        {
            ValidationError = "Series title is required.";
            return;
        }

        int? parsedYear = null;
        string trimmedYear = (YearText ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(trimmedYear))
        {
            if (!int.TryParse(trimmedYear, NumberStyles.Integer, CultureInfo.InvariantCulture, out int yearValue) ||
                yearValue is < 1 or > 9999)
            {
                ValidationError = "Release year must be a valid 4-digit year (e.g. 2024).";
                return;
            }

            parsedYear = yearValue;
        }

        IsSaving = true;
        try
        {
            var update = new SeriesMetadataUpdate(
                Title: trimmedTitle,
                Writer: Writer ?? string.Empty,
                Penciller: Penciller ?? string.Empty,
                Year: parsedYear,
                Tags: Tags ?? string.Empty,
                Characters: Characters ?? string.Empty,
                Summary: Summary ?? string.Empty,
                IsMetadataUserEdited: !_reloadedFromComicInfo);

            Series? updated = await _orchestrator
                .UpdateSeriesMetadataAsync(_originalSeries.Id, update)
                .ConfigureAwait(true);

            if (updated is null)
            {
                ValidationError = "Could not save metadata because this series no longer exists.";
                return;
            }

            _onSaved(updated);
        }
        catch (Exception ex)
        {
            ValidationError = $"Failed to save metadata: {ex.Message}";
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanInteract))]
    private async Task ReloadFromComicInfoAsync()
    {
        ValidationError = null;
        StatusMessage = null;
        IsReloading = true;

        try
        {
            ComicInfoMetadata? metadata = await _orchestrator
                .ReadSeriesComicInfoAsync(_originalSeries.Id)
                .ConfigureAwait(true);

            if (metadata is null)
            {
                StatusMessage = "No ComicInfo.xml was found in the series folder or first archive.";
                return;
            }

            _suppressReloadReset = true;
            try
            {
                string? resolvedTitle = !string.IsNullOrWhiteSpace(metadata.Series)
                    ? metadata.Series
                    : metadata.Title;

                if (!string.IsNullOrWhiteSpace(resolvedTitle))
                {
                    Title = resolvedTitle;
                }

                Writer = metadata.Writer ?? string.Empty;
                Penciller = metadata.Penciller ?? string.Empty;
                YearText = metadata.Year.HasValue ? metadata.Year.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;
                Tags = metadata.GetCombinedTags() ?? string.Empty;
                Characters = metadata.Characters ?? string.Empty;
                Summary = metadata.Summary ?? string.Empty;
            }
            finally
            {
                _suppressReloadReset = false;
            }

            _reloadedFromComicInfo = true;
            StatusMessage = "Loaded from ComicInfo.xml. Click Save Changes to apply and unlock scanner updates.";
        }
        catch (Exception)
        {
            ValidationError = "Could not read ComicInfo.xml for this series.";
        }
        finally
        {
            IsReloading = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanInteract))]
    private void Cancel() => _onCancelled();

    private void MarkUserModified()
    {
        if (_suppressReloadReset)
        {
            return;
        }

        _reloadedFromComicInfo = false;
        if (HasValidationError)
        {
            ValidationError = null;
        }
    }
}
