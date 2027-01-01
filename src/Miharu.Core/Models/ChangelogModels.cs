namespace Miharu.Core.Models;

/// <summary>
/// Semantic category for a section inside a release changelog entry.
/// </summary>
public enum ChangelogSectionKind
{
    Added = 0,
    Changed = 1,
    Fixed = 2,
    Removed = 3,
    Other = 4
}

/// <summary>
/// A grouped section (such as <c>Added</c>, <c>Changed</c>, or <c>Fixed</c>) belonging to a release.
/// </summary>
public sealed record ChangelogSection(
    string Title,
    ChangelogSectionKind Kind,
    IReadOnlyList<string> Items);

/// <summary>
/// A parsed Keep-a-Changelog release entry containing its normalized version, date label, and sections.
/// </summary>
public sealed record ChangelogRelease(
    string Version,
    string ReleaseDate,
    IReadOnlyList<ChangelogSection> Sections);
