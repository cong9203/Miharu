using System.Text.Json;
using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;
using Miharu.Core.Models;
using Miharu.Desktop.Services;
using Miharu.ReadingEngine.Session;

namespace Miharu.Desktop.Tests;

public sealed class AppSettingsSerializationTests
{
    [Theory]
    [InlineData(BrowseViewMode.Large)]
    [InlineData(BrowseViewMode.Small)]
    [InlineData(BrowseViewMode.List)]
    public void AppSettingsJsonContext_RoundTripsBrowseViewMode(BrowseViewMode mode)
    {
        AppSettings original = AppSettings.CreateDefault() with { BrowseViewMode = mode };

        string json = JsonSerializer.Serialize(original, AppSettingsJsonContext.Default.AppSettings);
        Assert.Contains($"\"{mode}\"", json, StringComparison.Ordinal);

        AppSettings? deserialized = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
        Assert.NotNull(deserialized);
        Assert.Equal(mode, deserialized.Sanitize().BrowseViewMode);
    }

    [Fact]
    public async Task AppSettingsService_PersistsAndReloadsBrowseViewMode()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"miharu-settings-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, AppSettingsService.SettingsFileName);

        try
        {
            using (var writer = new AppSettingsService(settingsPath))
            {
                Assert.Equal(BrowseViewMode.Large, writer.Current.BrowseViewMode);
                writer.Update(s => s with { BrowseViewMode = BrowseViewMode.List });
                await writer.FlushAsync();
            }

            using var reader = new AppSettingsService(settingsPath);
            Assert.Equal(BrowseViewMode.List, reader.Current.BrowseViewMode);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void AppSettings_Sanitize_ClampsInvalidBrowseViewModeToLarge()
    {
        AppSettings invalid = AppSettings.CreateDefault() with { BrowseViewMode = (BrowseViewMode)999 };
        Assert.Equal(BrowseViewMode.Large, invalid.Sanitize().BrowseViewMode);
    }

    [Fact]
    public void AppSettingsJsonContext_RoundTripsBrief18GeneralReaderAndRamCacheSettings()
    {
        AppSettings original = AppSettings.CreateDefault() with
        {
            StartMaximized = true,
            StartDirectlyInLastReading = true,
            StartInLastReadingLibraryOnly = true,
            DefaultAutoCropWhiteMargins = true,
            StartReadingInFullscreen = true,
            ReaderRamCacheLimitMb = 1024
        };

        string json = JsonSerializer.Serialize(original, AppSettingsJsonContext.Default.AppSettings);
        AppSettings? deserialized = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
        Assert.NotNull(deserialized);

        AppSettings sanitized = deserialized.Sanitize();
        Assert.True(sanitized.StartMaximized);
        Assert.True(sanitized.StartDirectlyInLastReading);
        Assert.True(sanitized.StartInLastReadingLibraryOnly);
        Assert.True(sanitized.DefaultAutoCropWhiteMargins);
        Assert.True(sanitized.StartReadingInFullscreen);
        Assert.Equal(1024, sanitized.ReaderRamCacheLimitMb);
    }

    [Fact]
    public void AppSettings_SanitizeAndReset_HandlesSupportedRamLimitsAndResetsNewDefaults()
    {
        foreach (int validLimit in new[] { 128, 256, 512, 1024 })
        {
            AppSettings s = AppSettings.CreateDefault() with { ReaderRamCacheLimitMb = validLimit };
            Assert.Equal(validLimit, s.Sanitize().ReaderRamCacheLimitMb);
        }

        AppSettings unsupported = AppSettings.CreateDefault() with { ReaderRamCacheLimitMb = 999 };
        Assert.Equal(256, unsupported.Sanitize().ReaderRamCacheLimitMb);

        AppSettings defaults = AppSettings.CreateDefault();
        Assert.False(defaults.StartMaximized);
        Assert.False(defaults.StartDirectlyInLastReading);
        Assert.False(defaults.StartInLastReadingLibraryOnly);
        Assert.False(defaults.DefaultAutoCropWhiteMargins);
        Assert.False(defaults.StartReadingInFullscreen);
        Assert.Equal(256, defaults.ReaderRamCacheLimitMb);
    }

    [Fact]
    public void DesktopAssembly_HasMiharuAssemblyNameAndExposesInternalsToTests()
    {
        Assert.Equal("Miharu", typeof(App).Assembly.GetName().Name);
        Assert.Equal("Miharu", typeof(Program).Assembly.GetName().Name);
        Assert.Equal("Miharu.Desktop", typeof(App).Namespace);
    }

    [Fact]
    public void AppSettingsJsonContext_RoundTripsBrief19DownloaderAndPerSourceRules()
    {
        AppSettings original = AppSettings.CreateDefault() with
        {
            DownloadDirectory = @"D:\Comics\Downloads",
            DownloadFileNamingFormat = DownloadFileNamingFormat.NumberPlusOriginal,
            DownloadGenerateComicInfoXml = false,
            DownloadMaxConcurrent = 6,
            PixivDownloadRule = new DownloadSourceRule(DownloadOutputFormat.Cbz, "{Artist}/{Title}"),
            MangaDexDownloadRule = new DownloadSourceRule(DownloadOutputFormat.Zip, "{Title}/Ch {Chapter}"),
            HitomiDownloadRule = new DownloadSourceRule(DownloadOutputFormat.NoCompression, "{Id} - {Title}"),
            OtherDownloadRule = new DownloadSourceRule(DownloadOutputFormat.Cbz, "{Site}/{Artist}/{Title}")
        };

        string json = JsonSerializer.Serialize(original, AppSettingsJsonContext.Default.AppSettings);
        Assert.Contains("\"NumberPlusOriginal\"", json, StringComparison.Ordinal);
        Assert.Contains("\"Cbz\"", json, StringComparison.Ordinal);
        Assert.Contains("\"Zip\"", json, StringComparison.Ordinal);

        AppSettings? deserialized = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
        Assert.NotNull(deserialized);

        AppSettings sanitized = deserialized.Sanitize();
        Assert.Equal(@"D:\Comics\Downloads", sanitized.DownloadDirectory);
        Assert.Equal(DownloadFileNamingFormat.NumberPlusOriginal, sanitized.DownloadFileNamingFormat);
        Assert.False(sanitized.DownloadGenerateComicInfoXml);
        Assert.Equal(6, sanitized.DownloadMaxConcurrent);
        Assert.Equal(new DownloadSourceRule(DownloadOutputFormat.Cbz, "{Artist}/{Title}"), sanitized.PixivDownloadRule);
        Assert.Equal(new DownloadSourceRule(DownloadOutputFormat.Zip, "{Title}/Ch {Chapter}"), sanitized.MangaDexDownloadRule);
        Assert.Equal(new DownloadSourceRule(DownloadOutputFormat.NoCompression, "{Id} - {Title}"), sanitized.HitomiDownloadRule);
        Assert.Equal(new DownloadSourceRule(DownloadOutputFormat.Cbz, "{Site}/{Artist}/{Title}"), sanitized.OtherDownloadRule);
    }

    [Fact]
    public void AppSettings_SanitizeAndReset_ClampsDownloaderBoundsAndRestoresPerSourceDefaults()
    {
        AppSettings outOfRange = AppSettings.CreateDefault() with
        {
            DownloadDirectory = "   ",
            DownloadFileNamingFormat = (DownloadFileNamingFormat)99,
            DownloadMaxConcurrent = 99,
            PixivDownloadRule = new DownloadSourceRule((DownloadOutputFormat)99, "   "),
            HitomiDownloadRule = new DownloadSourceRule(DownloadOutputFormat.Zip, "")
        };

        AppSettings sanitized = outOfRange.Sanitize();
        Assert.False(string.IsNullOrWhiteSpace(sanitized.DownloadDirectory));
        Assert.Equal(DownloadFileNamingFormat.Number, sanitized.DownloadFileNamingFormat);
        Assert.Equal(8, sanitized.DownloadMaxConcurrent);
        Assert.Equal(DownloadPathTemplateResolver.GetDefaultRule(DownloadSourceKind.Pixiv), sanitized.PixivDownloadRule);
        Assert.Equal(DownloadOutputFormat.Zip, sanitized.HitomiDownloadRule.OutputFormat);
        Assert.Equal(DownloadPathTemplateResolver.DefaultHitomiPattern, sanitized.HitomiDownloadRule.SubfolderPattern);

        AppSettings tooLow = AppSettings.CreateDefault() with { DownloadMaxConcurrent = 0 };
        Assert.Equal(1, tooLow.Sanitize().DownloadMaxConcurrent);

        AppSettings defaults = AppSettings.CreateDefault();
        Assert.Equal(2, defaults.DownloadMaxConcurrent);
        Assert.True(defaults.DownloadGenerateComicInfoXml);
        Assert.Equal(DownloadPathTemplateResolver.DefaultPixivPattern, defaults.PixivDownloadRule.SubfolderPattern);
        Assert.Equal(DownloadPathTemplateResolver.DefaultMangaDexPattern, defaults.MangaDexDownloadRule.SubfolderPattern);
        Assert.Equal(DownloadPathTemplateResolver.DefaultHitomiPattern, defaults.HitomiDownloadRule.SubfolderPattern);
        Assert.Equal(DownloadPathTemplateResolver.DefaultOtherPattern, defaults.OtherDownloadRule.SubfolderPattern);
    }

    [Fact]
    public void AppSettingsJsonContext_RoundTripsBrief20OnlineSourcesAndMangaDexSettings()
    {
        AppSettings original = AppSettings.CreateDefault() with
        {
            ShowPixivInSidebar = false,
            ShowMangaDexInSidebar = true,
            MangaDexChapterLanguages = ["en", "ja", "ko"],
            MangaDexContentRatings = ["safe", "suggestive", "erotica"],
            MangaDexReadingQuality = MangaDexReadingQuality.DataSaver,
            MangaDexPreloadNextPages = 4
        };

        string json = JsonSerializer.Serialize(original, AppSettingsJsonContext.Default.AppSettings);
        Assert.Contains("\"DataSaver\"", json, StringComparison.Ordinal);

        AppSettings? deserialized = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
        Assert.NotNull(deserialized);

        AppSettings sanitized = deserialized.Sanitize();
        Assert.False(sanitized.ShowPixivInSidebar);
        Assert.True(sanitized.ShowMangaDexInSidebar);
        Assert.Equal(["en", "ja", "ko"], sanitized.MangaDexChapterLanguages);
        Assert.Equal(["safe", "suggestive", "erotica"], sanitized.MangaDexContentRatings);
        Assert.Equal(MangaDexReadingQuality.DataSaver, sanitized.MangaDexReadingQuality);
        Assert.Equal(4, sanitized.MangaDexPreloadNextPages);
        Assert.Equal(original.Sanitize(), sanitized);
    }

    [Fact]
    public void AppSettings_SanitizeAndReset_ClampsMangaDexBoundsAndRestoresOnlineSourceDefaults()
    {
        AppSettings outOfRange = AppSettings.CreateDefault() with
        {
            MangaDexChapterLanguages = ["EN", "invalid", "vi"],
            MangaDexContentRatings = ["not-valid"],
            MangaDexReadingQuality = (MangaDexReadingQuality)99,
            MangaDexPreloadNextPages = 99
        };

        AppSettings sanitized = outOfRange.Sanitize();
        Assert.Equal(["en", "vi"], sanitized.MangaDexChapterLanguages);
        Assert.Equal(["safe", "suggestive"], sanitized.MangaDexContentRatings);
        Assert.Equal(MangaDexReadingQuality.Original, sanitized.MangaDexReadingQuality);
        Assert.Equal(4, sanitized.MangaDexPreloadNextPages);

        AppSettings defaults = AppSettings.CreateDefault();
        Assert.True(defaults.ShowPixivInSidebar);
        Assert.True(defaults.ShowMangaDexInSidebar);
        Assert.Equal(["en", "vi"], defaults.MangaDexChapterLanguages);
        Assert.Equal(["safe", "suggestive"], defaults.MangaDexContentRatings);
        Assert.Equal(MangaDexReadingQuality.Original, defaults.MangaDexReadingQuality);
        Assert.Equal(2, defaults.MangaDexPreloadNextPages);
    }

    [Theory]
    [InlineData(ChapterTransitionMode.Interstitial)]
    [InlineData(ChapterTransitionMode.Seamless)]
    public void AppSettingsJsonContext_RoundTripsChapterTransitionMode(ChapterTransitionMode mode)
    {
        AppSettings original = AppSettings.CreateDefault() with { DefaultChapterTransition = mode };
        string json = JsonSerializer.Serialize(original, AppSettingsJsonContext.Default.AppSettings);
        Assert.Contains($"\"{mode}\"", json, StringComparison.Ordinal);

        AppSettings? deserialized = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
        Assert.NotNull(deserialized);
        Assert.Equal(mode, deserialized.Sanitize().DefaultChapterTransition);
    }

    [Fact]
    public void AppSettingsJsonContext_RoundTripsBrief25AutoWatchAndComicInfoSyncDefaults()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        Assert.True(defaults.AutoWatchLibraryFolders);
        Assert.False(defaults.SyncMetadataToComicInfoXml);

        AppSettings modified = defaults with
        {
            AutoWatchLibraryFolders = false,
            SyncMetadataToComicInfoXml = true
        };

        Assert.NotEqual(defaults, modified);

        string json = JsonSerializer.Serialize(modified, AppSettingsJsonContext.Default.AppSettings);
        AppSettings? deserialized = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
        Assert.NotNull(deserialized);

        AppSettings sanitized = deserialized.Sanitize();
        Assert.False(sanitized.AutoWatchLibraryFolders);
        Assert.True(sanitized.SyncMetadataToComicInfoXml);
    }

