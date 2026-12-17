using System.Diagnostics;
using System.Text;
using ConversorUniversal.Core.Engines;

namespace ConversorUniversal.Core.Converters;

public sealed class ArchiveConverter : IFileConverter
{
    private static readonly HashSet<string> SingleStreamTargets = new(StringComparer.OrdinalIgnoreCase)
    {
        ".gz", ".bz2", ".xz", ".zst"
    };

    private readonly ProcessRunner _runner;

    public ArchiveConverter(ProcessRunner? runner = null)
    {
        _runner = runner ?? new ProcessRunner();
    }

    public static IReadOnlyList<string> BuildExtractArgs(string inputPath, string tempExtractDir)
    {
        return ["x", inputPath, $"-o{tempExtractDir}", "-y"];
    }

    public static IReadOnlyList<string> BuildPackArgs(string targetExtension, string outputPath, string sourcePattern = "*")
    {
        var typeFlag = targetExtension.TrimStart('.').ToLowerInvariant() switch
        {
            "zip" => "-tzip",
            "7z" => "-t7z",
            "tar" => "-ttar",
            "gz" => "-tgzip",
            "bz2" => "-tbzip2",
            "xz" => "-txz",
            "zst" => "-tzstd",
            _ => "-tzip"
        };

        return ["a", typeFlag, "-y", outputPath, sourcePattern];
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
                "Motor requerido no encontrado: 7-Zip. Instálalo desde la pestaña Motores.",
                string.Empty, "7z.exe no disponible.", TimeSpan.Zero);
        }

        var sw = Stopwatch.StartNew();
        var log = new StringBuilder();
        var tempDir = Path.Combine(Path.GetTempPath(), "recast_7z_" + Guid.NewGuid().ToString("N"));
        string? intermediateTar = null;
        var commands = new List<string>();

        try
        {
            Directory.CreateDirectory(tempDir);
            var outDir = Path.GetDirectoryName(request.Destination.DisplayPath);
            if (!string.IsNullOrWhiteSpace(outDir))
            {
                Directory.CreateDirectory(outDir);
            }

            onProgress?.Invoke(15);
            onLogLine?.Invoke("Extrayendo archivo de origen con 7-Zip...");

            var extractArgs = BuildExtractArgs(request.Source.FilePath, tempDir);
            var extractRes = await _runner.RunAsync(
                new ProcessRunRequest(engineExecutablePath, extractArgs),
                line => { log.AppendLine(line); onLogLine?.Invoke(line); },
                cancellationToken).ConfigureAwait(false);

            commands.Add(extractRes.CommandLineDisplay);
            if (!extractRes.IsSuccess)
            {
                sw.Stop();
                return new ConversionResult(false, false, extractRes.Cancelled, null,
                    extractRes.Cancelled ? "Cancelado." : "7-Zip no pudo extraer el archivo de origen.",
                    string.Join(" && ", commands), log.ToString(), sw.Elapsed);
            }

            onProgress?.Invoke(55);
            onLogLine?.Invoke($"Reempaquetando a {request.TargetExtension.ToUpperInvariant()}...");

            var targetExt = request.TargetExtension.ToLowerInvariant();
            string packSource = "*";
            string workingDir = tempDir;

            if (SingleStreamTargets.Contains(targetExt))
            {
                var entries = Directory.EnumerateFileSystemEntries(tempDir).ToList();
                if (entries.Count == 1 && File.Exists(entries[0]))
                {
                    packSource = Path.GetFileName(entries[0]);
                }
                else
                {
                    // Multi-file content into single-stream compressor: bundle into intermediate .tar first.
                    intermediateTar = Path.Combine(Path.GetTempPath(), "recast_bundle_" + Guid.NewGuid().ToString("N") + ".tar");
                    var tarRes = await _runner.RunAsync(
                        new ProcessRunRequest(engineExecutablePath, BuildPackArgs(".tar", intermediateTar, "*"), tempDir),
                        line => { log.AppendLine(line); onLogLine?.Invoke(line); },
                        cancellationToken).ConfigureAwait(false);

                    commands.Add(tarRes.CommandLineDisplay);
                    if (!tarRes.IsSuccess)
                    {
                        sw.Stop();
                        return new ConversionResult(false, false, tarRes.Cancelled, null,
                            "Error al crear contenedor TAR intermedio.",
                            string.Join(" && ", commands), log.ToString(), sw.Elapsed);
                    }

                    workingDir = Path.GetDirectoryName(intermediateTar)!;
                    packSource = Path.GetFileName(intermediateTar);
                }
            }

            var packArgs = BuildPackArgs(targetExt, request.Destination.DisplayPath, packSource);
            var packRes = await _runner.RunAsync(
                new ProcessRunRequest(engineExecutablePath, packArgs, workingDir),
                line => { log.AppendLine(line); onLogLine?.Invoke(line); },
                cancellationToken).ConfigureAwait(false);

            commands.Add(packRes.CommandLineDisplay);
            sw.Stop();

            if (!packRes.IsSuccess)
            {
                return new ConversionResult(false, false, packRes.Cancelled, null,
                    packRes.Cancelled ? "Cancelado." : "7-Zip falló al crear el archivo destino.",
                    string.Join(" && ", commands), log.ToString(), sw.Elapsed);
            }

            onProgress?.Invoke(100);
            return new ConversionResult(true, false, false, request.Destination.DisplayPath,
                $"Archivo reempaquetado a {targetExt.TrimStart('.').ToUpperInvariant()}.",
                string.Join(" && ", commands), log.ToString(), sw.Elapsed);
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
            try { if (intermediateTar is not null && File.Exists(intermediateTar)) File.Delete(intermediateTar); } catch { }
        }
    }
}
