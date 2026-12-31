using Miharu.Core.Models;
using Xunit;

namespace Miharu.Core.Tests;

public sealed class LaunchTargetClassifierTests
{
    [Theory]
    [InlineData(@"C:\Manga\Volume 1.cbz")]
    [InlineData(@"C:\Manga\Volume 1.ZIP")]
    [InlineData(@"C:\Manga\Volume 1.cbr")]
    [InlineData(@"C:\Manga\Volume 1.cb7")]
    [InlineData(@"C:\Manga\Artbook.pdf")]
    [InlineData("\"C:\\Manga\\Quoted Volume.cbz\"")]
    public void ClassifyLocalPath_SupportedFiles_ReturnsLocalFile(string path)
    {
        LaunchTargetKind kind = LaunchTargetClassifier.ClassifyLocalPath(
            path,
            fileExists: _ => true,
            directoryExists: _ => false,
            directoryHasImages: _ => false);

        Assert.Equal(LaunchTargetKind.LocalFile, kind);
    }

    [Fact]
    public void ClassifyLocalPath_ImageFolder_ReturnsLocalImageFolder()
    {
        LaunchTargetKind kind = LaunchTargetClassifier.ClassifyLocalPath(
            @"C:\Manga\Chapter 1\",
            fileExists: _ => false,
            directoryExists: _ => true,
            directoryHasImages: _ => true);

        Assert.Equal(LaunchTargetKind.LocalImageFolder, kind);
    }

    [Fact]
    public void ClassifyLocalPath_EmptyFolderOrUnsupportedFile_ReturnsUnsupported()
    {
        Assert.Equal(
            LaunchTargetKind.Unsupported,
            LaunchTargetClassifier.ClassifyLocalPath(
                @"C:\Manga\Empty",
                fileExists: _ => false,
                directoryExists: _ => true,
                directoryHasImages: _ => false));

        Assert.Equal(
            LaunchTargetKind.Unsupported,
            LaunchTargetClassifier.ClassifyLocalPath(
                @"C:\Manga\readme.txt",
                fileExists: _ => true,
                directoryExists: _ => false,
                directoryHasImages: _ => false));
    }

    [Theory]
    [InlineData("\"C:\\Manga\\Chapter 1\\\"", @"C:\Manga\Chapter 1")]
    [InlineData(@"C:\Manga\Chapter 1\", @"C:\Manga\Chapter 1")]
    [InlineData("C:\\Manga\\Volume 1.cbz\"", @"C:\Manga\Volume 1.cbz")]
    [InlineData("C:\\", "C:\\")]
    [InlineData("C:", "C:\\")]
    public void SanitizePathArgument_HandlesExplorerQuotesAndTrailingSeparators(string input, string expected)
    {
        Assert.Equal(expected, LaunchTargetClassifier.SanitizePathArgument(input));
    }

    [Fact]
    public void ClassifyArguments_MultiLineUrlsAndShortcutAndLocal_ClassifiesAllCleanly()
    {
        string[] args =
        [
            "--ignored-flag",
            @"C:\Manga\Vol1.cbz",
            "https://www.pixiv.net/artworks/12345678\r\nhttps://mangadex.org/title/550e8400-e29b-41d4-a716-446655440000\nhttps://hitomi.la/galleries/999999.html",
            @"C:\Links\Saved.url",
            "notes.txt"
        ];

        LaunchBatchClassification result = LaunchTargetClassifier.ClassifyArguments(
            args,
            fileExists: p => p.EndsWith(".cbz", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".url", StringComparison.OrdinalIgnoreCase),
            directoryExists: _ => false,
            directoryHasImages: _ => false,
            internetShortcutResolver: _ => "https://example.com/gallery/42");

        Assert.Single(result.LocalPaths);
        Assert.Equal(@"C:\Manga\Vol1.cbz", result.LocalPaths[0]);
        Assert.Equal(4, result.Urls.Count);
        Assert.Equal(1, result.UnsupportedCount);
    }

    [Fact]
    public void ClassifyArguments_BareFilename_IsNotMisclassifiedAsUrl()
    {
        LaunchBatchClassification result = LaunchTargetClassifier.ClassifyArguments(
            ["notes.txt", "archive.rar"],
            fileExists: _ => false,
            directoryExists: _ => false,
            directoryHasImages: _ => false);

        Assert.False(result.HasAnySupported);
        Assert.Equal(2, result.UnsupportedCount);
    }
}