    [Fact]
    public void AppSettingsJsonContext_RoundTripsBrief26MangaDexAutoDownloadUpdatesDefault()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        Assert.True(defaults.MangaDexAutoDownloadUpdates);

        AppSettings modified = defaults with { MangaDexAutoDownloadUpdates = false };
        Assert.NotEqual(defaults, modified);

        string json = JsonSerializer.Serialize(modified, AppSettingsJsonContext.Default.AppSettings);
        AppSettings? deserialized = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
        Assert.NotNull(deserialized);

        Assert.False(deserialized.Sanitize().MangaDexAutoDownloadUpdates);
    }

    [Theory]
    [InlineData(PageTransitionMode.Default)]
    [InlineData(PageTransitionMode.Smooth)]
    public void AppSettingsJsonContext_RoundTripsPageTransitionMode(PageTransitionMode mode)
    {
        AppSettings original = AppSettings.CreateDefault() with { DefaultPageTransition = mode };
        string json = JsonSerializer.Serialize(original, AppSettingsJsonContext.Default.AppSettings);
        Assert.Contains($"\"{mode}\"", json, StringComparison.Ordinal);

        AppSettings? deserialized = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
        Assert.NotNull(deserialized);
        Assert.Equal(mode, deserialized.Sanitize().DefaultPageTransition);
    }

    [Fact]
    public void AppSettings_Sanitize_PreservesOriginalFitModeAndDefaultsMissingPageTransition()
    {
        AppSettings withOriginal = AppSettings.CreateDefault() with
        {
            DefaultFitMode = Miharu.ReadingEngine.Layout.FitMode.Original,
            DefaultPageTransition = (PageTransitionMode)999
        };

        AppSettings sanitized = withOriginal.Sanitize();
        Assert.Equal(Miharu.ReadingEngine.Layout.FitMode.Original, sanitized.DefaultFitMode);
        Assert.Equal(PageTransitionMode.Default, sanitized.DefaultPageTransition);

        const string legacyJson = """{"ThemeMode":"Dark"}""";
        AppSettings? legacy = JsonSerializer.Deserialize(legacyJson, AppSettingsJsonContext.Default.AppSettings);
        Assert.NotNull(legacy);
        Assert.Equal(PageTransitionMode.Default, legacy.Sanitize().DefaultPageTransition);
    }
}
