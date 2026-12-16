using ConversorUniversal.Core.Engines;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class EngineDiscoveryServiceTests : IDisposable
{
    private readonly string _tempBinDir;

    public EngineDiscoveryServiceTests()
    {
        _tempBinDir = Path.Combine(Path.GetTempPath(), "cu_engines_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempBinDir);
    }

    [Fact]
    public void EngineCatalog_ContainsAllElevenEnginesWithWingetIds()
    {
        Assert.Equal(11, EngineCatalog.All.Count);
        Assert.All(EngineCatalog.All, engine =>
        {
            Assert.False(string.IsNullOrWhiteSpace(engine.Id));
            Assert.False(string.IsNullOrWhiteSpace(engine.WingetId));
            Assert.NotEmpty(engine.ExecutableNames);
        });
    }

    [Fact]
    public async Task ProbeEngineAsync_PrioritizesPortableBinFolderOverSystemPath()
    {
        var fakeExe = Path.Combine(_tempBinDir, "qpdf.exe");
        await File.WriteAllTextAsync(fakeExe, string.Empty);

        var qpdf = EngineCatalog.All.Single(e => e.Id == "qpdf");
        var service = new EngineDiscoveryService(portableBinDirectory: _tempBinDir, pathOverride: string.Empty);

        var status = await service.ProbeEngineAsync(qpdf);

        Assert.True(status.IsInstalled);
        Assert.Equal(EngineSource.PortableBin, status.Source);
        Assert.Equal(fakeExe, status.ResolvedPath);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempBinDir, recursive: true); } catch { }
    }
}
