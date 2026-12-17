using ConversorUniversal.Core.Detection;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class FormatCompatibilityRegistryTests
{
    private static DetectedFileInfo FakeFile(string id, string ext, string mime, MediaCategory cat) =>
        new($"C:\\test\\archivo{ext}", id, ext, mime, cat, true, false, id.ToUpperInvariant());

    [Theory]
    [InlineData("png", ".png", "image/png", MediaCategory.Image, ".mp4")]
    [InlineData("png", ".png", "image/png", MediaCategory.Image, ".mp3")]
    [InlineData("png", ".png", "image/png", MediaCategory.Image, ".json")]
    [InlineData("mp3", ".mp3", "audio/mpeg", MediaCategory.Audio, ".png")]
    [InlineData("mp3", ".mp3", "audio/mpeg", MediaCategory.Audio, ".mp4")]
    [InlineData("json", ".json", "application/json", MediaCategory.StructuredData, ".mkv")]
    [InlineData("json", ".json", "application/json", MediaCategory.StructuredData, ".png")]
    [InlineData("zip", ".zip", "application/zip", MediaCategory.Archive, ".wav")]
    public void ValidateConversion_RejectsIncompatibleSourceAndTargetPairs(
        string srcId, string srcExt, string mime, MediaCategory cat, string targetExt)
    {
        var source = FakeFile(srcId, srcExt, mime, cat);

        var result = FormatCompatibilityRegistry.ValidateConversion(source, targetExt);

        Assert.False(result.IsCompatible);
        Assert.Equal(ConversionRoute.Incompatible, result.Route);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
    }

    [Fact]
    public void GetCompatibleTargets_ForPng_NeverOffersVideoAudioDataOrArchives()
    {
        var png = FakeFile("png", ".png", "image/png", MediaCategory.Image);
        var targets = FormatCompatibilityRegistry.GetCompatibleTargets(png)
            .Select(t => t.Extension)
            .ToList();

        Assert.Contains(".webp", targets);
        Assert.Contains(".jpg", targets);
        Assert.Contains(".pdf", targets);
        Assert.DoesNotContain(".mp4", targets);
        Assert.DoesNotContain(".mp3", targets);
        Assert.DoesNotContain(".json", targets);
        Assert.DoesNotContain(".zip", targets);
    }

    [Fact]
    public void GetCompatibleTargets_ForMkv_OffersVideoAudioAndSubtitlesOnly()
    {
        var mkv = FakeFile("mkv", ".mkv", "video/x-matroska", MediaCategory.Video);
        var targets = FormatCompatibilityRegistry.GetCompatibleTargets(mkv)
            .Select(t => t.Extension)
            .ToList();

        Assert.Contains(".mp4", targets);
        Assert.Contains(".mp3", targets);
        Assert.Contains(".srt", targets);
        Assert.DoesNotContain(".json", targets);
        Assert.DoesNotContain(".png", targets);
        Assert.DoesNotContain(".7z", targets);
    }

    [Fact]
    public void CanRemuxVideo_AllowsCompatibleContainersOnly()
    {
        Assert.True(FormatCompatibilityRegistry.CanRemuxVideo("mkv", ".mp4"));
        Assert.True(FormatCompatibilityRegistry.CanRemuxVideo("mp4", ".mov"));
        Assert.False(FormatCompatibilityRegistry.CanRemuxVideo("mkv", ".gif"));
        Assert.False(FormatCompatibilityRegistry.CanRemuxVideo("mkv", ".webm"));
    }
}
