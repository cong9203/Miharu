using System.Text;
using Miharu.Infrastructure.Metadata;

namespace Miharu.Infrastructure.Tests;

public sealed class ComicInfoXmlParserTests
{
    private readonly ComicInfoXmlParser _parser = new();

    [Fact]
    public void Parse_ValidComicInfoXml_ExtractsAllSupportedFields()
    {
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <ComicInfo>
              <Title>The Eclipse</Title>
              <Series>Berserk</Series>
              <Number>86</Number>
              <Volume>13</Volume>
              <Summary>A fateful turning point.</Summary>
              <Writer>Kentaro Miura</Writer>
              <Penciller>Kentaro Miura</Penciller>
              <Genre>Dark Fantasy, Action</Genre>
              <Tags>Action, Seinen, Classic</Tags>
              <Year>1989</Year>
              <Characters>Guts, Griffith, Casca</Characters>
              <PageCount>24</PageCount>
            </ComicInfo>
            """;

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var metadata = _parser.Parse(stream);

        Assert.NotNull(metadata);
        Assert.Equal("The Eclipse", metadata.Title);
        Assert.Equal("Berserk", metadata.Series);
        Assert.Equal("86", metadata.Number);
        Assert.Equal("13", metadata.Volume);
        Assert.Equal("A fateful turning point.", metadata.Summary);
        Assert.Equal("Kentaro Miura", metadata.Writer);
        Assert.Equal("Kentaro Miura", metadata.Penciller);
        Assert.Equal("Kentaro Miura", metadata.GetResolvedAuthor());
        Assert.Equal("Dark Fantasy, Action", metadata.Genre);
        Assert.Equal("Action, Seinen, Classic", metadata.Tags);
        Assert.Equal(24, metadata.PageCount);
        Assert.Equal(1989, metadata.Year);
        Assert.Equal("Guts, Griffith, Casca", metadata.Characters);
        Assert.Equal("Dark Fantasy, Action, Seinen, Classic", metadata.GetCombinedTags());
    }

    [Fact]
    public void Parse_MalformedOrEmptyXml_ReturnsNull()
    {
        using var empty = new MemoryStream();
        Assert.Null(_parser.Parse(empty));

        using var broken = new MemoryStream(Encoding.UTF8.GetBytes("<ComicInfo><Title>Broken"));
        Assert.Null(_parser.Parse(broken));
    }

    [Fact]
    public void Parse_WrongRootElement_ReturnsNull()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("<Metadata><Title>Wrong</Title></Metadata>"));
        Assert.Null(_parser.Parse(stream));
    }

    [Fact]
    public void Parse_DtdEntityInjection_IsRejectedAndReturnsNull()
    {
        const string xxe = """
            <?xml version="1.0" encoding="utf-8"?>
            <!DOCTYPE ComicInfo [
              <!ENTITY xxe SYSTEM "file:///etc/passwd">
            ]>
            <ComicInfo>
              <Title>&xxe;</Title>
            </ComicInfo>
            """;

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xxe));
        Assert.Null(_parser.Parse(stream));
    }

    [Fact]
    public void Parse_CaseInsensitiveElementsAndNegativePageCount_HandledGracefully()
    {
        const string xml = """
            <comicinfo>
              <title>  Bonus Chapter  </title>
              <pagecount>-5</pagecount>
            </comicinfo>
            """;

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var metadata = _parser.Parse(stream);

        Assert.NotNull(metadata);
        Assert.Equal("Bonus Chapter", metadata.Title);
        Assert.Null(metadata.PageCount);
    }

    [Fact]
    public void Parse_InvalidYear_IgnoresYearWithoutThrowing()
    {
        const string xml = """
            <ComicInfo>
              <Series>Vinland Saga</Series>
              <Year>not-a-year</Year>
              <Characters>Thorfinn, Askeladd</Characters>
            </ComicInfo>
            """;

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var metadata = _parser.Parse(stream);

        Assert.NotNull(metadata);
        Assert.Equal("Vinland Saga", metadata.Series);
        Assert.Null(metadata.Year);
        Assert.Equal("Thorfinn, Askeladd", metadata.Characters);
    }

    [Fact]
    public void Parse_PencillerOnly_ResolvesAuthorFromPenciller()
    {
        const string xml = """
            <ComicInfo>
              <Series>Art Book</Series>
              <Penciller>Yusuke Murata</Penciller>
            </ComicInfo>
            """;

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var metadata = _parser.Parse(stream);

        Assert.NotNull(metadata);
        Assert.Null(metadata.Writer);
        Assert.Equal("Yusuke Murata", metadata.Penciller);
        Assert.Equal("Yusuke Murata", metadata.GetResolvedAuthor());
    }
}
