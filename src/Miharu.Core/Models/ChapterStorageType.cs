namespace Miharu.Core.Models;

/// <summary>
/// Identifies how a chapter's page resources are stored or accessed.
/// </summary>
public enum ChapterStorageType
{
    Archive = 0,
    Directory = 1,
    Remote = 2,
    Pdf = 3
}
