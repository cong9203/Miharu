using System.Text;
using Miharu.Core.Models;

namespace Miharu.Core.Formatting;

/// <summary>
/// Pure, zero-reflection parser for Keep-a-Changelog documents and single-release markdown notes
/// (compatible with Native AOT).
/// </summary>
public static class ChangelogParser
{
    private const string FullChangelogPrefix = "**Full Changelog**:";

    /// <summary>
    /// Parses a full Keep-a-Changelog markdown document into ordered <see cref="ChangelogRelease"/> records.
    /// Malformed or non-release headings are skipped safely without throwing.
    /// </summary>
    public static IReadOnlyList<ChangelogRelease> ParseDocument(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return [];
        }

        var releases = new List<ChangelogRelease>();
        string? currentVersion = null;
        string currentDate = string.Empty;
        List<ChangelogSection>? currentSections = null;
        string? currentSectionTitle = null;
        ChangelogSectionKind currentSectionKind = ChangelogSectionKind.Other;
        List<string>? currentItems = null;

        void FlushSection()
        {
            if (currentSectionTitle is not null && currentItems is { Count: > 0 } && currentSections is not null)
            {
                currentSections.Add(new ChangelogSection(currentSectionTitle, currentSectionKind, currentItems));
            }

            currentSectionTitle = null;
            currentSectionKind = ChangelogSectionKind.Other;
            currentItems = null;
        }

        void FlushRelease()
        {
            FlushSection();
            if (currentVersion is not null && currentSections is not null)
            {
                releases.Add(new ChangelogRelease(currentVersion, currentDate, currentSections));
            }

            currentVersion = null;
            currentDate = string.Empty;
            currentSections = null;
        }

