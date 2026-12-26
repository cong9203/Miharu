namespace Miharu.ReadingEngine.Session;

/// <summary>
/// Describes the effect of a session navigation command.
/// </summary>
public enum NavigationOutcome
{
    Moved = 0,
    OpenedInterstitial = 1,
    DismissedInterstitial = 2,
    ChangedChapter = 3,
    ReachedSeriesStart = 4,
    ReachedSeriesEnd = 5,
    NoOp = 6
}

/// <summary>
/// Result snapshot returned after executing a navigation command on <see cref="ReadingSession"/>.
/// </summary>
public sealed record NavigationResult(
    NavigationOutcome Outcome,
    int ChapterIndex,
    int PageIndex,
    int SpreadIndex,
    SessionViewState ViewState);
