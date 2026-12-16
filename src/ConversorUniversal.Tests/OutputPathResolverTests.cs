using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Settings;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class OutputPathResolverTests
{
    [Fact]
    public void ResolveOutputPath_FixedFolderWithFormatSubfolder_CreatesExpectedPath()
    {
        var resolver = new OutputPathResolver(_ => false);
        var options = new OutputRoutingOptions(
            @"C:\Salida",
            OutputDestinationMode.FixedFolder,
            SubfolderMode.ByFormat,
            CollisionPolicy.RenameSequential);

        var result = resolver.ResolveOutputPath(@"C:\Entrada\contrato_final.docx", "pdf", options);

        Assert.Equal(@"C:\Salida\PDF\contrato_final.pdf", result.DisplayPath);
        Assert.False(result.WasRenamed);
        Assert.False(result.Skipped);
    }

    [Fact]
    public void ResolveOutputPath_FixedFolderWithDateSubfolder_UsesTimestamp()
    {
        var resolver = new OutputPathResolver(_ => false);
        var options = new OutputRoutingOptions(
            @"C:\Salida",
            OutputDestinationMode.FixedFolder,
            SubfolderMode.ByDate,
            CollisionPolicy.RenameSequential);

        var result = resolver.ResolveOutputPath(
            @"C:\Entrada\foto.png",
            ".webp",
            options,
            now: new DateTime(2026, 12, 17));

        Assert.Equal(@"C:\Salida\2026-12-17\foto.webp", result.DisplayPath);
    }

    [Fact]
    public void ResolveOutputPath_RenameSequential_IncrementsSuffixWhenCollisionsExist()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"C:\Salida\video.mp4",
            @"C:\Salida\video (1).mp4"
        };
        var resolver = new OutputPathResolver(existing.Contains);
        var options = new OutputRoutingOptions(
            @"C:\Salida",
            OutputDestinationMode.FixedFolder,
            SubfolderMode.None,
            CollisionPolicy.RenameSequential);

        var result = resolver.ResolveOutputPath(@"C:\Entrada\video.mkv", ".mp4", options);

        Assert.Equal(@"C:\Salida\video (2).mp4", result.DisplayPath);
        Assert.True(result.WasRenamed);
        Assert.False(result.Skipped);
    }

    [Fact]
    public void ResolveOutputPath_SkipPolicy_MarksSkippedWhenDestinationExists()
    {
        var resolver = new OutputPathResolver(p => p.Equals(@"C:\Salida\doc.pdf", StringComparison.OrdinalIgnoreCase));
        var options = new OutputRoutingOptions(
            @"C:\Salida",
            OutputDestinationMode.FixedFolder,
            SubfolderMode.None,
            CollisionPolicy.Skip);

        var result = resolver.ResolveOutputPath(@"C:\Entrada\doc.docx", ".pdf", options);

        Assert.True(result.Skipped);
    }

    [Fact]
    public void ResolveOutputPath_OverwritePolicy_NeverOverwritesOriginalInputFile()
    {
        var resolver = new OutputPathResolver(_ => false);
        var options = new OutputRoutingOptions(
            @"C:\Salida",
            OutputDestinationMode.SameAsOriginal,
            SubfolderMode.None,
            CollisionPolicy.Overwrite);

        var result = resolver.ResolveOutputPath(@"C:\Trabajo\factura.pdf", ".pdf", options);

        Assert.True(result.ProtectedOriginal);
        Assert.True(result.WasRenamed);
        Assert.Equal(@"C:\Trabajo\factura (1).pdf", result.DisplayPath);
    }

    [Fact]
    public void ResolveOutputPath_BatchCustomMode_UsesBatchFolder()
    {
        var resolver = new OutputPathResolver(_ => false);
        var options = new OutputRoutingOptions(
            @"C:\SalidaPorDefecto",
            OutputDestinationMode.BatchCustom,
            SubfolderMode.None,
            CollisionPolicy.RenameSequential);

        var result = resolver.ResolveOutputPath(
            @"C:\Entrada\datos.json",
            ".yaml",
            options,
            batchCustomFolder: @"D:\LoteEspecial");

        Assert.Equal(@"D:\LoteEspecial\datos.yaml", result.DisplayPath);
    }
}
