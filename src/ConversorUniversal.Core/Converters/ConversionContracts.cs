using ConversorUniversal.Core.Detection;
using ConversorUniversal.Core.Paths;

namespace ConversorUniversal.Core.Converters;

public sealed record ConversionOptions(
    bool VideoRemuxCopy = false,
    int ImageQuality = 90,
    int AudioBitrateKbps = 192);

public sealed record ConversionRequest(
    DetectedFileInfo Source,
    string TargetExtension,
    ResolvedOutputResult Destination,
    ConversionOptions Options);

public sealed record ConversionResult(
    bool Success,
    bool Skipped,
    bool Cancelled,
    string? OutputPath,
    string Message,
    string ExecutedCommand,
    string TechnicalLog,
    TimeSpan Duration);

public interface IFileConverter
{
    Task<ConversionResult> ConvertAsync(
        ConversionRequest request,
        string? engineExecutablePath,
        Action<double>? onProgress = null,
        Action<string>? onLogLine = null,
        CancellationToken cancellationToken = default);
}
