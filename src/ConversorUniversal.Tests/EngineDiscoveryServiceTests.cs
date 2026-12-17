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

    [Fact]
    public void PortableEngineDownloader_HasFull7zWithDll_Requires7zExeAndSiblingDll()
    {
        var dir7z = Path.Combine(_tempBinDir, "7zip_full");
        Directory.CreateDirectory(dir7z);
        var exe7za = Path.Combine(dir7z, "7za.exe");
        var exe7zr = Path.Combine(dir7z, "7zr.exe");
        var exe7z = Path.Combine(dir7z, "7z.exe");
        var dll7z = Path.Combine(dir7z, "7z.dll");

        File.WriteAllText(exe7za, string.Empty);
        File.WriteAllText(exe7zr, string.Empty);
        File.WriteAllText(exe7z, string.Empty);

        // Without 7z.dll, even 7z.exe must return false; 7za.exe and 7zr.exe always return false
        Assert.False(PortableEngineDownloader.HasFull7zWithDll(exe7za));
        Assert.False(PortableEngineDownloader.HasFull7zWithDll(exe7zr));
        Assert.False(PortableEngineDownloader.HasFull7zWithDll(exe7z));

        // With sibling 7z.dll, 7z.exe returns true (supports NSIS extraction for Ghostscript)
        File.WriteAllText(dll7z, string.Empty);
        Assert.True(PortableEngineDownloader.HasFull7zWithDll(exe7z));
        Assert.False(PortableEngineDownloader.HasFull7zWithDll(exe7za));
    }

    [Fact]
    public void PortableEngineDownloader_ParseAssetUrlFromExpandedAssetsHtml_ExtractsGhostscriptAnd7zUrls()
    {
        const string gsHtml = """
            <ul>
              <li><a href="/ArtifexSoftware/ghostpdl-downloads/releases/download/gs10081/gs10081w32.exe">gs10081w32.exe</a></li>
              <li><a href="/ArtifexSoftware/ghostpdl-downloads/releases/download/gs10081/gs10081w64.exe">gs10081w64.exe</a></li>
            </ul>
            """;

        const string zHtml = """
            <ul>
              <li><a href="/ip7z/7zip/releases/download/26.06/7z2606-extra.7z">7z2606-extra.7z</a></li>
              <li><a href="/ip7z/7zip/releases/download/26.06/7z2606-x64.exe">7z2606-x64.exe</a></li>
            </ul>
            """;

        Assert.Equal(
            "https://github.com/ArtifexSoftware/ghostpdl-downloads/releases/download/gs10081/gs10081w64.exe",
            PortableEngineDownloader.ParseAssetUrlFromExpandedAssetsHtml(gsHtml, "w64.exe", ".exe"));

        Assert.Equal(
            "https://github.com/ip7z/7zip/releases/download/26.06/7z2606-x64.exe",
            PortableEngineDownloader.ParseAssetUrlFromExpandedAssetsHtml(zHtml, "-x64.exe", ".exe"));

        var sevenZip = EngineCatalog.All.Single(e => e.Id == "7zip");
        var gs = EngineCatalog.All.Single(e => e.Id == "ghostscript");
        Assert.Equal("-x64.exe", sevenZip.AssetNamePattern);
        Assert.Equal("w64.exe", gs.AssetNamePattern);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempBinDir, recursive: true); } catch { }
    }
}
