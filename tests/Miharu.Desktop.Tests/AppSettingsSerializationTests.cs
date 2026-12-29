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
}
