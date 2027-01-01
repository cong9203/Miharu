using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Selectable saved metadata chip shown inside the Edit Metadata modal for quick reuse.
/// </summary>
public sealed partial class MetadataChipOptionViewModel : ObservableObject
{
    private readonly Action<string> _toggle;

    [ObservableProperty]
    private bool _isSelected;

    public MetadataChipOptionViewModel(string value, bool isSelected, Action<string> toggle)
    {
        Value = value;
        _isSelected = isSelected;
        _toggle = toggle;
    }

    public string Value { get; }

    [RelayCommand]
    private void Toggle() => _toggle(Value);
}

/// <summary>
/// ViewModel for the solid opaque Metadata Editor modal on Series Details.
/// Supports editing Title, Series, Author, Release Year, Tags, and Characters,
/// selecting reusable saved metadata chips from across the library,
/// and reloading values from <c>ComicInfo.xml</c>.
/// </summary>
public sealed partial class EditMetadataViewModel : ObservableObject, IMetadataEditorViewModel
{
    private readonly Series _originalSeries;
    private readonly LibraryOrchestrator _orchestrator;
    private readonly Action<Series> _onSaved;
    private readonly Action _onCancelled;
    private readonly Func<bool>? _shouldAutoSyncComicInfo;

    private bool _reloadedFromComicInfo;
    private bool _suppressReloadReset;

    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    private string _seriesName;

    [ObservableProperty]
    private string _author;

    [ObservableProperty]
    private string _yearText;

    [ObservableProperty]
    private string _tags;

    [ObservableProperty]
    private string _characters;

    [ObservableProperty]
    private string? _validationError;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private bool _isSaving;

    [ObservableProperty]
    private bool _isReloading;

    [ObservableProperty]
    private bool _isWritingComicInfo;

    public EditMetadataViewModel(
        Series series,
        LibraryOrchestrator orchestrator,
        Action<Series> onSaved,
        Action onCancelled,
        Func<bool>? shouldAutoSyncComicInfo = null)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(onSaved);
        ArgumentNullException.ThrowIfNull(onCancelled);

        _originalSeries = series;
        _orchestrator = orchestrator;
        _onSaved = onSaved;
        _onCancelled = onCancelled;
        _shouldAutoSyncComicInfo = shouldAutoSyncComicInfo;

        _title = series.Title;
        _seriesName = series.SeriesName ?? string.Empty;
        _author = series.Author ?? string.Empty;
        _yearText = series.Year.HasValue ? series.Year.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;
        _tags = series.Tags ?? string.Empty;
        _characters = series.Characters ?? string.Empty;

