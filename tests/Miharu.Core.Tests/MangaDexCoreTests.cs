using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;

namespace Miharu.Core.Tests;

public sealed class MangaDexCoreTests
{
    private const string SampleMangaId = "32d76d19-8a05-4db0-9fc2-e0b0648fe9d0";
    private const string SampleChapterId = "4b7f2b9d-6a8f-4e15-9a21-6c8f3f72a811";

    [Fact]
    public void MangaDexUrlParser_ParsesChapterAndTitleUrlsAndRejectsInvalid()
    {
        Assert.True(MangaDexUrlParser.TryParse($"https://mangadex.org/chapter/{SampleChapterId}/3", out MangaDexUrlTarget? ch));
        Assert.NotNull(ch);
        Assert.Equal(MangaDexUrlKind.Chapter, ch.Kind);
        Assert.Equal(SampleChapterId, ch.Id);
        Assert.Equal($"https://mangadex.org/chapter/{SampleChapterId}", ch.CanonicalUrl);

        Assert.True(MangaDexUrlParser.TryParse($"https://mangadex.org/title/{SampleMangaId}/solo-leveling", out MangaDexUrlTarget? title));
        Assert.NotNull(title);
        Assert.Equal(MangaDexUrlKind.Manga, title.Kind);
        Assert.Equal(SampleMangaId, title.Id);
        Assert.Equal($"https://mangadex.org/title/{SampleMangaId}", title.CanonicalUrl);

        Assert.False(MangaDexUrlParser.TryParse("https://mangadex.org/title/not-a-guid", out _));
        Assert.False(MangaDexUrlParser.TryParse("https://example.com/chapter/" + SampleChapterId, out _));
    }

    [Fact]
    public void DownloadUrlClassifier_ClassifiesMangaDexCanonicalUrls()
    {
        Assert.True(DownloadUrlClassifier.TryClassify($"https://mangadex.org/chapter/{SampleChapterId}", out ClassifiedDownloadUrl? classified));
        Assert.NotNull(classified);
        Assert.Equal(DownloadSourceKind.MangaDex, classified.SourceKind);
        Assert.Equal(SampleChapterId, classified.ExternalItemId);
        Assert.Equal($"https://mangadex.org/chapter/{SampleChapterId}", classified.CanonicalUrl);
    }

    [Fact]
    public void MangaDexAtHomeServer_ResolvesDataAndDataSaverUrlsWithFallback()
    {
        var server = new MangaDexAtHomeServer(
            BaseUrl: "https://uploads.mangadex.org/",
            ChapterHash: "abc123hash",
            DataFiles: ["1-full.png", "2-full.png"],
            DataSaverFiles: ["1-saver.jpg", "2-saver.jpg"]);

        IReadOnlyList<string> originalUrls = server.ResolvePageUrls(MangaDexReadingQuality.Original);
        Assert.Equal(2, originalUrls.Count);
        Assert.Equal("https://uploads.mangadex.org/data/abc123hash/1-full.png", originalUrls[0]);

        IReadOnlyList<string> saverUrls = server.ResolvePageUrls(MangaDexReadingQuality.DataSaver);
        Assert.Equal(2, saverUrls.Count);
        Assert.Equal("https://uploads.mangadex.org/data-saver/abc123hash/1-saver.jpg", saverUrls[0]);

        // Fallback to data when dataSaver is empty
        var noSaverServer = new MangaDexAtHomeServer(
            BaseUrl: "https://uploads.mangadex.org",
            ChapterHash: "abc123hash",
            DataFiles: ["1-full.png"],
            DataSaverFiles: []);

        IReadOnlyList<string> fallbackUrls = noSaverServer.ResolvePageUrls(MangaDexReadingQuality.DataSaver);
        Assert.Single(fallbackUrls);
        Assert.Equal("https://uploads.mangadex.org/data/abc123hash/1-full.png", fallbackUrls[0]);
    }

