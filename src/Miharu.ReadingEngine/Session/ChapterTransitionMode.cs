using Miharu.Core.Models;

namespace Miharu.ReadingEngine.Session;

/// <summary>
/// Controls how the reading session crosses chapter boundaries.
/// </summary>
public enum ChapterTransitionMode
{
    /// <summary>
    /// Shows an interstitial prompt between chapters before advancing or going back.
    /// </summary>
    Interstitial = 0,

    /// <summary>
    /// Advances directly into the adjacent chapter with no interstitial prompt.
    /// </summary>
    Seamless = 1
}

/// <summary>
/// Represents the active high-level presentation state of a reading session.
/// </summary>
public enum SessionViewState
{
    Reading = 0,
    ShowingInterstitial = 1
}

/// <summary>
/// Identifies the direction of a chapter boundary transition.
/// </summary>
public enum InterstitialDirection
{
    Forward = 0,
    Backward = 1
}

/// <summary>
/// Describes the chapter interstitial currently displayed by a reading session.
/// </summary>
public sealed record InterstitialState(
    Chapter CurrentChapter,
    Chapter TargetChapter,
    int TargetChapterIndex,
    InterstitialDirection Direction);
