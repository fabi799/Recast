using System.Diagnostics;
using ConversorUniversal.Core.Detection;
using ConversorUniversal.Core.Engines;

namespace ConversorUniversal.Core.Converters;

public sealed class ImageConverter : IFileConverter
{
    private readonly ProcessRunner _runner;

    public ImageConverter(ProcessRunner? runner = null)
    {
        _runner = runner ?? new ProcessRunner();
    }

    public static IReadOnlyList<string> BuildArguments(
        DetectedFileInfo source,
        string outputPath,
        string targetExtension,
        ConversionOptions options)
    {
        var args = new List<string>();
        var srcFormat = source.FormatId.ToLowerInvariant();
        var dstExt = targetExtension.TrimStart('.').ToLowerInvariant();

        if (srcFormat == "svg")
        {
            args.Add("-background");
            args.Add("none");
            args.Add("-density");
            args.Add("300");
        }

        // Para PSD multi-capa, especificar el archivo y aplanar si el destino no soporta capas
        args.Add(source.FilePath);

        if (srcFormat == "psd" && dstExt is not "psd" and not "tiff")
        {
            args.Add("-flatten");
        }
        else if (srcFormat is "ico" or "gif" or "tiff" or "tif" && dstExt is not "ico" and not "gif" and not "tiff" and not "pdf")
        {
            // Conservar solo el primer fotograma/resolución principal para evitar generar salida-0.png, salida-1.png
            args.Add("-delete");
            args.Add("1--1");
        }

        if (dstExt is "jpg" or "jpeg" or "bmp")
        {
            args.Add("-background");
            args.Add("white");
            args.Add("-alpha");
            args.Add("remove");
            args.Add("-alpha");
            args.Add("off");
        }

        if (dstExt == "ico")
        {
            args.Add("-resize");
            args.Add("256x256>");
            args.Add("-define");
            args.Add("icon:auto-resize=256,128,64,48,32,16");
        }
        else if (dstExt is "jpg" or "jpeg" or "webp" or "avif")
        {
            var quality = Math.Clamp(options.ImageQuality, 10, 100);
            args.Add("-quality");
            args.Add(quality.ToString());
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
                "Motor requerido no encontrado: ImageMagick. Instálalo desde la pestaña Motores.",
                string.Empty, "magick.exe no disponible.", TimeSpan.Zero);
        }

        var outDir = Path.GetDirectoryName(request.Destination.DisplayPath);
        if (!string.IsNullOrWhiteSpace(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        var sw = Stopwatch.StartNew();
        onProgress?.Invoke(20);
        var args = BuildArguments(request.Source, request.Destination.DisplayPath, request.TargetExtension, request.Options);
        var runRes = await _runner.RunAsync(
            new ProcessRunRequest(engineExecutablePath, args),
            onLogLine,
            cancellationToken).ConfigureAwait(false);

        sw.Stop();
        var techLog = string.Join(Environment.NewLine, new[] { runRes.StdOut, runRes.StdErr }.Where(s => !string.IsNullOrWhiteSpace(s)));

        if (!runRes.IsSuccess)
        {
            return new ConversionResult(false, false, runRes.Cancelled, null,
                runRes.Cancelled ? "Cancelado." : "ImageMagick devolvió un error al convertir la imagen.",
                runRes.CommandLineDisplay, techLog, sw.Elapsed);
        }

        onProgress?.Invoke(100);
        return new ConversionResult(true, false, false, request.Destination.DisplayPath,
            $"Imagen convertida a {request.TargetExtension.TrimStart('.').ToUpperInvariant()}.",
            runRes.CommandLineDisplay, techLog, sw.Elapsed);
    }
}
