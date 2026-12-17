using ConversorUniversal.Core.Converters;
using ConversorUniversal.Core.Detection;

namespace ConversorUniversal.Core.Queue;

public enum JobStatus
{
    Pending = 0,
    Running = 1,
    Paused = 2,
    Completed = 3,
    Skipped = 4,
    Failed = 5,
    Cancelled = 6
}

public sealed record ConversionJobRequest(
    Guid Id,
    string SourcePath,
    DetectedFileInfo DetectedFormat,
    string TargetExtension,
    ConversionOptions Options);

public sealed class ConversionJobRecord
{
    public Guid Id { get; }
    public string SourcePath { get; }
    public DetectedFileInfo DetectedFormat { get; }
    public string TargetExtension { get; }
    public ConversionOptions Options { get; }

    public JobStatus Status { get; set; } = JobStatus.Pending;
    public double ProgressPercent { get; set; }
    public string Message { get; set; } = "En cola";
    public string? OutputPath { get; set; }
    public string ExecutedCommand { get; set; } = string.Empty;
    public string TechnicalLog { get; set; } = string.Empty;
    public TimeSpan Duration { get; set; }

    public ConversionJobRecord(ConversionJobRequest req)
    {
        Id = req.Id;
        SourcePath = req.SourcePath;
        DetectedFormat = req.DetectedFormat;
        TargetExtension = req.TargetExtension;
        Options = req.Options;
    }
}
