using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using ConversorUniversal.Core.Engines;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class PortableEngineDownloaderTests : IDisposable
{
    private readonly string _tempRoot;

    public PortableEngineDownloaderTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "recast_dltest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    [Fact]
    public void VerifySha256_ValidatesMatchingAndRejectsTamperedHash()
    {
        var sample = Path.Combine(_tempRoot, "payload.bin");
        var bytes = Encoding.UTF8.GetBytes("recast-portable-integrity-check");
        File.WriteAllBytes(sample, bytes);
        var expectedHex = Convert.ToHexString(SHA256.HashData(bytes));

        Assert.True(PortableEngineDownloader.VerifySha256(sample, expectedHex));
        Assert.False(PortableEngineDownloader.VerifySha256(sample, "0000000000000000000000000000000000000000000000000000000000000000"));
    }

    [Fact]
    public void ExtractZipToEngineFolder_ExtractsNestedBinariesAndFindsExecutable()
    {
        var zipPath = Path.Combine(_tempRoot, "qpdf-portable.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("qpdf-11.9/bin/qpdf.exe");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("stub");
        }

        var targetDir = Path.Combine(_tempRoot, "bin", "qpdf");
        var foundExe = PortableEngineDownloader.ExtractZipToEngineFolder(zipPath, targetDir, ["qpdf.exe"]);

        Assert.NotNull(foundExe);
        Assert.True(File.Exists(foundExe!));
        Assert.EndsWith("qpdf.exe", foundExe, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, recursive: true); } catch { }
    }
}