    [Fact]
    public void MangaDexChapter_IdentifiesExternalOnlyAndFormatsLabels()
    {
        var externalChapter = new MangaDexChapter(
            Id: SampleChapterId,
            MangaId: SampleMangaId,
            Volume: "2",
            ChapterNumber: "14",
            Title: "Official Release",
            TranslatedLanguage: "en",
            ScanlationGroup: "MangaPlus",
            PageCount: 0,
            ExternalUrl: "https://mangaplus.shueisha.co.jp/viewer/123",
            PublishAtUtc: DateTimeOffset.UtcNow);

        Assert.True(externalChapter.IsExternalOnly);
        Assert.Equal("Vol. 2 Ch. 14", externalChapter.ShortChapterLabel);
        Assert.Equal("Vol. 2 Ch. 14 — Official Release", externalChapter.DisplayTitle);

        var readableOneshot = new MangaDexChapter(
            Id: SampleChapterId,
            MangaId: SampleMangaId,
            Volume: null,
            ChapterNumber: null,
            Title: null,
            TranslatedLanguage: "vi",
            ScanlationGroup: null,
            PageCount: 24,
            ExternalUrl: null,
            PublishAtUtc: DateTimeOffset.UtcNow);

        Assert.False(readableOneshot.IsExternalOnly);
        Assert.Equal("Oneshot", readableOneshot.ShortChapterLabel);
        Assert.Equal("Oneshot", readableOneshot.DisplayTitle);
    }

    [Fact]
    public void MangaDexLanguageAndRatingSanitization_NormalizesCleanly()
    {
        string[] langs = MangaDexLanguage.SanitizeCodes(["EN", "zh-hk", "invalid", "vi", "en"], allowEmptyForAll: true);
        Assert.Equal(["en", "zh", "vi"], langs);

        string[] emptyAllowed = MangaDexLanguage.SanitizeCodes([], allowEmptyForAll: true);
        Assert.Empty(emptyAllowed);

        string[] ratingsFallback = MangaDexContentRating.SanitizeRatings(["bogus"]);
        Assert.Equal(["safe", "suggestive"], ratingsFallback);
    }

    [Fact]
    public void MangaDexChapterDeduplicator_AppliesPriorityAndIgnoresInconsistentVolumeOnNumberedChapters()
    {
        DateTimeOffset tOld = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset tNew = tOld.AddDays(3);

        var chapters = new[]
        {
            // Chapter 15 with missing volume vs Vol. 2 (must deduplicate into one entry).
            new MangaDexChapter("c-15-vi", SampleMangaId, "2", "15", "VI Release", "vi", "GroupVI", 30, null, tNew),
            new MangaDexChapter("c-15-ext", SampleMangaId, "2", "15", "External", "en", "MangaPlus", 0, "https://example.com/15", tNew),
            new MangaDexChapter("c-15-missingvol", SampleMangaId, null, "15.0", "Short", "en", "GroupA", 18, null, tOld),
            new MangaDexChapter("c-15-best", SampleMangaId, "2", "015", "Full", "en", "GroupB", 24, null, tNew),
            // Chapter 12.50 vs 12.5 normalization with preferred scanlation group.
            new MangaDexChapter("c-12-a", SampleMangaId, "2", "12.50", "Bonus", "en", "GroupA", 10, null, tOld),
            new MangaDexChapter("c-12-pref", SampleMangaId, "2", "12.5", "Bonus", "en", "FavGroup", 10, null, tOld)
        };

        IReadOnlyList<MangaDexChapter> dedup = MangaDexChapterDeduplicator.Deduplicate(
            chapters,
            preferredLanguages: ["en", "vi"],
            preferredScanlationGroup: "FavGroup",
            ascending: true);

        Assert.Equal(2, dedup.Count);
        Assert.Equal("c-12-pref", dedup[0].Id);
        Assert.Equal("c-15-best", dedup[1].Id);
    }

    [Fact]
    public void MangaDexChapterDeduplicator_KeepsDistinctBlankChapterExtrasSeparate()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;

        var chapters = new[]
        {
            new MangaDexChapter("e-1", SampleMangaId, "1", null, "Author Afterword", "en", "GroupA", 4, null, now),
            new MangaDexChapter("e-2", SampleMangaId, "1", null, "Bonus Sketch", "en", "GroupA", 2, null, now),
            new MangaDexChapter("e-3", SampleMangaId, "2", null, "Author Afterword", "en", "GroupA", 6, null, now),
            new MangaDexChapter("o-1", SampleMangaId, null, "", null, "en", "GroupA", 30, null, now),
            new MangaDexChapter("o-2", SampleMangaId, "", null, "  ", "en", "GroupB", 34, null, now)
        };

