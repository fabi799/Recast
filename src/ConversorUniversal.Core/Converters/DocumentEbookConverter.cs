using System.Diagnostics;
using ConversorUniversal.Core.Detection;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Paths;

namespace ConversorUniversal.Core.Converters;

public sealed class DocumentEbookConverter : IFileConverter
{
    private readonly ProcessRunner _runner;

    public DocumentEbookConverter(ProcessRunner? runner = null)
    {
        _runner = runner ?? new ProcessRunner();
    }

    public static IReadOnlyList<string> BuildLibreOfficeArgs(
        string inputPath,
        string targetExtension,
        string tempOutDir,
        string tempProfileDir)
    {
        var ext = targetExtension.TrimStart('.').ToLowerInvariant();
        var profileUri = new Uri(Path.GetFullPath(tempProfileDir)).AbsoluteUri;

        return
        [
            "--headless",
            "--nologo",
            "--nofirststartwizard",
            $"-env:UserInstallation={profileUri}",
            "--convert-to", ext,
            "--outdir", tempOutDir,
            inputPath
        ];
    }

    public static IReadOnlyList<string> BuildPandocArgs(string inputPath, string outputPath, string targetExtension)
    {
        var ext = targetExtension.TrimStart('.').ToLowerInvariant();
        var args = new List<string> { inputPath };

        if (ext is "html" or "tex" or "epub")
        {
            args.Add("--standalone");
        }

        args.Add("-o");
        args.Add(outputPath);
        return args;
    }

    public static IReadOnlyList<string> BuildCalibreArgs(string inputPath, string outputPath)
    {
        return [inputPath, outputPath];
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
                "Motor de documentos/ebooks no encontrado. Instálalo desde la pestaña Motores.",
                string.Empty, "Ejecutable no disponible.", TimeSpan.Zero);
        }

        var exeName = Path.GetFileName(engineExecutablePath).ToLowerInvariant();
        if (exeName.Contains("soffice"))
        {
            return await ConvertWithLibreOfficeAsync(request, engineExecutablePath, onProgress, onLogLine, cancellationToken).ConfigureAwait(false);
        }

        if (exeName.Contains("ebook-convert"))
        {
            return await ConvertDirectAsync(
                request,
                engineExecutablePath,
                BuildCalibreArgs(request.Source.FilePath, request.Destination.DisplayPath),
                "Calibre",
                onProgress,
                onLogLine,
                cancellationToken).ConfigureAwait(false);
        }

        return await ConvertDirectAsync(
            request,
            engineExecutablePath,
            BuildPandocArgs(request.Source.FilePath, request.Destination.DisplayPath, request.TargetExtension),
            "Pandoc",
            onProgress,
            onLogLine,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<ConversionResult> ConvertWithLibreOfficeAsync(
        ConversionRequest request,
        string sofficePath,
        Action<double>? onProgress,
        Action<string>? onLogLine,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var tempRoot = Path.Combine(Path.GetTempPath(), "recast_lo_" + Guid.NewGuid().ToString("N"));
        var tempOut = Path.Combine(tempRoot, "out");
        var tempProfile = Path.Combine(tempRoot, "profile");

        try
        {
            Directory.CreateDirectory(tempOut);
            Directory.CreateDirectory(tempProfile);

            onProgress?.Invoke(20);
            onLogLine?.Invoke("Convirtiendo documento con LibreOffice --headless...");

            var args = BuildLibreOfficeArgs(request.Source.FilePath, request.TargetExtension, tempOut, tempProfile);
            var runRes = await _runner.RunAsync(new ProcessRunRequest(sofficePath, args), onLogLine, ct).ConfigureAwait(false);
            var techLog = string.Join(Environment.NewLine, new[] { runRes.StdOut, runRes.StdErr }.Where(s => !string.IsNullOrWhiteSpace(s)));

            if (!runRes.IsSuccess)
            {
                sw.Stop();
                return new ConversionResult(false, false, runRes.Cancelled, null,
                    runRes.Cancelled ? "Cancelado." : "LibreOffice devolvió un error al convertir el documento.",
                    runRes.CommandLineDisplay, techLog, sw.Elapsed);
            }

            var targetExt = request.TargetExtension.StartsWith('.') ? request.TargetExtension : "." + request.TargetExtension;
            var produced = Directory.EnumerateFiles(tempOut, "*" + targetExt, SearchOption.TopDirectoryOnly).FirstOrDefault()
                           ?? Directory.EnumerateFiles(tempOut).FirstOrDefault();

            if (string.IsNullOrWhiteSpace(produced) || !File.Exists(produced))
            {
                sw.Stop();
                return new ConversionResult(false, false, false, null,
                    "LibreOffice finalizó pero no generó el archivo de salida esperado.",
                    runRes.CommandLineDisplay, techLog, sw.Elapsed);
            }

            var finalDir = Path.GetDirectoryName(request.Destination.OutputPath);
            if (!string.IsNullOrWhiteSpace(finalDir))
            {
                Directory.CreateDirectory(finalDir);
            }

            File.Move(produced, request.Destination.OutputPath, overwrite: true);
            onProgress?.Invoke(100);
            sw.Stop();

            return new ConversionResult(true, false, false, request.Destination.DisplayPath,
                $"Documento convertido a {targetExt.TrimStart('.').ToUpperInvariant()}.",
                runRes.CommandLineDisplay, techLog, sw.Elapsed);
        }
        finally
        {
            try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    private async Task<ConversionResult> ConvertDirectAsync(
        ConversionRequest request,
        string executablePath,
        IReadOnlyList<string> args,
        string engineLabel,
        Action<double>? onProgress,
        Action<string>? onLogLine,
        CancellationToken ct)
    {
        var outDir = Path.GetDirectoryName(request.Destination.DisplayPath);
        if (!string.IsNullOrWhiteSpace(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        var sw = Stopwatch.StartNew();
        onProgress?.Invoke(20);
        var runRes = await _runner.RunAsync(new ProcessRunRequest(executablePath, args), onLogLine, ct).ConfigureAwait(false);
        sw.Stop();

        var techLog = string.Join(Environment.NewLine, new[] { runRes.StdOut, runRes.StdErr }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (!runRes.IsSuccess)
        {
            return new ConversionResult(false, false, runRes.Cancelled, null,
                runRes.Cancelled ? "Cancelado." : $"{engineLabel} devolvió un error al convertir.",
                runRes.CommandLineDisplay, techLog, sw.Elapsed);
        }

        onProgress?.Invoke(100);
        return new ConversionResult(true, false, false, request.Destination.DisplayPath,
            $"Convertido a {request.TargetExtension.TrimStart('.').ToUpperInvariant()} con {engineLabel}.",
            runRes.CommandLineDisplay, techLog, sw.Elapsed);
    }
}
