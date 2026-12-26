using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Miharu.Core.Abstractions;
using Miharu.Core.Models;

namespace Miharu.Infrastructure.Metadata;

/// <summary>
/// XXE-safe <c>ComicInfo.xml</c> parser built on <see cref="System.Xml.Linq"/>.
/// </summary>
public sealed class ComicInfoXmlParser : IMetadataParser
{
    private const long DefaultMaxDocumentChars = 2_000_000;

    private static readonly XmlReaderSettings ReaderSettings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = DefaultMaxDocumentChars,
        MaxCharactersFromEntities = 0,
        IgnoreComments = true,
        IgnoreWhitespace = true,
        CloseInput = false
    };

    /// <inheritdoc />
    public ComicInfoMetadata? Parse(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        try
        {
            using var reader = XmlReader.Create(stream, ReaderSettings);
            var document = XDocument.Load(reader, LoadOptions.None);
            var root = document.Root;
            if (root is null || !string.Equals(root.Name.LocalName, "ComicInfo", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var element in root.Elements())
            {
                var value = element.Value?.Trim();
                if (!string.IsNullOrEmpty(value))
                {
                    fields.TryAdd(element.Name.LocalName, value);
                }
            }

            int? pageCount = null;
            if (fields.TryGetValue("PageCount", out var rawPageCount) &&
                int.TryParse(rawPageCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedPageCount) &&
                parsedPageCount >= 0)
            {
                pageCount = parsedPageCount;
            }

            int? year = null;
            if (fields.TryGetValue("Year", out var rawYear) &&
                int.TryParse(rawYear, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedYear) &&
                parsedYear is >= 1 and <= 9999)
            {
                year = parsedYear;
            }

            return new ComicInfoMetadata(
                Title: GetOrNull(fields, "Title"),
                Series: GetOrNull(fields, "Series"),
                Number: GetOrNull(fields, "Number"),
                Volume: GetOrNull(fields, "Volume"),
                Summary: GetOrNull(fields, "Summary"),
                Writer: GetOrNull(fields, "Writer"),
                Penciller: GetOrNull(fields, "Penciller"),
                Genre: GetOrNull(fields, "Genre"),
                Tags: GetOrNull(fields, "Tags"),
                PageCount: pageCount,
                Year: year,
                Characters: GetOrNull(fields, "Characters"));
        }
        catch (Exception ex) when (ex is XmlException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string? GetOrNull(Dictionary<string, string> fields, string key) =>
        fields.TryGetValue(key, out var value) ? value : null;
}