        IReadOnlyList<MangaDexChapter> dedup = MangaDexChapterDeduplicator.Deduplicate(
            chapters,
            preferredLanguages: ["en"],
            ascending: true);

        // 3 distinct extras (different vol/title) + 1 deduplicated pure oneshot (o-2 wins on PageCount)
        Assert.Equal(4, dedup.Count);
        Assert.Contains(dedup, c => c.Id == "e-1");
        Assert.Contains(dedup, c => c.Id == "e-2");
        Assert.Contains(dedup, c => c.Id == "e-3");
        Assert.Contains(dedup, c => c.Id == "o-2");
        Assert.DoesNotContain(dedup, c => c.Id == "o-1");
    }

    [Fact]
    public void MangaDexStorageModels_ConvertAndComputeProgressAndUnreadCountsAccurately()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var manga = new MangaDexManga(SampleMangaId, "Dungeon Meshi", "Cooking dungeon.", "Ryoko Kui", "Ryoko Kui", "completed", "safe", 2014, "cover.jpg", []);
        var saved = MangaDexSavedMangaRecord.FromManga(manga, now, unreadCount: -5);

        Assert.Equal(0, saved.SafeUnreadCount);
        MangaDexManga roundTripped = saved.ToMangaDexManga();
        Assert.Equal(SampleMangaId, roundTripped.Id);
        Assert.Equal("cover.jpg", roundTripped.CoverFileName);

        var partial = new MangaDexReadingProgress(SampleMangaId, SampleChapterId, LastPageIndex: 5, TotalPages: 12, IsCompleted: false, now);
        Assert.Equal(0.5, partial.ProgressFraction, precision: 3);

        var done = partial with { IsCompleted = true };
        Assert.Equal(1.0, done.ProgressFraction);

        var chapters = new[]
        {
            new MangaDexChapter("c1-a", SampleMangaId, "1", "1", null, "en", "G1", 20, null, now),
            new MangaDexChapter("c1-b", SampleMangaId, "1", "1", null, "vi", "G2", 20, null, now),
            new MangaDexChapter("c2", SampleMangaId, "1", "2", null, "en", "G1", 20, null, now)
        };
        var progress = new Dictionary<string, MangaDexReadingProgress>
        {
            ["c1-b"] = new(SampleMangaId, "c1-b", 19, 20, true, now)
        };

        // c1-b (duplicate of Ch. 1) is marked read -> only Ch. 2 remains unread.
        int unread = MangaDexChapterDeduplicator.CountUnreadDeduplicatedChapters(chapters, progress, ["en", "vi"]);
        Assert.Equal(1, unread);
    }

    [Fact]
    public void MangaDexBrowseQuery_FiltersAndSortsOfflineSavedRecords()
    {
        DateTimeOffset t1 = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var records = new[]
        {
            new MangaDexSavedMangaRecord("m1", "Zebra Vol. 10", "Author A", null, null, null, "ongoing", "safe", 2020, null, t1, UnreadCount: 2),
            new MangaDexSavedMangaRecord("m2", "Zebra Vol. 2", "Author B", null, null, null, "completed", "suggestive", 2021, null, t1.AddDays(2), UnreadCount: 5),
            new MangaDexSavedMangaRecord("m3", "Alpha", "Author C", null, null, null, "ongoing", "erotica", 2022, null, t1.AddDays(1), UnreadCount: 0)
        };

        var ongoingSafe = new MangaDexBrowseQuery(Status: "ongoing", ContentRatings: ["safe", "suggestive"]);
        MangaDexSavedMangaRecord[] matched = records.Where(r => ongoingSafe.MatchesSavedRecord(r)).ToArray();
        Assert.Single(matched);
        Assert.Equal("m1", matched[0].MangaId);

        IReadOnlyList<MangaDexSavedMangaRecord> byTitleAsc = MangaDexBrowseQuery.SortSavedRecords(records, MangaDexSavedSortField.Title, Models.SortDirection.Ascending);
        Assert.Equal(["m3", "m2", "m1"], byTitleAsc.Select(static r => r.MangaId).ToArray());

        IReadOnlyList<MangaDexSavedMangaRecord> byUnreadDesc = MangaDexBrowseQuery.SortSavedRecords(records, MangaDexSavedSortField.UnreadCount, Models.SortDirection.Descending);
        Assert.Equal(["m2", "m1", "m3"], byUnreadDesc.Select(static r => r.MangaId).ToArray());

        IReadOnlyList<MangaDexSavedMangaRecord> bySavedDesc = MangaDexBrowseQuery.SortSavedRecords(records, MangaDexSavedSortField.SavedDate, Models.SortDirection.Descending);
        Assert.Equal(["m2", "m3", "m1"], bySavedDesc.Select(static r => r.MangaId).ToArray());
    }

    [Fact]
    public void MangaDexSortHelper_StatisticsCoversAndRelationships_FormatAndFallbackProperly()
    {
        // Relevance falls back to followedCount when TitleQuery is empty.
        Assert.Equal("followedCount", MangaDexBrowseSortField.Relevance.ToApiOrderKey(hasTitleQuery: false));
        Assert.Equal("relevance", MangaDexBrowseSortField.Relevance.ToApiOrderKey(hasTitleQuery: true));
        Assert.Equal("rating", MangaDexBrowseSortField.HighestRated.ToApiOrderKey(hasTitleQuery: false));
        Assert.Equal("createdAt", MangaDexBrowseSortField.RecentlyAdded.ToApiOrderKey(hasTitleQuery: false));
        Assert.Equal("latestUploadedChapter", MangaDexBrowseSortField.LatestUploaded.ToApiOrderKey(hasTitleQuery: false));

        // Tab defaults
        Assert.Equal(MangaDexBrowseSortField.LatestUploaded, MangaDexSortHelper.ResolveDefaultSortForTab(MangaDexBrowseTab.Browse, hasTitleQuery: false));
        Assert.Equal(MangaDexBrowseSortField.Relevance, MangaDexSortHelper.ResolveDefaultSortForTab(MangaDexBrowseTab.Browse, hasTitleQuery: true));
        Assert.Equal(MangaDexBrowseSortField.LatestUploaded, MangaDexSortHelper.ResolveDefaultSortForTab(MangaDexBrowseTab.Saved, hasTitleQuery: false));

        // Compact statistics
        Assert.Equal("9.32", new MangaDexMangaStatistics(SampleMangaId, 9.323, 321423).FormatRating());
        Assert.Equal("321.4K", MangaDexMangaStatistics.FormatCompactCount(321423));
        Assert.Equal("1.5M", MangaDexMangaStatistics.FormatCompactCount(1_500_000));
        Assert.Equal("842", MangaDexMangaStatistics.FormatCompactCount(842));

        // Relationship labels
        Assert.Equal("Side Story", MangaDexRelatedMangaLink.GetRelationshipDisplayLabel("side_story"));
        Assert.Equal("Spin-off", MangaDexRelatedMangaLink.GetRelationshipDisplayLabel("spin_off"));
        Assert.Equal("Prequel", MangaDexRelatedMangaLink.GetRelationshipDisplayLabel("prequel"));
        Assert.Equal("Sequel", MangaDexRelatedMangaLink.GetRelationshipDisplayLabel("sequel"));

        // Cover art URL builders
        var cover = new MangaDexCoverArt("cid", SampleMangaId, "3", "abc.jpg", "ja");
        Assert.Equal($"https://uploads.mangadex.org/covers/{SampleMangaId}/abc.jpg.256.jpg", cover.ThumbnailUrl);
        Assert.Equal($"https://uploads.mangadex.org/covers/{SampleMangaId}/abc.jpg.512.jpg", cover.MediumUrl);
        Assert.Equal($"https://uploads.mangadex.org/covers/{SampleMangaId}/abc.jpg", cover.OriginalUrl);
        Assert.Equal("Vol. 3", cover.VolumeLabel);
        Assert.Equal("JA", cover.LocaleDisplayLabel);
    }

    [Fact]
    public void MangaDexUrlParser_HandlesSubdomainsUppercaseGuidsAndQueryStrings()
    {
        string upperManga = SampleMangaId.ToUpperInvariant();
        Assert.True(MangaDexUrlParser.TryParse($"https://www.mangadex.org/title/{upperManga}/some-slug?tab=chapters", out MangaDexUrlTarget? title));
        Assert.NotNull(title);
        Assert.Equal(MangaDexUrlKind.Manga, title.Kind);
        Assert.Equal(SampleMangaId, title.Id);

        Assert.True(MangaDexUrlParser.TryParse($"mangadex.org/chapter/{SampleChapterId}?page=4", out MangaDexUrlTarget? ch));
        Assert.NotNull(ch);
        Assert.Equal(MangaDexUrlKind.Chapter, ch.Kind);
        Assert.Equal(SampleChapterId, ch.Id);

        Assert.False(MangaDexUrlParser.TryParse("https://mangadex.org/tag/391b0423-d847-456f-aff0-8b0cfc03066b", out _));
        Assert.False(MangaDexUrlParser.TryParse("not a url", out _));
    }

    [Fact]
    public void MangaDexUpdateAutoQueueSelector_DeduplicatesSkipsExternalCompletedQueuedAndRespectsBaseline()
    {
        DateTimeOffset savedAt = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

        var ch1En = new MangaDexChapter("ch-1-en", SampleMangaId, "1", "1", "Start", "en", "GroupA", 20, null, savedAt.AddDays(-5));
        var ch1Vi = new MangaDexChapter("ch-1-vi", SampleMangaId, "1", "1", "Start", "vi", "GroupB", 20, null, savedAt.AddDays(-4));
        var ch2CompletedAlt = new MangaDexChapter("ch-2-alt", SampleMangaId, "1", "2", "Second", "vi", "GroupB", 18, null, savedAt.AddDays(-3));
        var ch2En = new MangaDexChapter("ch-2-en", SampleMangaId, "1", "2", "Second", "en", "GroupA", 20, null, savedAt.AddDays(-2));
        var ch3External = new MangaDexChapter("ch-3-ext", SampleMangaId, "1", "3", "Ext", "en", "Official", 0, "https://example.com/ch3", savedAt.AddDays(1));
        var ch4Queued = new MangaDexChapter("ch-4-en", SampleMangaId, "1", "4", "Queued", "en", "GroupA", 22, null, savedAt.AddDays(2));
        var ch5New = new MangaDexChapter("ch-5-en", SampleMangaId, "1", "5", "Fresh", "en", "GroupA", 24, null, savedAt.AddDays(3));

        var progress = new Dictionary<string, MangaDexReadingProgress>(StringComparer.OrdinalIgnoreCase)
        {
            [ch2CompletedAlt.Id] = new MangaDexReadingProgress(SampleMangaId, ch2CompletedAlt.Id, 17, 18, IsCompleted: true, savedAt)
        };

        var chapters = new[] { ch1Vi, ch1En, ch2CompletedAlt, ch2En, ch3External, ch4Queued, ch5New };
        var queued = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ch4Queued.Id };

        // Download New mode (all unread, non-external, deduplicated, non-queued chapters)
        IReadOnlyList<MangaDexChapter> downloadNew = MangaDexUpdateAutoQueueSelector.SelectDownloadableChapters(
            chapters,
            progress,
            preferredLanguages: ["en", "vi"],
            isAlreadyInQueueOrCompleted: queued.Contains,
            onlyNewlyDiscovered: false);
        Assert.Equal(["ch-1-en", "ch-5-en"], downloadNew.Select(static c => c.Id).ToArray());

        // First-ever check baseline (only chapters published strictly after SavedAtUtc)
        IReadOnlyList<MangaDexChapter> firstCheck = MangaDexUpdateAutoQueueSelector.SelectDownloadableChapters(
            chapters,
            progress,
            preferredLanguages: ["en", "vi"],
            isAlreadyInQueueOrCompleted: queued.Contains,
            onlyNewlyDiscovered: true,
            firstCheckBaselineUtc: savedAt);
        Assert.Equal(["ch-5-en"], firstCheck.Select(static c => c.Id).ToArray());

        // Subsequent check (excludes previously cached chapter IDs even if cleared from Downloader queue)
        var previousCached = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ch1En.Id, ch5New.Id };
        IReadOnlyList<MangaDexChapter> subsequentCheck = MangaDexUpdateAutoQueueSelector.SelectDownloadableChapters(
            chapters,
            progress,
            preferredLanguages: ["en", "vi"],
            isAlreadyInQueueOrCompleted: _ => false,
            onlyNewlyDiscovered: true,
            previousCachedChapterIds: previousCached);
        Assert.Equal(["ch-4-en"], subsequentCheck.Select(static c => c.Id).ToArray());
    }
}
