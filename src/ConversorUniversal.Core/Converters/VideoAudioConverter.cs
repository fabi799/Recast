using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using ConversorUniversal.Core.Detection;
using ConversorUniversal.Core.Engines;

namespace ConversorUniversal.Core.Converters;

public sealed class VideoAudioConverter : IFileConverter
{
    private static readonly Regex FfmpegTimeRegex = new(
        @"time=(?<h>\d+):(?<m>\d+):(?<s>\d+(?:\.\d+)?)",
        RegexOptions.Compiled);

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "mp3", "wav", "flac", "m4a", "aac", "ogg", "opus", "aiff", "alac", "wma"
    };

    private static readonly HashSet<string> SubtitleExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "srt", "ass", "vtt"
    };

    private readonly ProcessRunner _runner;

    public VideoAudioConverter(ProcessRunner? runner = null)
    {
        _runner = runner ?? new ProcessRunner();
    }

    public static IReadOnlyList<string> BuildArguments(
        DetectedFileInfo source,
        string outputPath,
        string targetExtension,
        ConversionOptions options)
    {
        var dst = targetExtension.TrimStart('.').ToLowerInvariant();
        var args = new List<string> { "-y", "-hide_banner", "-i", source.FilePath };

        // 1. Extracción de subtítulos desde vídeo
        if (SubtitleExtensions.Contains(dst))
        {
            args.AddRange(["-map", "0:s:0", outputPath]);
            return args;
        }

        // 2. Conversión a Audio (o extracción de audio desde vídeo)
        if (AudioExtensions.Contains(dst))
        {
            // Descartar siempre pistas de vídeo o carátulas incrustadas (mjpeg en MP3/M4A) para evitar errores en OGG/OPUS/WMA
            args.Add("-vn");

            var bitrate = $"{Math.Clamp(options.AudioBitrateKbps, 64, 512)}k";
            switch (dst)
            {
                case "mp3":
                    args.AddRange(["-c:a", "libmp3lame", "-b:a", bitrate]);
                    break;
                case "wav":
                    args.AddRange(["-c:a", "pcm_s16le"]);
                    break;
                case "flac":
                    args.AddRange(["-c:a", "flac"]);
                    break;
                case "m4a":
                case "aac":
                    args.AddRange(["-c:a", "aac", "-b:a", bitrate]);
                    break;
                case "ogg":
                    args.AddRange(["-c:a", "libvorbis", "-b:a", bitrate]);
                    break;
                case "opus":
                    args.AddRange(["-c:a", "libopus", "-b:a", bitrate]);
                    break;
                case "aiff":
                    args.AddRange(["-c:a", "pcm_s16be"]);
                    break;
                case "alac":
                    args.AddRange(["-c:a", "alac"]);
                    break;
                case "wma":
                    args.AddRange(["-c:a", "wmav2", "-b:a", bitrate]);
                    break;
            }

            args.Add(outputPath);
            return args;
        }

        // 3. Vídeo a GIF animado
        if (dst == "gif")
        {
            args.AddRange(["-vf", "fps=15,scale=720:-1:flags=lanczos,split[s0][s1];[s0]palettegen[p];[s1][p]paletteuse", outputPath]);
            return args;
        }

        // 4. Vídeo a WebP animado
        if (dst == "webp")
        {
            args.AddRange(["-vcodec", "libwebp", "-loop", "0", "-vf", "fps=15,scale=720:-1:flags=lanczos", "-an", outputPath]);
            return args;
        }

        // 5. Remux rápido sin recodificar (-c copy) cuando es compatible
        if (options.VideoRemuxCopy && FormatCompatibilityRegistry.CanRemuxVideo(source.FormatId, targetExtension))
        {
            args.AddRange(["-c", "copy", outputPath]);
            return args;
        }

        // 6. Recodificación de vídeo estándar de alta compatibilidad
        switch (dst)
        {
            case "webm":
                args.AddRange(["-c:v", "libvpx-vp9", "-crf", "30", "-b:v", "0", "-c:a", "libopus"]);
                break;
            case "wmv":
                args.AddRange(["-c:v", "wmv2", "-c:a", "wmav2"]);
                break;
            default:
                args.AddRange(["-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-preset", "medium", "-crf", "22", "-c:a", "aac", "-b:a", "192k"]);
                break;
        }

        args.Add(outputPath);
        return args;
    }

    public async Task<ConversionResult> ConvertAsync(
        ConversionRequest request,
        string? engineExecutablePath,
        Action<double>? onProgress = null,
        Action<string>? onLogLine = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(engineExecutablePath))
        {
            return new ConversionResult(false, false, false, null,
                "Motor requerido no encontrado: FFmpeg. Instálalo desde la pestaña Motores.",
                string.Empty, "ffmpeg.exe no disponible.", TimeSpan.Zero);
        }

        var outDir = Path.GetDirectoryName(request.Destination.DisplayPath);
        if (!string.IsNullOrWhiteSpace(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        var sw = Stopwatch.StartNew();
        var totalDuration = await TryProbeDurationSecondsAsync(engineExecutablePath, request.Source.FilePath, cancellationToken).ConfigureAwait(false);
        var args = BuildArguments(request.Source, request.Destination.DisplayPath, request.TargetExtension, request.Options);

        onProgress?.Invoke(5);
        var runRes = await _runner.RunAsync(
            new ProcessRunRequest(engineExecutablePath, args),
            line =>
            {
                onLogLine?.Invoke(line);
                if (totalDuration > 0 && TryParseTimeSeconds(line, out var currentSec))
                {
                    var pct = Math.Clamp((currentSec / totalDuration) * 100.0, 5, 99);
                    onProgress?.Invoke(pct);
                }
            },
            cancellationToken).ConfigureAwait(false);

        sw.Stop();
        var techLog = string.Join(Environment.NewLine, new[] { runRes.StdOut, runRes.StdErr }.Where(s => !string.IsNullOrWhiteSpace(s)));

        if (!runRes.IsSuccess)
        {
            var friendlyError = runRes.Cancelled
                ? "Cancelado."
                : SubtitleExtensions.Contains(request.TargetExtension.TrimStart('.')) &&
                  (techLog.Contains("matches no streams", StringComparison.OrdinalIgnoreCase) ||
                   techLog.Contains("does not contain any stream", StringComparison.OrdinalIgnoreCase))
                    ? "El vídeo de origen no contiene ninguna pista de subtítulos para extraer."
                    : "FFmpeg devolvió un error durante la conversión.";
            return new ConversionResult(false, false, runRes.Cancelled, null,
                friendlyError,
                runRes.CommandLineDisplay, techLog, sw.Elapsed);
        }

        onProgress?.Invoke(100);
        var remuxNote = request.Options.VideoRemuxCopy && FormatCompatibilityRegistry.CanRemuxVideo(request.Source.FormatId, request.TargetExtension)
            ? " (remux rápido -c copy)"
            : string.Empty;

        return new ConversionResult(true, false, false, request.Destination.DisplayPath,
            $"Convertido a {request.TargetExtension.TrimStart('.').ToUpperInvariant()}{remuxNote}.",
            runRes.CommandLineDisplay, techLog, sw.Elapsed);
    }

    private async Task<double> TryProbeDurationSecondsAsync(string ffmpegPath, string inputPath, CancellationToken ct)
    {
        try
        {
            var dir = Path.GetDirectoryName(ffmpegPath);
            var ffprobePath = string.IsNullOrWhiteSpace(dir) ? "ffprobe.exe" : Path.Combine(dir, "ffprobe.exe");
            if (!File.Exists(ffprobePath)) return 0;

            var probe = await _runner.RunAsync(
                new ProcessRunRequest(ffprobePath, ["-v", "error", "-show_entries", "format=duration", "-of", "default=noprint_wrappers=1:nokey=1", inputPath]),
                cancellationToken: ct).ConfigureAwait(false);

            if (probe.IsSuccess && double.TryParse(probe.StdOut.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
            {
                return seconds;
            }
        }
        catch
        {
            // Duration probing is best-effort for progress reporting.
        }

        return 0;
    }

    private static bool TryParseTimeSeconds(string line, out double seconds)
    {
        seconds = 0;
        var m = FfmpegTimeRegex.Match(line);
        if (!m.Success) return false;

        if (int.TryParse(m.Groups["h"].Value, out var h) &&
            int.TryParse(m.Groups["m"].Value, out var min) &&
            double.TryParse(m.Groups["s"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var s))
        {
            seconds = h * 3600 + min * 60 + s;
            return true;
        }

        return false;
    }
}
