namespace Miharu.Core.Abstractions;

/// <summary>
/// Extracts a contrast-safe adaptive dominant accent color formatted as uppercase <c>#RRGGBB</c>.
/// </summary>
public interface IDominantColorExtractor
{
    /// <summary>
    /// Extracts a dominant color hex string from the supplied image stream, falling back to a neutral color for monochrome images.
    /// </summary>
    string ExtractDominantColorHex(Stream imageStream);
}
