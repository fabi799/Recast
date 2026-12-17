using ConversorUniversal.Core.Pdf;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class PdfPageRangeParserTests
{
    [Fact]
    public void ParseRangeGroups_ParsesMixedRangesAndSinglePages()
    {
        var groups = PdfPageRangeParser.ParseRangeGroups("1-3, 5, 7-8", totalPages: 10);

        Assert.Equal(3, groups.Count);
        Assert.Equal([1, 2, 3], groups[0]);
        Assert.Equal([5], groups[1]);
        Assert.Equal([7, 8], groups[2]);
    }

    [Fact]
    public void ParseDistinctPages_DeduplicatesWhilePreservingOrder()
    {
        var pages = PdfPageRangeParser.ParseDistinctPages("3, 1-3, 5", totalPages: 6);

        Assert.Equal([3, 1, 2, 5], pages);
    }

    [Fact]
    public void SplitEveryNPages_ChunksCorrectly()
    {
        var chunks = PdfPageRangeParser.SplitEveryNPages(totalPages: 5, chunkSize: 2);

        Assert.Equal(3, chunks.Count);
        Assert.Equal([1, 2], chunks[0]);
        Assert.Equal([3, 4], chunks[1]);
        Assert.Equal([5], chunks[2]);
    }

    [Fact]
    public void ParseRangeGroups_ThrowsOnOutOfBoundsOrInvalidRange()
    {
        Assert.Throws<ArgumentException>(() => PdfPageRangeParser.ParseRangeGroups("1-12", totalPages: 5));
        Assert.Throws<ArgumentException>(() => PdfPageRangeParser.ParseRangeGroups("4-2", totalPages: 5));
        Assert.Throws<ArgumentException>(() => PdfPageRangeParser.ParseRangeGroups("abc", totalPages: 5));
    }
}