        using var reader = new StringReader(markdown);
        string? rawLine;
        while ((rawLine = reader.ReadLine()) is not null)
        {
            string trimmed = rawLine.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (TryParseReleaseHeader(trimmed, out string version, out string releaseDate))
            {
                FlushRelease();
                currentVersion = version;
                currentDate = releaseDate;
                currentSections = [];
                continue;
            }

            if (currentVersion is null)
            {
                continue;
            }

            if (trimmed.StartsWith(FullChangelogPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (TryParseSectionHeader(trimmed, out string sectionTitle, out ChangelogSectionKind kind))
            {
                FlushSection();
                currentSectionTitle = sectionTitle;
                currentSectionKind = kind;
                currentItems = [];
                continue;
            }

            if (TryParseBullet(trimmed, out string bulletText))
            {
                if (currentSectionTitle is null)
                {
                    currentSectionTitle = "Changes";
                    currentSectionKind = ChangelogSectionKind.Other;
                    currentItems = [];
                }

                currentItems!.Add(bulletText);
                continue;
            }

            // Append indented continuation lines to the preceding bullet.
            if (currentItems is { Count: > 0 } &&
                (rawLine.StartsWith("  ", StringComparison.Ordinal) || rawLine.StartsWith('\t')))
            {
                currentItems[^1] = string.Concat(currentItems[^1], " ", trimmed);
            }
        }

        FlushRelease();
        return releases;
    }

    /// <summary>
    /// Selects the release matching <paramref name="currentVersion"/> (or the latest entry when the running
    /// build is unreleased/dev/missing) plus at most 1 immediately preceding release.
    /// </summary>
    public static IReadOnlyList<ChangelogRelease> SelectCurrentAndPrevious(
        IReadOnlyList<ChangelogRelease> releases,
        string? currentVersion)
    {
        ArgumentNullException.ThrowIfNull(releases);
        if (releases.Count == 0)
        {
            return [];
        }

        string normalizedCurrent = NormalizeVersion(currentVersion);
        int startIndex = 0;

        if (!string.IsNullOrEmpty(normalizedCurrent))
        {
            for (int i = 0; i < releases.Count; i++)
            {
                if (string.Equals(NormalizeVersion(releases[i].Version), normalizedCurrent, StringComparison.OrdinalIgnoreCase))
                {
                    startIndex = i;
                    break;
                }
            }
        }

        int count = Math.Min(2, releases.Count - startIndex);
        if (count <= 0)
        {
            return [];
        }

        var selected = new ChangelogRelease[count];
        for (int i = 0; i < count; i++)
        {
            selected[i] = releases[startIndex + i];
        }

        return selected;
    }

    /// <summary>
    /// Parses a single release's markdown body (such as Velopack <c>NotesMarkdown</c> or GitHub Releases API <c>body</c>).
    /// Supports both <c>## [x.y.z]</c>-headed notes and body-only <c>### Added</c> / bullet / prose notes.
    /// </summary>
    public static ChangelogRelease? ParseSingleRelease(string version, string? releaseDate, string? markdown)
    {
        string normalizedVersion = NormalizeVersion(version);
        if (string.IsNullOrWhiteSpace(normalizedVersion))
        {
            normalizedVersion = string.IsNullOrWhiteSpace(version) ? "Update" : version.Trim();
        }

        if (string.IsNullOrWhiteSpace(markdown))
        {
            return null;
        }

        IReadOnlyList<ChangelogRelease> parsedDocs = ParseDocument(markdown);
        if (parsedDocs.Count > 0)
        {
            ChangelogRelease first = parsedDocs[0];
            string date = !string.IsNullOrWhiteSpace(first.ReleaseDate)
                ? first.ReleaseDate
                : releaseDate?.Trim() ?? string.Empty;
            return new ChangelogRelease(
                string.IsNullOrWhiteSpace(first.Version) ? normalizedVersion : first.Version,
                date,
                first.Sections);
        }

        var sections = new List<ChangelogSection>();
        string? currentSectionTitle = null;
        ChangelogSectionKind currentSectionKind = ChangelogSectionKind.Other;
        List<string>? currentItems = null;
        StringBuilder? proseFallback = null;

        void FlushSection()
        {
            if (currentSectionTitle is not null && currentItems is { Count: > 0 })
            {
                sections.Add(new ChangelogSection(currentSectionTitle, currentSectionKind, currentItems));
            }

            currentSectionTitle = null;
            currentSectionKind = ChangelogSectionKind.Other;
            currentItems = null;
        }

        using var reader = new StringReader(markdown);
        string? rawLine;
        while ((rawLine = reader.ReadLine()) is not null)
        {
            string trimmed = rawLine.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed.StartsWith(FullChangelogPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (TryParseSectionHeader(trimmed, out string sectionTitle, out ChangelogSectionKind kind))
            {
                FlushSection();
                currentSectionTitle = sectionTitle;
                currentSectionKind = kind;
                currentItems = [];
                continue;
            }

            if (TryParseBullet(trimmed, out string bulletText))
            {
                if (currentSectionTitle is null)
                {
                    currentSectionTitle = "Changes";
                    currentSectionKind = ChangelogSectionKind.Other;
                    currentItems = [];
                }

                currentItems!.Add(bulletText);
                continue;
            }

            if (currentItems is { Count: > 0 })
            {
                if (rawLine.StartsWith("  ", StringComparison.Ordinal) || rawLine.StartsWith('\t'))
                {
                    currentItems[^1] = string.Concat(currentItems[^1], " ", trimmed);
                }
                else
                {
                    currentItems.Add(trimmed);
                }
            }
            else
            {
                proseFallback ??= new StringBuilder();
                if (proseFallback.Length > 0)
                {
                    proseFallback.Append(' ');
                }

                proseFallback.Append(trimmed);
            }
        }

        FlushSection();

        if (sections.Count == 0 && proseFallback is { Length: > 0 })
        {
            sections.Add(new ChangelogSection("Notes", ChangelogSectionKind.Other, [proseFallback.ToString()]));
        }

        return sections.Count > 0
            ? new ChangelogRelease(normalizedVersion, releaseDate?.Trim() ?? string.Empty, sections)
            : null;
    }

    /// <summary>
    /// Normalizes a version token by trimming whitespace, optional leading <c>v</c>/<c>V</c>,
    /// and any trailing <c>+build</c> metadata.
    /// </summary>
    public static string NormalizeVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return string.Empty;
        }

        string trimmed = version.Trim();
        int plusIndex = trimmed.IndexOf('+');
        if (plusIndex > 0)
        {
            trimmed = trimmed[..plusIndex];
        }

        return trimmed.TrimStart('v', 'V').Trim();
    }

