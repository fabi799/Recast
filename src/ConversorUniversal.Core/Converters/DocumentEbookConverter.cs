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

    public static string ResolveSilentSofficePath(string sofficePath)
    {
        if (string.IsNullOrWhiteSpace(sofficePath)) return sofficePath;
        if (sofficePath.EndsWith("soffice.exe", StringComparison.OrdinalIgnoreCase))
        {
            var comSibling = Path.Combine(Path.GetDirectoryName(sofficePath) ?? string.Empty, "soffice.com");
            if (File.Exists(comSibling))
            {
                return comSibling;
            }
        }

        return sofficePath;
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
            "--nodefault",
            "--nofirststartwizard",
            "--norestore",
            $"-env:UserInstallation={profileUri}",
            "--convert-to", ext,
            "--outdir", tempOutDir,
            WindowsPathHelper.ToCliSafePath(inputPath)
        ];
    }

    public static IReadOnlyList<string> BuildPandocArgs(string inputPath, string outputPath, string targetExtension)
    {
        var ext = targetExtension.TrimStart('.').ToLowerInvariant();
        var args = new List<string> { WindowsPathHelper.ToCliSafePath(inputPath) };

        if (ext == "txt")
        {
            args.Add("-t");
            args.Add("plain");
        }
        else if (ext is "html" or "tex" or "epub")
        {
            args.Add("--standalone");
        }

        args.Add("-o");
        args.Add(WindowsPathHelper.ToCliSafePath(outputPath));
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

        var targetNorm = request.TargetExtension.Trim().TrimStart('.').ToLowerInvariant();
        if (targetNorm == "pdf" && !exeName.Contains("soffice") && !exeName.Contains("ebook-convert"))
        {
            return await ConvertMarkupToPdfAsync(request, engineExecutablePath, onProgress, onLogLine, cancellationToken).ConfigureAwait(false);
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

    private async Task<ConversionResult> ConvertMarkupToPdfAsync(
        ConversionRequest request,
        string pandocPath,
        Action<double>? onProgress,
        Action<string>? onLogLine,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var tempRoot = Path.Combine(Path.GetTempPath(), "recast_md2pdf_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempRoot);
            var isHtmlSource = request.Source.FormatId.Equals("html", StringComparison.OrdinalIgnoreCase);
            string htmlInputPath;

            if (isHtmlSource)
            {
                htmlInputPath = request.Source.FilePath;
            }
            else
            {
                onProgress?.Invoke(30);
                onLogLine?.Invoke("Preparando HTML intermedio con Pandoc...");
                htmlInputPath = Path.Combine(tempRoot, "rendered.html");
                var pandocRes = await _runner.RunAsync(
                    new ProcessRunRequest(pandocPath, BuildPandocArgs(request.Source.FilePath, htmlInputPath, ".html")),
                    onLogLine,
                    ct).ConfigureAwait(false);

                if (!pandocRes.IsSuccess || !File.Exists(htmlInputPath))
                {
                    sw.Stop();
                    return new ConversionResult(false, false, pandocRes.Cancelled, null,
                        "Pandoc falló al preparar el documento para PDF.", pandocRes.CommandLineDisplay, pandocRes.StdErr, sw.Elapsed);
                }
            }

            var edgeExe = Pdf.ToPdf.PdfConvertToService.FindMicrosoftEdgeExecutable();
            if (string.IsNullOrWhiteSpace(edgeExe))
            {
                sw.Stop();
                return new ConversionResult(false, false, false, null,
                    "No se encontró Microsoft Edge para renderizar HTML/Markdown a PDF.", string.Empty, string.Empty, sw.Elapsed);
            }

            var outDir = Path.GetDirectoryName(request.Destination.OutputPath);
            if (!string.IsNullOrWhiteSpace(outDir)) Directory.CreateDirectory(outDir);

            onProgress?.Invoke(65);
            onLogLine?.Invoke("Renderizando PDF con Microsoft Edge headless...");
            var edgeArgs = Pdf.ToPdf.PdfConvertToService.BuildEdgeHtmlToPdfArgs(htmlInputPath, request.Destination.DisplayPath);
            var edgeRes = await _runner.RunAsync(new ProcessRunRequest(edgeExe, edgeArgs), onLogLine, ct).ConfigureAwait(false);
            sw.Stop();

            if (!edgeRes.IsSuccess || !File.Exists(request.Destination.OutputPath) || new FileInfo(request.Destination.OutputPath).Length == 0)
            {
                return new ConversionResult(false, false, edgeRes.Cancelled, null,
                    "Edge headless no pudo generar el PDF.", edgeRes.CommandLineDisplay, edgeRes.StdErr, sw.Elapsed);
            }

            onProgress?.Invoke(100);
            return new ConversionResult(true, false, false, request.Destination.DisplayPath,
                "Documento convertido a PDF (Edge headless).", edgeRes.CommandLineDisplay, edgeRes.StdOut, sw.Elapsed);
        }
        finally
        {
            try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); } catch { }
        }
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
            var silentSoffice = ResolveSilentSofficePath(sofficePath);
            var runRes = await _runner.RunAsync(new ProcessRunRequest(silentSoffice, args), onLogLine, ct).ConfigureAwait(false);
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

            if (string.IsNullOrWhiteSpace(produced) || !File.Exists(produced) || new FileInfo(produced).Length == 0)
            {
                sw.Stop();
                var detail = string.IsNullOrWhiteSpace(techLog) ? "Archivo de salida vacío o no generado." : techLog;
                return new ConversionResult(false, false, false, null,
                    $"LibreOffice no generó el archivo {targetExt.ToUpperInvariant()} esperado: {detail}",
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
