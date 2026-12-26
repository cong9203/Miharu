namespace Miharu.Core.Models;

/// <summary>
/// Projects a series alongside its most recently read chapter and progress for Continue Reading views.
/// </summary>
public sealed record ContinueReadingItem(
    Series Series,
    Chapter Chapter,
    ReadingProgress Progress);
