using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using Miharu.Core.Downloads;

namespace Miharu.Infrastructure.Downloads;

/// <summary>
/// Unified zero-reflection C# post-processing pipeline applying deterministic page naming,
/// optional <c>ComicInfo.xml</c> generation (<see cref="XmlWriter"/>), per-source subfolder
/// templates with collision disambiguation, and Store-mode (<see cref="CompressionLevel.NoCompression"/>)
/// <c>ZIP</c>/<c>CBZ</c> packaging.
/// </summary>
public sealed class DownloadPostProcessor : IDownloadPostProcessor
{
    private static readonly HashSet<string> SupportedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp", ".avif", ".jxl"
    };

    private static readonly XmlWriterSettings ComicInfoWriterSettings = new()
    {
        Indent = true,
        IndentChars = "  ",
        Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        CloseOutput = false
    };

    public static bool IsSupportedImageFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string ext = Path.GetExtension(path);
        return !string.IsNullOrEmpty(ext) && SupportedImageExtensions.Contains(ext);
    }

    public async Task<string> ProcessAsync(
        DownloadJob job,
        DownloadSourceExecutionResult executionResult,
        DownloadPostProcessOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(executionResult);
        ArgumentNullException.ThrowIfNull(options);

        cancellationToken.ThrowIfCancellationRequested();

        var validFiles = new List<DownloadStagedFile>(executionResult.StagedFiles.Count);
        foreach (DownloadStagedFile staged in executionResult.StagedFiles)
        {
            if (string.IsNullOrWhiteSpace(staged.StagedFilePath) || !File.Exists(staged.StagedFilePath))
            {
                continue;
            }

            if (!IsSupportedImageFile(staged.StagedFilePath))
            {
                continue;
            }

            var info = new FileInfo(staged.StagedFilePath);
            if (info.Length > 0)
            {
                validFiles.Add(staged);
            }
        }

        if (validFiles.Count == 0)
        {
            throw new InvalidOperationException("No valid downloaded image pages were found to package.");
        }

        string effectiveTitle = !string.IsNullOrWhiteSpace(executionResult.Title)
            ? executionResult.Title
            : job.Title;
        string? effectiveArtist = !string.IsNullOrWhiteSpace(executionResult.Artist)
            ? executionResult.Artist
            : job.Artist;
        IReadOnlyList<string> effectiveTags = executionResult.Tags.Count > 0
            ? executionResult.Tags
            : job.Tags;
        string? effectiveId = !string.IsNullOrWhiteSpace(executionResult.ExternalItemId)
            ? executionResult.ExternalItemId
            : job.ExternalItemId;
        string? effectiveChapter = !string.IsNullOrWhiteSpace(executionResult.ChapterLabel)
            ? executionResult.ChapterLabel
            : job.ChapterLabel;
        string effectiveSite = !string.IsNullOrWhiteSpace(executionResult.SiteName)
            ? executionResult.SiteName
            : (!string.IsNullOrWhiteSpace(job.SiteName)
                ? job.SiteName
                : DownloadUrlClassifier.GetSourceDisplayLabel(job.SourceKind));
        string? effectiveSummary = !string.IsNullOrWhiteSpace(executionResult.Summary)
            ? executionResult.Summary
            : job.Summary;

        var templateContext = new DownloadTemplateContext(
            Title: effectiveTitle,
            Artist: effectiveArtist,
            Id: effectiveId,
            Chapter: effectiveChapter,
            Site: effectiveSite);

        Directory.CreateDirectory(options.BaseDownloadDirectory);

        string resolvedBaseTarget = DownloadPathTemplateResolver.ResolveOutputPath(
            options.BaseDownloadDirectory,
            options.SubfolderPattern,
            templateContext);

        // Compute deterministic, collision-free destination filenames for all pages.
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mappedPages = new List<(string SourcePath, string TargetFileName)>(validFiles.Count);
        for (int i = 0; i < validFiles.Count; i++)
        {
            DownloadStagedFile staged = validFiles[i];
            string originalName = string.IsNullOrWhiteSpace(staged.OriginalFileName)
                ? Path.GetFileName(staged.StagedFilePath)
                : staged.OriginalFileName;

            string formattedName = DownloadPathTemplateResolver.FormatPageFileName(
                oneBasedPageIndex: i + 1,
                totalPages: validFiles.Count,
                originalFileName: originalName,
                format: options.FileNamingFormat,
                usedFileNames: usedNames);

            mappedPages.Add((staged.StagedFilePath, formattedName));
        }

        string? comicInfoXml = options.GenerateComicInfoXml
            ? BuildComicInfoXml(
                title: effectiveTitle,
                artist: effectiveArtist,
                tags: effectiveTags,
                pageCount: mappedPages.Count,
                webUrl: job.SourceUrl,
                summary: effectiveSummary)
            : null;

        string finalOutputPath;
        if (options.OutputFormat == DownloadOutputFormat.NoCompression)
        {
            finalOutputPath = await WriteUncompressedFolderAsync(
                resolvedBaseTarget,
                mappedPages,
                comicInfoXml,
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            string extension = options.OutputFormat == DownloadOutputFormat.Zip ? ".zip" : ".cbz";
            finalOutputPath = await WriteStoreArchiveAsync(
                resolvedBaseTarget + extension,
                mappedPages,
                comicInfoXml,
                cancellationToken).ConfigureAwait(false);
        }

        TryDeleteDirectory(job.WorkingDirectory);
        return finalOutputPath;
    }

    /// <summary>
    /// Generates a standards-compliant <c>ComicInfo.xml</c> string strictly via <see cref="XmlWriter"/>
    /// (zero <c>XmlSerializer</c> reflection).
    /// </summary>
    public static string BuildComicInfoXml(
        string title,
        string? artist,
        IReadOnlyList<string>? tags,
        int pageCount,
        string? webUrl,
        string? summary)
    {
        using var stream = new MemoryStream(1024);
        using (var writer = XmlWriter.Create(stream, ComicInfoWriterSettings))
        {
            writer.WriteStartDocument();
            writer.WriteStartElement("ComicInfo");

            if (!string.IsNullOrWhiteSpace(title))
            {
                writer.WriteElementString("Title", SanitizeXmlText(title.Trim()));
            }

            if (!string.IsNullOrWhiteSpace(artist))
            {
                string safeArtist = SanitizeXmlText(artist.Trim());
                writer.WriteElementString("Writer", safeArtist);
                writer.WriteElementString("Penciller", safeArtist);
            }

            if (tags is { Count: > 0 })
            {
                string joinedTags = string.Join(
                    ", ",
                    tags.Where(static t => !string.IsNullOrWhiteSpace(t))
                        .Select(static t => SanitizeXmlText(t.Trim()))
                        .Distinct(StringComparer.OrdinalIgnoreCase));

                if (!string.IsNullOrWhiteSpace(joinedTags))
                {
                    writer.WriteElementString("Tags", joinedTags);
                }
            }

            if (pageCount > 0)
            {
                writer.WriteElementString("PageCount", pageCount.ToString(CultureInfo.InvariantCulture));
            }

            if (!string.IsNullOrWhiteSpace(webUrl))
            {
                writer.WriteElementString("Web", SanitizeXmlText(webUrl.Trim()));
            }

            if (!string.IsNullOrWhiteSpace(summary))
            {
                writer.WriteElementString("Summary", SanitizeXmlText(summary.Trim()));
            }

            writer.WriteEndElement();
            writer.WriteEndDocument();
            writer.Flush();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    private static async Task<string> WriteUncompressedFolderAsync(
        string resolvedTargetDirectory,
        List<(string SourcePath, string TargetFileName)> mappedPages,
        string? comicInfoXml,
        CancellationToken cancellationToken)
    {
        string finalDir = DownloadPathTemplateResolver.ResolveUniqueDirectoryPath(resolvedTargetDirectory);
        Directory.CreateDirectory(finalDir);

        try
        {
            foreach ((string sourcePath, string targetFileName) in mappedPages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string destinationFile = Path.Combine(finalDir, targetFileName);
                await MoveOrCopyFileAsync(sourcePath, destinationFile, cancellationToken).ConfigureAwait(false);
            }

            if (!string.IsNullOrWhiteSpace(comicInfoXml))
            {
                string comicInfoPath = Path.Combine(finalDir, "ComicInfo.xml");
                await File.WriteAllTextAsync(comicInfoPath, comicInfoXml, new UTF8Encoding(false), cancellationToken)
                    .ConfigureAwait(false);
            }

            return finalDir;
        }
        catch
        {
            TryDeleteDirectory(finalDir);
            throw;
        }
    }

    private static async Task<string> WriteStoreArchiveAsync(
        string resolvedArchivePath,
        List<(string SourcePath, string TargetFileName)> mappedPages,
        string? comicInfoXml,
        CancellationToken cancellationToken)
    {
        string? parentDir = Path.GetDirectoryName(resolvedArchivePath);
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        string finalArchivePath = DownloadPathTemplateResolver.ResolveUniqueFilePath(resolvedArchivePath);
        string tempArchivePath = $"{finalArchivePath}.{Guid.NewGuid():N}.tmp";

        try
        {
            await using (var archiveStream = new FileStream(
                tempArchivePath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 64 * 1024,
                useAsync: true))
            using (var archive = new ZipArchive(archiveStream, ZipArchiveMode.Create, leaveOpen: false))
            {
                foreach ((string sourcePath, string targetFileName) in mappedPages)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ZipArchiveEntry entry = archive.CreateEntry(targetFileName, CompressionLevel.NoCompression);
                    await using Stream entryStream = entry.Open();
                    await using var sourceStream = new FileStream(
                        sourcePath,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.Read,
                        bufferSize: 64 * 1024,
                        useAsync: true);
                    await sourceStream.CopyToAsync(entryStream, cancellationToken).ConfigureAwait(false);
                }

                if (!string.IsNullOrWhiteSpace(comicInfoXml))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ZipArchiveEntry infoEntry = archive.CreateEntry("ComicInfo.xml", CompressionLevel.NoCompression);
                    await using Stream infoStream = infoEntry.Open();
                    byte[] xmlBytes = Encoding.UTF8.GetBytes(comicInfoXml);
                    await infoStream.WriteAsync(xmlBytes, cancellationToken).ConfigureAwait(false);
                }
            }

            var fileInfo = new FileInfo(tempArchivePath);
            if (!fileInfo.Exists || fileInfo.Length == 0)
            {
                throw new IOException("Generated archive file is empty.");
            }

            File.Move(tempArchivePath, finalArchivePath, overwrite: false);
            return finalArchivePath;
        }
        catch
        {
            TryDeleteFile(tempArchivePath);
            throw;
        }
    }

    private static async Task MoveOrCopyFileAsync(
        string sourcePath,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        try
        {
            File.Move(sourcePath, destinationPath, overwrite: false);
        }
        catch (IOException)
        {
            // Cross-volume move fallback: copy asynchronously then delete staging file.
            await using (var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true))
            await using (var dst = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
            {
                await src.CopyToAsync(dst, cancellationToken).ConfigureAwait(false);
            }

            TryDeleteFile(sourcePath);
        }
    }

    private static string SanitizeXmlText(string input)
    {
        var sb = new StringBuilder(input.Length);
        foreach (char ch in input)
        {
            if (XmlConvert.IsXmlChar(ch))
            {
                sb.Append(ch);
            }
        }

        return sb.ToString();
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }

    private static void TryDeleteDirectory(string? directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return;
        }

        try
        {
            if (Directory.Exists(directoryPath))
            {
                Directory.Delete(directoryPath, recursive: true);
            }
        }
        catch
        {
            // Ignore best-effort staging cleanup errors.
        }
    }
}
