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
/// ViewModel for the solid opaque Batch Edit Metadata modal.
/// Every field requires an explicit opt-in checkbox (all unchecked by default) so untouched
/// fields are never accidentally wiped across selected series.
/// </summary>
public sealed partial class BatchEditMetadataViewModel : ObservableObject, IMetadataEditorViewModel
{
    private readonly IReadOnlyList<Guid> _seriesIds;
    private readonly LibraryOrchestrator _orchestrator;
    private readonly Action<string?> _onApplied;
    private readonly Action _onCancelled;

    private bool _suppressAutoCheck;

    [ObservableProperty]
    private bool _applySeriesName;

    [ObservableProperty]
    private string _seriesName = string.Empty;

    [ObservableProperty]
    private bool _applyAuthor;

    [ObservableProperty]
    private string _author = string.Empty;

    [ObservableProperty]
    private bool _isAuthorReplaceMode;

    [ObservableProperty]
    private bool _applyYear;

    [ObservableProperty]
    private string _yearText = string.Empty;

    [ObservableProperty]
    private bool _applyTags;

    [ObservableProperty]
    private string _tags = string.Empty;

    [ObservableProperty]
    private bool _isTagsReplaceMode;

    [ObservableProperty]
    private bool _applyCharacters;

    [ObservableProperty]
    private string _characters = string.Empty;

    [ObservableProperty]
    private bool _isCharactersReplaceMode;

    [ObservableProperty]
    private bool _alsoWriteComicInfoXml;

    [ObservableProperty]
    private string? _validationError;

    [ObservableProperty]
    private bool _isSaving;

    public BatchEditMetadataViewModel(
        IReadOnlyList<Guid> seriesIds,
        LibraryOrchestrator orchestrator,
        bool defaultWriteComicInfoXml,
        Action<string?> onApplied,
        Action onCancelled)
    {
        ArgumentNullException.ThrowIfNull(seriesIds);
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(onApplied);
        ArgumentNullException.ThrowIfNull(onCancelled);

        _seriesIds = seriesIds.Distinct().ToArray();
        _orchestrator = orchestrator;
        _alsoWriteComicInfoXml = defaultWriteComicInfoXml;
        _onApplied = onApplied;
        _onCancelled = onCancelled;

        Heading = _seriesIds.Count == 1
            ? "Batch Edit Metadata (1 series)"
            : $"Batch Edit Metadata ({_seriesIds.Count} series)";

        _ = LoadSavedSuggestionsAsync();
    }

    private static readonly ICommand NoOpCommand = new RelayCommand(static () => { });

    public bool IsBatchMode => true;
    public bool IsSingleMode => false;
    public string Heading { get; }
    public string Subtitle => "Only checked fields are updated. Untouched fields are never wiped.";
    public string PrimaryActionLabel => "Apply";
    public bool CanSubmit => CanApply;
    public string SeriesPlaceholderText => "Set or clear series grouping";
    public string Title { get => string.Empty; set { } }
    public string? StatusMessage => null;
    public bool HasStatusMessage => false;
    public bool IsWritingComicInfo => false;
    public ICommand ReloadFromComicInfoCommand => NoOpCommand;
    public ICommand WriteToComicInfoCommand => NoOpCommand;
    public ICommand SubmitCommand => ApplyCommand;

    ICommand IMetadataEditorViewModel.ToggleAuthorModeCommand => ToggleAuthorModeCommand;
    ICommand IMetadataEditorViewModel.ToggleTagsModeCommand => ToggleTagsModeCommand;
    ICommand IMetadataEditorViewModel.ToggleCharactersModeCommand => ToggleCharactersModeCommand;
    ICommand IMetadataEditorViewModel.CancelCommand => CancelCommand;

    public int ItemCount => _seriesIds.Count;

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

    public bool HasAnyFieldSelected =>
        ApplySeriesName || ApplyAuthor || ApplyYear || ApplyTags || ApplyCharacters;

    public bool CanApply => !IsSaving && HasAnyFieldSelected && _seriesIds.Count > 0;

    public bool CanCancel => !IsSaving;

    public string AuthorModeLabel => IsAuthorReplaceMode ? "Replace" : "Merge";
    public string TagsModeLabel => IsTagsReplaceMode ? "Replace" : "Merge";
    public string CharactersModeLabel => IsCharactersReplaceMode ? "Replace" : "Merge";

    partial void OnApplySeriesNameChanged(bool value) => NotifySelectionChanged();
    partial void OnApplyAuthorChanged(bool value) => NotifySelectionChanged();
    partial void OnApplyYearChanged(bool value) => NotifySelectionChanged();
    partial void OnApplyTagsChanged(bool value) => NotifySelectionChanged();
    partial void OnApplyCharactersChanged(bool value) => NotifySelectionChanged();

    partial void OnIsAuthorReplaceModeChanged(bool value) => OnPropertyChanged(nameof(AuthorModeLabel));
    partial void OnIsTagsReplaceModeChanged(bool value) => OnPropertyChanged(nameof(TagsModeLabel));
    partial void OnIsCharactersReplaceModeChanged(bool value) => OnPropertyChanged(nameof(CharactersModeLabel));

    partial void OnSeriesNameChanged(string value)
    {
        if (!_suppressAutoCheck && !string.IsNullOrWhiteSpace(value))
        {
            ApplySeriesName = true;
        }

        SyncSingleValueChips(SavedSeriesChips, value);
    }

    partial void OnAuthorChanged(string value)
    {
        if (!_suppressAutoCheck && !string.IsNullOrWhiteSpace(value))
        {
            ApplyAuthor = true;
        }

        SyncMultiValueChips(SavedAuthorChips, value);
    }

