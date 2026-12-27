namespace Miharu.Core.Pixiv;

/// <summary>
/// Server image size tier selected for Online Pixiv Direct Stream Reading.
/// </summary>
public enum PixivReadingQuality
{
    /// <summary>Maps to Pixiv <c>medium</c> server image URL.</summary>
    Fast = 0,

    /// <summary>Maps to Pixiv <c>large</c> server image URL.</summary>
    Good = 1,

    /// <summary>Maps to Pixiv <c>original</c> server image URL.</summary>
    Original = 2
}
