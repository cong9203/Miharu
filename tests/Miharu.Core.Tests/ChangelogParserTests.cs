using Miharu.Core.Formatting;
using Miharu.Core.Models;

namespace Miharu.Core.Tests;

public sealed class ChangelogParserTests
{
    private const string SampleChangelog = """
        # Changelog

        All notable changes to Miharu are documented in this file.

        ## [0.7.0] - Unreleased

        ### Added
        - Added an in-app Release Notes viewer in Settings.

        ### Changed
        - Streamlined the update flow.
        - Minor UI and layout polish.

        ### Fixed
        - Fixed the Pixiv Feed dropdown clipping.

        ### Removed
        - Removed a redundant button.

        ## [0.6.5] - 2027-01-01

        ### Added
        - Added Pixiv Recommended feed.

        ### Fixed
        - Fixed uneven text rendering on 1080p displays.
          Wrapped continuation line included.

        **Full Changelog**: https://github.com/cong9203/Miharu/compare/v0.6.0...v0.6.5

        ## [0.6.0] - 2026-12-31

        ### Added
        - Added single-instance startup forwarding.
        """;

    [Fact]
    public void ParseDocument_ParsesAllStandardSectionsAndSkipsFullChangelogLink()
    {
        IReadOnlyList<ChangelogRelease> releases = ChangelogParser.ParseDocument(SampleChangelog);

        Assert.Equal(3, releases.Count);

        ChangelogRelease latest = releases[0];
        Assert.Equal("0.7.0", latest.Version);
        Assert.Equal("Unreleased", latest.ReleaseDate);
        Assert.Equal(4, latest.Sections.Count);
        Assert.Equal(ChangelogSectionKind.Added, latest.Sections[0].Kind);
        Assert.Equal("Added an in-app Release Notes viewer in Settings.", latest.Sections[0].Items[0]);
        Assert.Equal(ChangelogSectionKind.Changed, latest.Sections[1].Kind);
        Assert.Equal(2, latest.Sections[1].Items.Count);
        Assert.Equal(ChangelogSectionKind.Fixed, latest.Sections[2].Kind);
        Assert.Equal(ChangelogSectionKind.Removed, latest.Sections[3].Kind);

        ChangelogRelease previous = releases[1];
        Assert.Equal("0.6.5", previous.Version);
        Assert.Equal("2027-01-01", previous.ReleaseDate);
        Assert.Equal(2, previous.Sections.Count);
        Assert.Equal(
            "Fixed uneven text rendering on 1080p displays. Wrapped continuation line included.",
            previous.Sections[1].Items[0]);
        Assert.DoesNotContain(
            previous.Sections.SelectMany(s => s.Items),
            item => item.Contains("Full Changelog", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SelectCurrentAndPrevious_ReturnsAtMostTwoReleasesAndHandlesVersionNormalization()
    {
        IReadOnlyList<ChangelogRelease> releases = ChangelogParser.ParseDocument(SampleChangelog);

        IReadOnlyList<ChangelogRelease> matchedWithPrefix = ChangelogParser.SelectCurrentAndPrevious(releases, "v0.6.5+abc123");
        Assert.Equal(["0.6.5", "0.6.0"], matchedWithPrefix.Select(r => r.Version).ToArray());

        // Last entry returns only itself (1 item).
        IReadOnlyList<ChangelogRelease> oldestOnly = ChangelogParser.SelectCurrentAndPrevious(releases, "0.6.0");
        Assert.Equal(["0.6.0"], oldestOnly.Select(r => r.Version).ToArray());

        // Unknown / dev version falls back to latest + 1 previous.
        IReadOnlyList<ChangelogRelease> devFallback = ChangelogParser.SelectCurrentAndPrevious(releases, "0.9.9-dev");
        Assert.Equal(["0.7.0", "0.6.5"], devFallback.Select(r => r.Version).ToArray());
    }

    [Fact]
    public void ParseDocument_HandlesEmptyAndMalformedHeadersSafely()
    {
        Assert.Empty(ChangelogParser.ParseDocument(null));
        Assert.Empty(ChangelogParser.ParseDocument("   \n\t  "));

        const string malformed = """
            ## Not A Version Header
            - ignored bullet
            ## [unclosed
            ### Added
            - also ignored
            ## [] - 2027-01-01
            ## [1.2.3] - 2027-01-02
            ### Added
            - Valid item
            ### EmptySection
            """;

        IReadOnlyList<ChangelogRelease> releases = ChangelogParser.ParseDocument(malformed);
        Assert.Single(releases);
        Assert.Equal("1.2.3", releases[0].Version);
        Assert.Single(releases[0].Sections);
        Assert.Equal("Valid item", releases[0].Sections[0].Items[0]);
    }

    [Fact]
    public void ParseSingleRelease_SupportsHeadedBodyOnlyBulletsAndProseNotes()
    {
        const string bodyOnly = """
            ### Added
            - New feature A

            ### Fixed
            - Bug fix B

            **Full Changelog**: https://github.com/cong9203/Miharu/compare/v0.6.5...v0.7.0
            """;

        ChangelogRelease? parsedBodyOnly = ChangelogParser.ParseSingleRelease("v0.7.0", "2027-01-05", bodyOnly);
        Assert.NotNull(parsedBodyOnly);
        Assert.Equal("0.7.0", parsedBodyOnly.Version);
        Assert.Equal("2027-01-05", parsedBodyOnly.ReleaseDate);
        Assert.Equal(2, parsedBodyOnly.Sections.Count);
        Assert.Equal(ChangelogSectionKind.Added, parsedBodyOnly.Sections[0].Kind);
        Assert.Equal(ChangelogSectionKind.Fixed, parsedBodyOnly.Sections[1].Kind);

        ChangelogRelease? parsedBullets = ChangelogParser.ParseSingleRelease("v0.7.1", null, "- Quick patch\n* Second fix");
        Assert.NotNull(parsedBullets);
        Assert.Single(parsedBullets.Sections);
        Assert.Equal(2, parsedBullets.Sections[0].Items.Count);

        ChangelogRelease? parsedProse = ChangelogParser.ParseSingleRelease("0.7.2", null, "Maintenance release with stability fixes.");
        Assert.NotNull(parsedProse);
        Assert.Single(parsedProse.Sections);
        Assert.Equal("Notes", parsedProse.Sections[0].Title);
        Assert.Equal("Maintenance release with stability fixes.", parsedProse.Sections[0].Items[0]);

        Assert.Null(ChangelogParser.ParseSingleRelease("0.7.2", null, "   "));
    }
}
