using System.Text.Json;
using Miharu.Core.Models;
using Miharu.Desktop.Services;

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
}