    partial void OnYearTextChanged(string value)
    {
        if (!_suppressAutoCheck && !string.IsNullOrWhiteSpace(value))
        {
            ApplyYear = true;
        }

        SyncSingleValueChips(SavedYearChips, value);
    }

    partial void OnTagsChanged(string value)
    {
        if (!_suppressAutoCheck && !string.IsNullOrWhiteSpace(value))
        {
            ApplyTags = true;
        }

        SyncMultiValueChips(SavedTagChips, value);
    }

    partial void OnCharactersChanged(string value)
    {
        if (!_suppressAutoCheck && !string.IsNullOrWhiteSpace(value))
        {
            ApplyCharacters = true;
        }

        SyncMultiValueChips(SavedCharacterChips, value);
    }

    partial void OnValidationErrorChanged(string? value) => OnPropertyChanged(nameof(HasValidationError));

    partial void OnIsSavingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(CanSubmit));
        OnPropertyChanged(nameof(CanCancel));
        ApplyCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void ToggleAuthorMode() => IsAuthorReplaceMode = !IsAuthorReplaceMode;

    [RelayCommand]
    private void ToggleTagsMode() => IsTagsReplaceMode = !IsTagsReplaceMode;

    [RelayCommand]
    private void ToggleCharactersMode() => IsCharactersReplaceMode = !IsCharactersReplaceMode;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        ValidationError = null;

        int? parsedYear = null;
        if (ApplyYear)
        {
            string trimmedYear = (YearText ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(trimmedYear))
            {
                if (!int.TryParse(trimmedYear, NumberStyles.Integer, CultureInfo.InvariantCulture, out int yearValue) ||
                    yearValue is < 1 or > 9999)
                {
                    ValidationError = "Release year must be a valid 4-digit year (e.g. 2024), or leave empty to clear.";
                    return;
                }

                parsedYear = yearValue;
            }
        }

        var update = new BatchSeriesMetadataUpdate(
            ApplySeriesName: ApplySeriesName,
            SeriesName: SeriesName,
            ApplyAuthor: ApplyAuthor,
            Author: Author,
            AuthorMode: IsAuthorReplaceMode ? BatchMultiValueMode.Replace : BatchMultiValueMode.Merge,
            ApplyYear: ApplyYear,
            Year: parsedYear,
            ApplyTags: ApplyTags,
            Tags: Tags,
            TagsMode: IsTagsReplaceMode ? BatchMultiValueMode.Replace : BatchMultiValueMode.Merge,
            ApplyCharacters: ApplyCharacters,
            Characters: Characters,
            CharactersMode: IsCharactersReplaceMode ? BatchMultiValueMode.Replace : BatchMultiValueMode.Merge);

        IsSaving = true;
        try
        {
            IReadOnlyList<Series> updated = await _orchestrator
                .UpdateSeriesMetadataBatchAsync(_seriesIds, update)
                .ConfigureAwait(true);

            string? summary = null;
            if (AlsoWriteComicInfoXml && updated.Count > 0)
            {
                ComicInfoBatchWriteResult writeResult = await _orchestrator
                    .WriteSeriesComicInfoAsync(updated.Select(static s => s.Id).ToArray())
                    .ConfigureAwait(true);
                summary = writeResult.FormatSummary();
            }
            else if (updated.Count > 0)
            {
                summary = updated.Count == 1
                    ? "Updated metadata for 1 series."
                    : $"Updated metadata for {updated.Count} series.";
            }

            _onApplied(summary);
        }
        catch (Exception ex)
        {
            ValidationError = $"Failed to apply batch metadata: {ex.Message}";
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => _onCancelled();

    private void NotifySelectionChanged()
    {
        if (HasValidationError)
        {
            ValidationError = null;
        }

        OnPropertyChanged(nameof(HasAnyFieldSelected));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(CanSubmit));
        ApplyCommand.NotifyCanExecuteChanged();
    }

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
            CrashLogger.LogException("BatchEditMetadataViewModel.LoadSavedSuggestionsAsync", ex);
        }
    }

    private void ApplySuggestions(SavedMetadataSuggestions suggestions)
    {
        _suppressAutoCheck = true;
        try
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
        }
        finally
        {
            _suppressAutoCheck = false;
        }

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

    private void ToggleSeriesChip(string value)
    {
        SeriesName = string.Equals((SeriesName ?? string.Empty).Trim(), value, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : value;
        ApplySeriesName = true;
    }

    private void ToggleAuthorChip(string value)
    {
        Author = ToggleDelimitedToken(Author, value);
        ApplyAuthor = true;
    }

    private void ToggleYearChip(string value)
    {
        YearText = string.Equals((YearText ?? string.Empty).Trim(), value, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : value;
        ApplyYear = true;
    }

    private void ToggleTagChip(string value)
    {
        Tags = ToggleDelimitedToken(Tags, value);
        ApplyTags = true;
    }

    private void ToggleCharacterChip(string value)
    {
        Characters = ToggleDelimitedToken(Characters, value);
        ApplyCharacters = true;
    }

    private static string ToggleDelimitedToken(string? current, string value)
    {
        List<string> tokens = BatchMetadataMerger.ParseTokens(current);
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
        var active = new HashSet<string>(BatchMetadataMerger.ParseTokens(raw), StringComparer.OrdinalIgnoreCase);
        foreach (MetadataChipOptionViewModel chip in chips)
        {
            chip.IsSelected = active.Contains(chip.Value);
        }
    }
}
