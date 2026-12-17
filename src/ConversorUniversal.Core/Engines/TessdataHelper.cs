using System.Net.Http.Headers;
using ConversorUniversal.Core.Settings;

namespace ConversorUniversal.Core.Engines;

public sealed record TessdataDownloadResult(
    bool Success,
    IReadOnlyList<string> DownloadedFiles,
    string Message,
    string ExecutedCommand,
    string TechnicalLog);

public static class TessdataHelper
{
    public static string? ResolveTessdataDirectory(
        string enginesBinDir,
        string? tesseractExePath,
        string? preferredLanguageSpec = null)
    {
        var candidates = new List<string>();

        if (!string.IsNullOrWhiteSpace(enginesBinDir))
        {
            candidates.Add(Path.Combine(enginesBinDir, "tessdata"));
        }

        if (!string.IsNullOrWhiteSpace(tesseractExePath))
        {
            var tessRoot = Path.GetDirectoryName(tesseractExePath);
            if (!string.IsNullOrWhiteSpace(tessRoot))
            {
                candidates.Add(Path.Combine(tessRoot, "tessdata"));
            }
        }

        var envPrefix = Environment.GetEnvironmentVariable("TESSDATA_PREFIX");
        if (!string.IsNullOrWhiteSpace(envPrefix))
        {
            candidates.Add(envPrefix);
            candidates.Add(Path.Combine(envPrefix, "tessdata"));
        }

        var distinctCandidates = candidates.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // If a specific language spec (e.g. "spa+cat") is requested, prefer any directory that already has ALL requested codes
        if (!string.IsNullOrWhiteSpace(preferredLanguageSpec))
        {
            var requiredCodes = ParseLanguageCodes(preferredLanguageSpec);
            foreach (var dir in distinctCandidates)
            {
                if (Directory.Exists(dir) &&
                    requiredCodes.All(code => File.Exists(Path.Combine(dir, code + ".traineddata"))))
                {
                    return dir;
                }
            }
        }

        foreach (var dir in distinctCandidates)
        {
            if (Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.traineddata").Any())
            {
                return dir;
            }
        }

        return distinctCandidates.FirstOrDefault(Directory.Exists);
    }

    public static IReadOnlyList<string> FindMissingLanguages(string languageSpec, string? tessdataDir)
    {
        var codes = ParseLanguageCodes(languageSpec);

        if (string.IsNullOrWhiteSpace(tessdataDir) || !Directory.Exists(tessdataDir))
        {
            return codes;
        }

        return codes
            .Where(code => !File.Exists(Path.Combine(tessdataDir, code + ".traineddata")))
            .ToList();
    }

    public static IReadOnlyList<string> ParseLanguageCodes(string? languageSpec)
    {
        return (string.IsNullOrWhiteSpace(languageSpec) ? "spa" : languageSpec)
            .Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(c => c.ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static async Task<TessdataDownloadResult> DownloadTrainedDataAsync(
        string languageSpec,
        string enginesBinDir,
        Action<double, string>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        var codes = ParseLanguageCodes(languageSpec);
        var tessdataDir = Path.Combine(enginesBinDir, "tessdata");
        Directory.CreateDirectory(tessdataDir);

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Recast", AppVersionInfo.Current));

            var downloaded = new List<string>();
            for (var i = 0; i < codes.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var code = codes[i].ToLowerInvariant();
                var dest = Path.Combine(tessdataDir, $"{code}.traineddata");
                if (File.Exists(dest))
                {
                    downloaded.Add(dest);
                    continue;
                }

                var url = $"https://github.com/tesseract-ocr/tessdata_fast/raw/main/{code}.traineddata";
                onProgress?.Invoke(((double)i / codes.Count) * 100.0, $"Descargando modelo OCR '{code}.traineddata' en bin/tessdata/…");

                using var response = await http.GetAsync(url, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    return new TessdataDownloadResult(
                        false,
                        [],
                        $"No se pudo descargar el idioma '{code}.traineddata' (HTTP {(int)response.StatusCode}).",
                        $"GET {url}",
                        string.Empty);
                }

                var tempFile = dest + ".tmp";
                await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
                await using (var output = File.Create(tempFile))
                {
                    await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
                }

                File.Move(tempFile, dest, overwrite: true);
                downloaded.Add(dest);
            }

            onProgress?.Invoke(100, "Modelos de idioma OCR listos.");
            return new TessdataDownloadResult(
                true,
                downloaded,
                $"Idioma(s) OCR '{string.Join("+", codes)}' descargados en bin/tessdata/.",
                $"download tessdata_fast ({string.Join("+", codes)})",
                $"Carpeta: {tessdataDir}");
        }
        catch (Exception ex)
        {
            return new TessdataDownloadResult(
                false,
                [],
                $"Error al descargar modelo OCR: {ex.Message}",
                string.Empty,
                ex.ToString());
        }
    }
}