        _ = LoadSavedSuggestionsAsync();
    }

    public ObservableCollection<MetadataChipOptionViewModel> SavedSeriesChips { get; } = [];
    public ObservableCollection<MetadataChipOptionViewModel> SavedAuthorChips { get; } = [];
    public ObservableCollection<MetadataChipOptionViewModel> SavedYearChips { get; } = [];
    public ObservableCollection<MetadataChipOptionViewModel> SavedTagChips { get; } = [];
    public ObservableCollection<MetadataChipOptionViewModel> SavedCharacterChips { get; } = [];

    public bool HasSavedSeriesChips => SavedSeriesChips.Count > 0;
    public bool HasSavedAuthorChips => SavedAuthorChips.Count > 0;
    public bool HasSavedYearChips => SavedYearChips.Count > 0;
    public bool HasSavedTagChips => SavedTagChips.Count > 0;
    public bool HasSavedCharacterChips => SavedCharacterChips.Count > 0;

    public bool HasValidationError => !string.IsNullOrWhiteSpace(ValidationError);

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    private static readonly ICommand NoOpCommand = new RelayCommand(static () => { });

    public bool IsBatchMode => false;
    public bool IsSingleMode => true;
    public string Heading => "Edit Metadata";
    public string Subtitle => "Changes are saved locally and preserved across library rescans.";
    public string PrimaryActionLabel => "Save Changes";
    public bool CanSubmit => CanInteract;
    public string SeriesPlaceholderText => "Group related volumes or titles under a series";

    public bool ApplySeriesName { get => false; set { } }
    public bool ApplyAuthor { get => false; set { } }
    public string AuthorModeLabel => string.Empty;
    public ICommand ToggleAuthorModeCommand => NoOpCommand;
    public bool ApplyYear { get => false; set { } }
    public bool ApplyTags { get => false; set { } }
    public string TagsModeLabel => string.Empty;
    public ICommand ToggleTagsModeCommand => NoOpCommand;
    public bool ApplyCharacters { get => false; set { } }
    public string CharactersModeLabel => string.Empty;
    public ICommand ToggleCharactersModeCommand => NoOpCommand;
    public bool AlsoWriteComicInfoXml { get => false; set { } }
    public ICommand SubmitCommand => SaveCommand;

    ICommand IMetadataEditorViewModel.ReloadFromComicInfoCommand => ReloadFromComicInfoCommand;
    ICommand IMetadataEditorViewModel.WriteToComicInfoCommand => WriteToComicInfoCommand;
    ICommand IMetadataEditorViewModel.CancelCommand => CancelCommand;

    public bool CanInteract => !IsSaving && !IsReloading && !IsWritingComicInfo;

    partial void OnTitleChanged(string value) => MarkUserModified();

    partial void OnSeriesNameChanged(string value)
    {
        MarkUserModified();
        SyncSingleValueChips(SavedSeriesChips, value);
    }

    partial void OnAuthorChanged(string value)
    {
        MarkUserModified();
        SyncMultiValueChips(SavedAuthorChips, value);
    }

    partial void OnYearTextChanged(string value)
    {
        MarkUserModified();
        SyncSingleValueChips(SavedYearChips, value);
    }

    partial void OnTagsChanged(string value)
    {
        MarkUserModified();
        SyncMultiValueChips(SavedTagChips, value);
    }

    partial void OnCharactersChanged(string value)
    {
        MarkUserModified();
        SyncMultiValueChips(SavedCharacterChips, value);
    }

    partial void OnValidationErrorChanged(string? value) => OnPropertyChanged(nameof(HasValidationError));

    partial void OnStatusMessageChanged(string? value) => OnPropertyChanged(nameof(HasStatusMessage));

    partial void OnIsSavingChanged(bool value) => NotifyInteractionChanged();

    partial void OnIsReloadingChanged(bool value) => NotifyInteractionChanged();

    partial void OnIsWritingComicInfoChanged(bool value) => NotifyInteractionChanged();

    private void NotifyInteractionChanged()
    {
        OnPropertyChanged(nameof(CanInteract));
        OnPropertyChanged(nameof(CanSubmit));
        SaveCommand.NotifyCanExecuteChanged();
        ReloadFromComicInfoCommand.NotifyCanExecuteChanged();
        WriteToComicInfoCommand.NotifyCanExecuteChanged();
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
                SeriesName: SeriesName ?? string.Empty,
                Author: Author ?? string.Empty,
                Year: parsedYear,
                Tags: Tags ?? string.Empty,
                Characters: Characters ?? string.Empty,
                IsMetadataUserEdited: !_reloadedFromComicInfo);

            Series? updated = await _orchestrator
                .UpdateSeriesMetadataAsync(_originalSeries.Id, update)
                .ConfigureAwait(true);

            if (updated is null)
            {
                ValidationError = "Could not save metadata because this series no longer exists.";
                return;
            }

            if (_shouldAutoSyncComicInfo?.Invoke() == true)
            {
                ComicInfoBatchWriteResult writeResult = await _orchestrator
                    .WriteSeriesComicInfoAsync([updated.Id])
                    .ConfigureAwait(true);

                if (writeResult.HasAnyFailure)
                {
                    CrashLogger.LogException("EditMetadataViewModel.AutoSyncComicInfo", new IOException(writeResult.FormatSummary()));
                }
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

                SeriesName = metadata.Series ?? string.Empty;
                Author = metadata.GetResolvedAuthor() ?? string.Empty;
                YearText = metadata.Year.HasValue ? metadata.Year.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;
                Tags = metadata.GetCombinedTags() ?? string.Empty;
                Characters = metadata.Characters ?? string.Empty;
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
    private async Task WriteToComicInfoAsync()
    {
        ValidationError = null;
        StatusMessage = null;

        string trimmedTitle = (Title ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmedTitle))
        {
            ValidationError = "Series title is required before writing ComicInfo.xml.";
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

        IsWritingComicInfo = true;
        try
        {
            var update = new SeriesMetadataUpdate(
                Title: trimmedTitle,
                SeriesName: SeriesName ?? string.Empty,
                Author: Author ?? string.Empty,
                Year: parsedYear,
                Tags: Tags ?? string.Empty,
                Characters: Characters ?? string.Empty,
                IsMetadataUserEdited: !_reloadedFromComicInfo);

            Series? updated = await _orchestrator
                .UpdateSeriesMetadataAsync(_originalSeries.Id, update)
                .ConfigureAwait(true);

            if (updated is null)
            {
                ValidationError = "Could not save metadata because this series no longer exists.";
                return;
            }

            ComicInfoBatchWriteResult writeResult = await _orchestrator
                .WriteSeriesComicInfoAsync([updated.Id])
                .ConfigureAwait(true);

            if (writeResult.HasAnyFailure)
            {
                ValidationError = writeResult.FormatSummary();
            }
            else
            {
                StatusMessage = writeResult.FormatSummary();
            }
        }
        catch (Exception ex)
        {
            ValidationError = $"Failed to write ComicInfo.xml: {ex.Message}";
        }
        finally
        {
            IsWritingComicInfo = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanInteract))]
    private void Cancel() => _onCancelled();

    private async Task LoadSavedSuggestionsAsync()
    {
        try
        {
            SavedMetadataSuggestions suggestions = await _orchestrator
                .LoadSavedMetadataSuggestionsAsync()
                .ConfigureAwait(false);

            Dispatcher.UIThread.Post(() => ApplySuggestions(suggestions));
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("EditMetadataViewModel.LoadSavedSuggestionsAsync", ex);
        }
    }

    private void ApplySuggestions(SavedMetadataSuggestions suggestions)
    {
        PopulateChips(SavedSeriesChips, suggestions.SeriesNames, ToggleSeriesChip);
        PopulateChips(SavedAuthorChips, suggestions.Authors, ToggleAuthorChip);
        PopulateChips(
            SavedYearChips,
            suggestions.Years.Select(static y => y.ToString(CultureInfo.InvariantCulture)),
            ToggleYearChip);
        PopulateChips(SavedTagChips, suggestions.Tags, ToggleTagChip);
        PopulateChips(SavedCharacterChips, suggestions.Characters, ToggleCharacterChip);

        SyncSingleValueChips(SavedSeriesChips, SeriesName);
        SyncMultiValueChips(SavedAuthorChips, Author);
        SyncSingleValueChips(SavedYearChips, YearText);
        SyncMultiValueChips(SavedTagChips, Tags);
        SyncMultiValueChips(SavedCharacterChips, Characters);

        OnPropertyChanged(nameof(HasSavedSeriesChips));
        OnPropertyChanged(nameof(HasSavedAuthorChips));
        OnPropertyChanged(nameof(HasSavedYearChips));
        OnPropertyChanged(nameof(HasSavedTagChips));
        OnPropertyChanged(nameof(HasSavedCharacterChips));
    }

    private static void PopulateChips(
        ObservableCollection<MetadataChipOptionViewModel> target,
        IEnumerable<string> values,
        Action<string> toggle)
    {
        target.Clear();
        foreach (string value in values)
        {
            target.Add(new MetadataChipOptionViewModel(value, isSelected: false, toggle));
        }
    }

    private void ToggleSeriesChip(string value) =>
        SeriesName = string.Equals((SeriesName ?? string.Empty).Trim(), value, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : value;

    private void ToggleAuthorChip(string value) =>
        Author = ToggleDelimitedToken(Author, value);

    private void ToggleYearChip(string value) =>
        YearText = string.Equals((YearText ?? string.Empty).Trim(), value, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : value;

    private void ToggleTagChip(string value) =>
        Tags = ToggleDelimitedToken(Tags, value);

    private void ToggleCharacterChip(string value) =>
        Characters = ToggleDelimitedToken(Characters, value);

    private static string ToggleDelimitedToken(string? current, string value)
    {
        List<string> tokens = ParseTokens(current);
        int existingIndex = tokens.FindIndex(t => string.Equals(t, value, StringComparison.OrdinalIgnoreCase));
        if (existingIndex >= 0)
        {
            tokens.RemoveAt(existingIndex);
        }
        else
        {
            tokens.Add(value);
        }

        return string.Join(", ", tokens);
    }

    private static void SyncSingleValueChips(ObservableCollection<MetadataChipOptionViewModel> chips, string? raw)
    {
        string trimmed = (raw ?? string.Empty).Trim();
        foreach (MetadataChipOptionViewModel chip in chips)
        {
            chip.IsSelected = !string.IsNullOrEmpty(trimmed) &&
                              string.Equals(chip.Value, trimmed, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static void SyncMultiValueChips(ObservableCollection<MetadataChipOptionViewModel> chips, string? raw)
    {
        var active = new HashSet<string>(ParseTokens(raw), StringComparer.OrdinalIgnoreCase);
        foreach (MetadataChipOptionViewModel chip in chips)
        {
            chip.IsSelected = active.Contains(chip.Value);
        }
    }

    private static List<string> ParseTokens(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string part in raw.Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (seen.Add(part))
            {
                result.Add(part);
            }
        }

        return result;
    }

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