    private static bool TryParseReleaseHeader(string trimmedLine, out string version, out string releaseDate)
    {
        version = string.Empty;
        releaseDate = string.Empty;

        // Require exact "## " prefix (do not confuse with "### ").
        if (!trimmedLine.StartsWith("## ", StringComparison.Ordinal))
        {
            return false;
        }

        string rest = trimmedLine[3..].Trim();
        if (rest.Length == 0)
        {
            return false;
        }

        string rawVersion;
        if (rest.StartsWith('['))
        {
            int closeBracket = rest.IndexOf(']');
            if (closeBracket <= 1)
            {
                return false;
            }

            rawVersion = rest[1..closeBracket].Trim();
            string afterBracket = rest[(closeBracket + 1)..].Trim();
            if (afterBracket.StartsWith('-'))
            {
                releaseDate = afterBracket[1..].Trim();
            }
            else if (afterBracket.StartsWith('—') || afterBracket.StartsWith('–'))
            {
                releaseDate = afterBracket[1..].Trim();
            }
            else
            {
                releaseDate = afterBracket;
            }
        }
        else
        {
            int dashIndex = rest.IndexOf(" - ", StringComparison.Ordinal);
            if (dashIndex > 0)
            {
                rawVersion = rest[..dashIndex].Trim();
                releaseDate = rest[(dashIndex + 3)..].Trim();
            }
            else
            {
                int spaceIndex = rest.IndexOf(' ');
                rawVersion = spaceIndex > 0 ? rest[..spaceIndex].Trim() : rest;
                releaseDate = spaceIndex > 0 ? rest[(spaceIndex + 1)..].Trim().TrimStart('-', '–', '—').Trim() : string.Empty;
            }
        }

        string normalized = NormalizeVersion(rawVersion);
        if (!IsVersionLike(normalized))
        {
            return false;
        }

        version = normalized;
        return true;
    }

    private static bool TryParseSectionHeader(string trimmedLine, out string title, out ChangelogSectionKind kind)
    {
        title = string.Empty;
        kind = ChangelogSectionKind.Other;

        if (!trimmedLine.StartsWith("### ", StringComparison.Ordinal))
        {
            return false;
        }

        string raw = trimmedLine[4..].Trim();
        if (raw.Length == 0)
        {
            return false;
        }

        title = raw;
        kind = raw.ToLowerInvariant() switch
        {
            "added" => ChangelogSectionKind.Added,
            "changed" => ChangelogSectionKind.Changed,
            "fixed" => ChangelogSectionKind.Fixed,
            "removed" => ChangelogSectionKind.Removed,
            _ => ChangelogSectionKind.Other
        };
        return true;
    }

    private static bool TryParseBullet(string trimmedLine, out string text)
    {
        text = string.Empty;

        if ((trimmedLine.StartsWith("- ", StringComparison.Ordinal) ||
             trimmedLine.StartsWith("* ", StringComparison.Ordinal)) &&
            trimmedLine.Length > 2)
        {
            text = trimmedLine[2..].Trim();
            return text.Length > 0;
        }

        return false;
    }

    private static bool IsVersionLike(string value)
    {
        if (value.Length < 3)
        {
            return false;
        }

        if (!char.IsAsciiDigit(value[0]))
        {
            return false;
        }

        return value.Contains('.', StringComparison.Ordinal);
    }
}
