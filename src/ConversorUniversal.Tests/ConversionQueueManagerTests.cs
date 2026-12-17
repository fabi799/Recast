using ConversorUniversal.Core.Converters;
using ConversorUniversal.Core.Detection;
using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Queue;
using ConversorUniversal.Core.Settings;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class ConversionQueueManagerTests : IDisposable
{
    private readonly string _tempDir;

    public ConversionQueueManagerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "recast_queue_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public async Task RunBatchAsync_ProcessesConcurrentNativeJobsAndRejectsIncompatibleOnes()
    {
        var outDir = Path.Combine(_tempDir, "out");
        var detector = new FormatDetector();
        var router = new UniversalConversionRouter(detector);
        using var queue = new ConversionQueueManager(router, maxConcurrency: 2);

        var requests = new List<ConversionJobRequest>();
        for (var i = 0; i < 4; i++)
        {
            var jsonFile = Path.Combine(_tempDir, $"item_{i}.json");
            await File.WriteAllTextAsync(jsonFile, $"{{\"id\":{i},\"ok\":true}}");
            var detected = detector.Detect(jsonFile);
            requests.Add(new ConversionJobRequest(Guid.NewGuid(), jsonFile, detected, ".yaml", new ConversionOptions()));
        }

        // Inyectar un trabajo incompatible (PNG -> MP4) para comprobar el bloqueo duro del router
        var pngFile = Path.Combine(_tempDir, "foto.png");
        await File.WriteAllBytesAsync(pngFile, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var pngDetected = detector.Detect(pngFile);
        requests.Add(new ConversionJobRequest(Guid.NewGuid(), pngFile, pngDetected, ".mp4", new ConversionOptions()));

        var routing = new OutputRoutingOptions(outDir, OutputDestinationMode.FixedFolder, SubfolderMode.None, CollisionPolicy.RenameSequential);
        var results = await queue.RunBatchAsync(requests, routing);

        Assert.Equal(5, results.Count);
        Assert.Equal(4, results.Count(r => r.Status == JobStatus.Completed));
        var badJob = results.Single(r => r.SourcePath == pngFile);
        Assert.Equal(JobStatus.Failed, badJob.Status);
        Assert.Contains("incompatible", badJob.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(queue.HasActiveJobs);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }
}
