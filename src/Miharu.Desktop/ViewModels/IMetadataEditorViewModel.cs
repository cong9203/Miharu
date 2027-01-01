using System.Collections.ObjectModel;
using System.Windows.Input;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Compiled-binding contract shared by <see cref="EditMetadataViewModel"/> (single series)
/// and <see cref="BatchEditMetadataViewModel"/> (batch multi-select) inside <c>EditMetadataModal</c>.
/// </summary>
public interface IMetadataEditorViewModel
{
    bool IsBatchMode { get; }
    bool IsSingleMode { get; }
    string Heading { get; }
    string Subtitle { get; }
    string PrimaryActionLabel { get; }
    bool CanSubmit { get; }
    string SeriesPlaceholderText { get; }

    string Title { get; set; }

    bool ApplySeriesName { get; set; }
    string SeriesName { get; set; }

    bool ApplyAuthor { get; set; }
    string Author { get; set; }
    string AuthorModeLabel { get; }
    ICommand ToggleAuthorModeCommand { get; }

    bool ApplyYear { get; set; }
    string YearText { get; set; }

    bool ApplyTags { get; set; }
    string Tags { get; set; }
    string TagsModeLabel { get; }
    ICommand ToggleTagsModeCommand { get; }

    bool ApplyCharacters { get; set; }
    string Characters { get; set; }
    string CharactersModeLabel { get; }
    ICommand ToggleCharactersModeCommand { get; }

    ObservableCollection<MetadataChipOptionViewModel> SavedSeriesChips { get; }
    ObservableCollection<MetadataChipOptionViewModel> SavedAuthorChips { get; }
    ObservableCollection<MetadataChipOptionViewModel> SavedYearChips { get; }
    ObservableCollection<MetadataChipOptionViewModel> SavedTagChips { get; }
    ObservableCollection<MetadataChipOptionViewModel> SavedCharacterChips { get; }

    bool HasSavedSeriesChips { get; }
    bool HasSavedAuthorChips { get; }
    bool HasSavedYearChips { get; }
    bool HasSavedTagChips { get; }
    bool HasSavedCharacterChips { get; }

    string? ValidationError { get; }
    bool HasValidationError { get; }
    string? StatusMessage { get; }
    bool HasStatusMessage { get; }

    bool IsWritingComicInfo { get; }
    bool AlsoWriteComicInfoXml { get; set; }

    ICommand ReloadFromComicInfoCommand { get; }
    ICommand WriteToComicInfoCommand { get; }
    ICommand SubmitCommand { get; }
    ICommand CancelCommand { get; }
}
