using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Infrastructure.Archives;

namespace Miharu.Infrastructure.Metadata;

/// <summary>
/// Atomically writes editable series metadata back to <c>ComicInfo.xml</c> for both
/// dedicated series directories and standalone <c>.cbz</c>/<c>.zip</c> archives, preserving
/// all unknown XML elements and never corrupting originals on lock/failure.
/// </summary>
public sealed class ComicInfoXmlWriter : IComicInfoWriter
{
    private const string ComicInfoFileName = "ComicInfo.xml";
    private const long MaxExistingXmlChars = 2_000_000;
    private const long MaxExistingXmlBytes = 4L * 1024L * 1024L;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly XmlReaderSettings SafeReaderSettings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = MaxExistingXmlChars,
        MaxCharactersFromEntities = 0,
        IgnoreComments = false,
        IgnoreWhitespace = false,
        CloseInput = false
    };

    private static readonly XmlWriterSettings PrettyWriterSettings = new()
    {
        Encoding = Utf8NoBom,
        Indent = true,
        IndentChars = "  ",
        NewLineChars = "\n",
        NewLineHandling = NewLineHandling.Replace,
        OmitXmlDeclaration = false
    };

    private readonly Action<string, Exception>? _logError;

    public ComicInfoXmlWriter(Action<string, Exception>? logError = null)
    {
        _logError = logError;
    }

    /// <inheritdoc />
    public Task<ComicInfoBatchWriteResult> WriteSeriesMetadataAsync(
        IReadOnlyList<ComicInfoWriteTarget> targets,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(targets);

        return Task.Run(() =>
        {
            var results = new List<ComicInfoWriteItemResult>(targets.Count);
            foreach (ComicInfoWriteTarget target in targets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                results.Add(WriteSingleTarget(target, cancellationToken));
            }

            return new ComicInfoBatchWriteResult(results);
        }, cancellationToken);
    }

    /// <summary>
    /// Merges editable <see cref="Series"/> fields into an existing <c>ComicInfo.xml</c> string
    /// (or builds a fresh document when <paramref name="existingXml"/> is null/empty/malformed),
    /// preserving all unknown XML elements and root attributes/namespaces.
    /// </summary>
    public static string MergeXml(string? existingXml, Series series)
    {
        ArgumentNullException.ThrowIfNull(series);

        XDocument document = ParseOrCreateDocument(existingXml);
        XElement root = document.Root!;
        XNamespace ns = root.Name.Namespace;

        SetOrRemoveElement(root, ns, "Title", NormalizeOptional(series.Title));
        SetOrRemoveElement(root, ns, "Series", NormalizeOptional(series.SeriesName));
        SetOrRemoveElement(root, ns, "Writer", NormalizeOptional(series.Author));
        SetOrRemoveElement(
            root,
            ns,
            "Year",
            series.Year.HasValue ? series.Year.Value.ToString(CultureInfo.InvariantCulture) : null);
        SetOrRemoveElement(root, ns, "Tags", NormalizeOptional(series.Tags));
        SetOrRemoveElement(root, ns, "Characters", NormalizeOptional(series.Characters));

        document.Declaration = new XDeclaration("1.0", "utf-8", null);

        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, PrettyWriterSettings))
        {
            document.Save(writer);
        }

        return Utf8NoBom.GetString(stream.ToArray());
    }

    /// <summary>
    /// Atomically writes or updates <c>ComicInfo.xml</c> directly inside a dedicated series directory.
    /// </summary>
    public static void WriteToDirectory(string seriesDirectoryPath, Series series)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(seriesDirectoryPath);
        ArgumentNullException.ThrowIfNull(series);

        string targetPath = Path.Combine(seriesDirectoryPath, ComicInfoFileName);
        string? existingXml = null;
        if (File.Exists(targetPath))
        {
            existingXml = File.ReadAllText(targetPath, Encoding.UTF8);
        }

        string mergedXml = MergeXml(existingXml, series);
        string tempPath = Path.Combine(seriesDirectoryPath, $"{ComicInfoFileName}.{Guid.NewGuid():N}.miharu.tmp");

        try
        {
            File.WriteAllText(tempPath, mergedXml, Utf8NoBom);
            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            TryDeleteFile(tempPath);
        }
    }

    /// <summary>
    /// Atomically rewrites a standalone <c>.cbz</c>/<c>.zip</c> archive via a sibling <c>.miharu.tmp</c> file,
    /// preserving all existing entries and updating/inserting <c>ComicInfo.xml</c> case-insensitively.
    /// </summary>
    public static void WriteToArchive(string archivePath, Series series, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        ArgumentNullException.ThrowIfNull(series);

        string fullArchivePath = Path.GetFullPath(archivePath);
        string parentDir = Path.GetDirectoryName(fullArchivePath)
            ?? throw new IOException($"Cannot determine directory for '{fullArchivePath}'.");
        string tempPath = Path.Combine(
            parentDir,
            $"{Path.GetFileName(fullArchivePath)}.{Guid.NewGuid():N}.miharu.tmp");

        try
        {
            using (var sourceStream = new FileStream(fullArchivePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var sourceArchive = new ZipArchive(sourceStream, ZipArchiveMode.Read, leaveOpen: false))
            {
                ArchiveSecurityOptions securityOptions = ArchiveSecurityOptions.Default;
                ArchiveSecurityGuard.ValidateEntryCount(sourceArchive.Entries.Count, securityOptions);
                foreach (ZipArchiveEntry validationEntry in sourceArchive.Entries)
                {
                    ArchiveSecurityGuard.ValidateEntryPath(validationEntry.FullName);
                }

                string? existingXml = null;
                ZipArchiveEntry? existingComicInfo = sourceArchive.Entries.FirstOrDefault(
                    static e => IsRootComicInfoEntry(e.FullName));
                if (existingComicInfo is not null)
                {
                    ArchiveSecurityGuard.ValidateEntrySize(existingComicInfo, MaxExistingXmlBytes, securityOptions);
                    using Stream entryStream = existingComicInfo.Open();
                    using var boundedStream = new BoundedReadStream(entryStream, MaxExistingXmlBytes, existingComicInfo.FullName);
                    using var reader = new StreamReader(boundedStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                    existingXml = reader.ReadToEnd();
                }

                string mergedXml = MergeXml(existingXml, series);

                using (var destStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var destArchive = new ZipArchive(destStream, ZipArchiveMode.Create, leaveOpen: false))
                {
                    foreach (ZipArchiveEntry entry in sourceArchive.Entries)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        if (IsRootComicInfoEntry(entry.FullName))
                        {
                            continue;
                        }

                        // Preserve directory entries verbatim.
                        if (string.IsNullOrEmpty(entry.Name) &&
                            (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')))
                        {
                            ZipArchiveEntry dirEntry = destArchive.CreateEntry(entry.FullName, CompressionLevel.NoCompression);
                            dirEntry.LastWriteTime = entry.LastWriteTime;
                            continue;
                        }

                        ArchiveSecurityGuard.ValidateEntrySize(entry, securityOptions.MaxEntryUncompressedBytes, securityOptions);

                        // Preserve Store vs Deflate without re-encoding already-compressed images.
                        CompressionLevel level = ShouldStoreUncompressed(entry)
                            ? CompressionLevel.NoCompression
                            : CompressionLevel.Optimal;

                        ZipArchiveEntry copiedEntry = destArchive.CreateEntry(entry.FullName, level);
                        copiedEntry.LastWriteTime = entry.LastWriteTime;

                        using Stream srcEntryStream = entry.Open();
                        using var boundedSrc = new BoundedReadStream(srcEntryStream, securityOptions.MaxEntryUncompressedBytes, entry.FullName);
                        using Stream dstEntryStream = copiedEntry.Open();
                        boundedSrc.CopyTo(dstEntryStream);
                    }

                    ZipArchiveEntry infoEntry = destArchive.CreateEntry(ComicInfoFileName, CompressionLevel.Optimal);
                    infoEntry.LastWriteTime = DateTimeOffset.Now;
                    using (Stream infoStream = infoEntry.Open())
                    {
                        byte[] xmlBytes = Utf8NoBom.GetBytes(mergedXml);
                        infoStream.Write(xmlBytes, 0, xmlBytes.Length);
                    }
                }
            }

            File.Move(tempPath, fullArchivePath, overwrite: true);
        }
        finally
        {
            TryDeleteFile(tempPath);
        }
    }

    private ComicInfoWriteItemResult WriteSingleTarget(ComicInfoWriteTarget target, CancellationToken cancellationToken)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(target.SeriesTargetPath))
            {
                return new ComicInfoWriteItemResult(
                    target.Series.Id,
                    target.Series.Title,
                    ComicInfoWriteItemStatus.SkippedMissingPath,
                    Message: "Series path is empty.");
            }

            string fullTargetPath = Path.GetFullPath(target.SeriesTargetPath);

            // Case 1: Target path is directly a file (standalone archive or PDF).
            if (File.Exists(fullTargetPath))
            {
                return WriteStandaloneFile(target.Series, fullTargetPath, cancellationToken);
            }

            // Case 2: Target path is a directory.
            if (!Directory.Exists(fullTargetPath))
            {
                return new ComicInfoWriteItemResult(
                    target.Series.Id,
                    target.Series.Title,
                    ComicInfoWriteItemStatus.SkippedMissingPath,
                    Message: "Series folder or file was not found on disk.");
            }

            // Safety guard: NEVER drop a loose ComicInfo.xml directly into a shared library root!
            if (IsSameDirectoryPath(fullTargetPath, target.LibraryRootPath))
            {
                return WriteChaptersIndividually(target.Series, target.Chapters, cancellationToken);
            }

            // Dedicated series directory (image folder, multi-chapter folder, or multi-CBZ folder):
            // Write ComicInfo.xml atomically directly inside the series directory.
            WriteToDirectory(fullTargetPath, target.Series);
            return new ComicInfoWriteItemResult(
                target.Series.Id,
                target.Series.Title,
                ComicInfoWriteItemStatus.Updated,
                FilesUpdated: 1);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logError?.Invoke($"ComicInfoXmlWriter failed for '{target.Series.Title}'", ex);
            return new ComicInfoWriteItemResult(
                target.Series.Id,
                target.Series.Title,
                ComicInfoWriteItemStatus.Failed,
                FilesFailed: 1,
                Message: ex.Message);
        }
    }

    private ComicInfoWriteItemResult WriteStandaloneFile(Series series, string filePath, CancellationToken cancellationToken)
    {
        if (IsWritableZipArchive(filePath))
        {
            WriteToArchive(filePath, series, cancellationToken);
            return new ComicInfoWriteItemResult(
                series.Id,
                series.Title,
                ComicInfoWriteItemStatus.Updated,
                FilesUpdated: 1);
        }

        return new ComicInfoWriteItemResult(
            series.Id,
            series.Title,
            ComicInfoWriteItemStatus.SkippedUnsupportedFormat,
            FilesSkippedUnsupported: 1,
            Message: $"Format '{Path.GetExtension(filePath)}' does not support ComicInfo.xml write-back.");
    }

    private ComicInfoWriteItemResult WriteChaptersIndividually(
        Series series,
        IReadOnlyList<Chapter> chapters,
        CancellationToken cancellationToken)
    {
        int updated = 0;
        int skipped = 0;
        int failed = 0;

        foreach (Chapter chapter in chapters)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = chapter.SourcePath;

            try
            {
                if (Directory.Exists(path))
                {
                    WriteToDirectory(path, series);
                    updated++;
                }
                else if (File.Exists(path) && IsWritableZipArchive(path))
                {
                    WriteToArchive(path, series, cancellationToken);
                    updated++;
                }
                else if (File.Exists(path))
                {
                    skipped++;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logError?.Invoke($"ComicInfoXmlWriter chapter write failed for '{path}'", ex);
                failed++;
            }
        }

        ComicInfoWriteItemStatus status = updated > 0
            ? ComicInfoWriteItemStatus.Updated
            : failed > 0
                ? ComicInfoWriteItemStatus.Failed
                : skipped > 0
                    ? ComicInfoWriteItemStatus.SkippedUnsupportedFormat
                    : ComicInfoWriteItemStatus.SkippedMissingPath;

        return new ComicInfoWriteItemResult(
            series.Id,
            series.Title,
            status,
            FilesUpdated: updated,
            FilesSkippedUnsupported: skipped,
            FilesFailed: failed);
    }

    private static bool IsWritableZipArchive(string filePath)
    {
        string ext = Path.GetExtension(filePath);
        return string.Equals(ext, ".cbz", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsRootComicInfoEntry(string entryFullName)
    {
        string normalized = entryFullName.Replace('\\', '/').TrimStart('/');
        return string.Equals(normalized, ComicInfoFileName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool ShouldStoreUncompressed(ZipArchiveEntry entry)
    {
        if (entry.Length > 0 && entry.CompressedLength == entry.Length)
        {
            return true;
        }

        string ext = Path.GetExtension(entry.Name);
        return ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".webp", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".gif", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".avif", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".jxl", StringComparison.OrdinalIgnoreCase);
    }

    private static XDocument ParseOrCreateDocument(string? existingXml)
    {
        if (!string.IsNullOrWhiteSpace(existingXml))
        {
            try
            {
                using var stringReader = new StringReader(existingXml);
                using var xmlReader = XmlReader.Create(stringReader, SafeReaderSettings);
                var parsed = XDocument.Load(xmlReader, LoadOptions.PreserveWhitespace);
                if (parsed.Root is not null &&
                    string.Equals(parsed.Root.Name.LocalName, "ComicInfo", StringComparison.OrdinalIgnoreCase))
                {
                    return parsed;
                }
            }
            catch (XmlException)
            {
                // Fall back to a fresh valid ComicInfo document if existing XML is corrupt.
            }
        }

        return new XDocument(new XElement("ComicInfo"));
    }

    private static void SetOrRemoveElement(XElement root, XNamespace ns, string localName, string? value)
    {
        XElement? existing = root.Elements()
            .FirstOrDefault(e => string.Equals(e.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase));

        if (value is null)
        {
            existing?.Remove();
            return;
        }

        if (existing is not null)
        {
            existing.Value = value;
        }
        else
        {
            root.Add(new XElement(ns + localName, value));
        }
    }

    private static bool IsSameDirectoryPath(string candidate, string? other)
    {
        if (string.IsNullOrWhiteSpace(other))
        {
            return false;
        }

        string a = Path.GetFullPath(candidate).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string b = Path.GetFullPath(other).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    private static string? NormalizeOptional(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        bool hasInvalid = false;
        foreach (char ch in trimmed)
        {
            if (!XmlConvert.IsXmlChar(ch))
            {
                hasInvalid = true;
                break;
            }
        }

        if (!hasInvalid)
        {
            return trimmed;
        }

        var sb = new StringBuilder(trimmed.Length);
        foreach (char ch in trimmed)
        {
            if (XmlConvert.IsXmlChar(ch))
            {
                sb.Append(ch);
            }
        }

        string sanitized = sb.ToString().Trim();
        return sanitized.Length == 0 ? null : sanitized;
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
            // Best-effort temp cleanup.
        }
    }
}
