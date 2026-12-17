using ConversorUniversal.Core.Converters;
using ConversorUniversal.Core.Detection;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class ConverterCommandBuilderTests
{
    [Fact]
    public void VideoAudioConverter_BuildsRemuxCopyArgsWhenEnabledAndCompatible()
    {
        var src = new DetectedFileInfo(@"E:\Mis Vídeos\película ñ.mkv", "mkv", ".mkv", "video/x-matroska", MediaCategory.Video, true, false, "MKV");
        var args = VideoAudioConverter.BuildArguments(src, @"E:\Salida\película ñ.mp4", ".mp4", new ConversionOptions(VideoRemuxCopy: true));

        Assert.Contains("-c", args);
        Assert.Contains("copy", args);
        Assert.Contains(@"E:\Mis Vídeos\película ñ.mkv", args);
        Assert.Equal(@"E:\Salida\película ñ.mp4", args[^1]);
    }

    [Fact]
    public void VideoAudioConverter_BuildsAudioAndSubtitleExtractionArgs()
    {
        var src = new DetectedFileInfo(@"E:\clip.mp4", "mp4", ".mp4", "video/mp4", MediaCategory.Video, true, false, "MP4");

        var audioArgs = VideoAudioConverter.BuildArguments(src, @"E:\clip.mp3", ".mp3", new ConversionOptions(AudioBitrateKbps: 256));
        Assert.Contains("-vn", audioArgs);
        Assert.Contains("libmp3lame", audioArgs);
        Assert.Contains("256k", audioArgs);

        var subArgs = VideoAudioConverter.BuildArguments(src, @"E:\clip.srt", ".srt", new ConversionOptions());
        Assert.Contains("-map", subArgs);
        Assert.Contains("0:s:0", subArgs);
    }

    [Fact]
    public void ImageConverter_HandlesSvgDensityAndIcoAutoResize()
    {
        var svg = new DetectedFileInfo(@"E:\logo.svg", "svg", ".svg", "image/svg+xml", MediaCategory.Image, true, false, "SVG");
        var args = ImageConverter.BuildArguments(svg, @"E:\logo.ico", ".ico", new ConversionOptions());

        Assert.Contains("-density", args);
        Assert.Contains("300", args);
        Assert.Contains("icon:auto-resize=256,128,64,48,32,16", args);
    }

    [Fact]
    public void ArchiveConverter_BuildsExtractAndPackArgumentsSafely()
    {
        var extract = ArchiveConverter.BuildExtractArgs(@"E:\carpeta con espacios\backup.rar", @"C:\temp\ext");
        Assert.Equal("x", extract[0]);
        Assert.Equal(@"E:\carpeta con espacios\backup.rar", extract[1]);

        var pack = ArchiveConverter.BuildPackArgs(".7z", @"E:\salida\backup.7z");
        Assert.Contains("-t7z", pack);
        Assert.Contains(@"E:\salida\backup.7z", pack);
    }
}
