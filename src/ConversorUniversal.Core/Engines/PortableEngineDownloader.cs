using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ConversorUniversal.Core.Settings;

namespace ConversorUniversal.Core.Engines;

public sealed record EngineInstallResult(
    bool Success,
    string EngineId,
    string MethodUsed,
    string? InstalledExecutablePath,
    string Message,
    string TechnicalLog);

public sealed class PortableEngineDownloader
{
    private readonly EngineDiscoveryService _discovery;
    private readonly ProcessRunner _runner;

    public PortableEngineDownloader(EngineDiscoveryService discovery, ProcessRunner? runner = null)
    {
        _discovery = discovery;
        _runner = runner ?? new ProcessRunner();
    }

    public static bool VerifySha256(string filePath, string expectedSha256Hex)
    {
        if (string.IsNullOrWhiteSpace(expectedSha256Hex))
        {
            return true;
        }

        using var stream = File.OpenRead(filePath);
        var hash = SHA256.HashData(stream);
        var actualHex = Convert.ToHexString(hash);
        return string.Equals(actualHex, expectedSha256Hex.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public static string? ExtractZipToEngineFolder(string zipPath, string targetEngineDir, IReadOnlyList<string> expectedExecutables)
    {
        if (Directory.Exists(targetEngineDir))
        {
            Directory.Delete(targetEngineDir, recursive: true);
        }

        Directory.CreateDirectory(targetEngineDir);
        ZipFile.ExtractToDirectory(zipPath, targetEngineDir, overwriteFiles: true);

        foreach (var exe in expectedExecutables)
        {
            var found = Directory.EnumerateFiles(targetEngineDir, exe, SearchOption.AllDirectories).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(found))
            {
                return found;
            }
        }

        return null;
    }

    public async Task<EngineInstallResult> InstallBestMethodAsync(
        EngineDefinition engine,
        string enginesBinDir,
        Action<double, string>? onProgress = null,
        Action<string>? onLogLine = null,
        CancellationToken cancellationToken = default)
    {
        var log = new StringBuilder();
        void Emit(string msg)
        {
            log.AppendLine(msg);
            onLogLine?.Invoke(msg);
        }

        // 1. Prioridad: descarga portable directa a bin/<engineId>/ (sin permisos de administrador ni winget)
        if (engine.SupportsDirectPortableDownload)
        {
            try
            {
                onProgress?.Invoke(5, $"Resolviendo descarga portable de {engine.DisplayName}…");
                var downloadUrl = await ResolveDownloadUrlAsync(engine, cancellationToken).ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(downloadUrl))
                {
                    Emit($"[Portable] Descargando {engine.DisplayName} desde {downloadUrl}");
                    var tempDir = Path.Combine(Path.GetTempPath(), "recast_dl_" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(tempDir);

                    try
                    {
                        var fileName = Path.GetFileName(new Uri(downloadUrl).LocalPath);
                        if (string.IsNullOrWhiteSpace(fileName)) fileName = engine.Id + ".zip";
                        var downloadedFile = Path.Combine(tempDir, fileName);

                        await DownloadFileWithProgressAsync(downloadUrl, downloadedFile,
                            pct => onProgress?.Invoke(10 + pct * 0.70, $"Descargando {engine.DisplayName} ({pct:0}%)…"),
                            cancellationToken).ConfigureAwait(false);

                        if (!string.IsNullOrWhiteSpace(engine.ExpectedSha256) && !VerifySha256(downloadedFile, engine.ExpectedSha256))
                        {
                            Emit($"[Portable] Fallo de integridad SHA-256 para {engine.DisplayName}.");
                            return new EngineInstallResult(false, engine.Id, "PortableDirect", null,
                                $"Verificación SHA-256 fallida para {engine.DisplayName}.", log.ToString());
                        }

                        var targetEngineDir = Path.Combine(enginesBinDir, engine.Id);
                        Directory.CreateDirectory(enginesBinDir);
                        onProgress?.Invoke(85, $"Extrayendo {engine.DisplayName} en bin/…");

                        string? installedExe;
                        if (fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                        {
                            installedExe = ExtractZipToEngineFolder(downloadedFile, targetEngineDir, engine.ExecutableNames);
                        }
                        else if (fileName.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
                        {
                            installedExe = await Extract7zArchiveToEngineFolderAsync(
                                downloadedFile, targetEngineDir, enginesBinDir, engine.ExecutableNames, Emit, cancellationToken).ConfigureAwait(false);
                        }
                        else if (engine.Id.Equals("ghostscript", StringComparison.OrdinalIgnoreCase) &&
                                 fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            installedExe = await ExtractGhostscriptInstallerPortablyAsync(
                                downloadedFile, targetEngineDir, enginesBinDir, engine.ExecutableNames, Emit, cancellationToken).ConfigureAwait(false);
                        }
                        else
                        {
                            Directory.CreateDirectory(targetEngineDir);
                            var destExe = Path.Combine(targetEngineDir, fileName);
                            File.Copy(downloadedFile, destExe, overwrite: true);
                            installedExe = destExe;
                        }

                        if (!string.IsNullOrWhiteSpace(installedExe) && File.Exists(installedExe))
                        {
                            onProgress?.Invoke(100, $"{engine.DisplayName} listo en bin/.");
                            Emit($"[Portable] Instalado correctamente en: {installedExe}");
                            return new EngineInstallResult(true, engine.Id, "PortableDirect", installedExe,
                                $"{engine.DisplayName} instalado en modo portable (sin permisos de administrador).",
                                log.ToString());
                        }

                        Emit($"[Portable] Descarga extraída pero no se encontró el ejecutable esperado; probando respaldo winget…");
                    }
                    finally
                    {
                        try { Directory.Delete(tempDir, recursive: true); } catch { }
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Emit($"[Portable] Descarga directa no disponible ({ex.Message}); usando respaldo winget…");
            }
        }

        // 2. Respaldo: winget (útil para suites pesadas como LibreOffice, Tesseract o Ghostscript)
        onProgress?.Invoke(20, $"Instalando {engine.DisplayName} vía winget…");
        Emit($"[winget] Instalando {engine.DisplayName} ({engine.WingetId})…");
        var wingetRes = await _discovery.InstallWithWingetAsync(engine, Emit, cancellationToken).ConfigureAwait(false);
        if (wingetRes.IsSuccess)
        {
            onProgress?.Invoke(100, $"{engine.DisplayName} instalado.");
            return new EngineInstallResult(true, engine.Id, "Winget", null,
                $"{engine.DisplayName} instalado correctamente vía winget.", log.ToString());
        }

        var errDetail = !string.IsNullOrWhiteSpace(wingetRes.StdErr) ? wingetRes.StdErr : wingetRes.StdOut;
        var firstErrLine = errDetail
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() ?? $"código {wingetRes.ExitCode}";
        return new EngineInstallResult(false, engine.Id, "Winget", null,
            $"No se pudo instalar {engine.DisplayName}: {firstErrLine}", log.ToString());
    }

    public async Task<IReadOnlyList<EngineInstallResult>> InstallPackAsync(
        EnginePack pack,
        IReadOnlyList<EngineStatus> currentStatuses,
        string enginesBinDir,
        Action<double, string>? onProgress = null,
        Action<string>? onLogLine = null,
        CancellationToken cancellationToken = default)
    {
        var targets = currentStatuses
            .Where(s => !s.IsInstalled && (pack == EnginePack.Full
                ? s.Definition.Pack is EnginePack.Essential or EnginePack.Full
                : s.Definition.Pack == EnginePack.Essential))
            .Select(s => s.Definition)
            .ToList();

        var results = new List<EngineInstallResult>();
        if (targets.Count == 0)
        {
            onProgress?.Invoke(100, "Todos los motores del pack ya están instalados.");
            return results;
        }

        for (var i = 0; i < targets.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var engine = targets[i];
            var basePct = (double)i / targets.Count * 100.0;
            var slice = 100.0 / targets.Count;

            var res = await InstallBestMethodAsync(
                engine,
                enginesBinDir,
                (subPct, msg) => onProgress?.Invoke(basePct + (subPct / 100.0) * slice, $"[{i + 1}/{targets.Count}] {msg}"),
                onLogLine,
                cancellationToken).ConfigureAwait(false);

            results.Add(res);
        }

        onProgress?.Invoke(100, "Instalación del pack finalizada.");
        return results;
    }

    private static async Task<string?> ResolveDownloadUrlAsync(EngineDefinition engine, CancellationToken ct)
    {
        var url = engine.DirectPortableApiOrUrl;
        if (string.IsNullOrWhiteSpace(url)) return null;

        if (!url.Contains("api.github.com/repos/", StringComparison.OrdinalIgnoreCase))
        {
            return url;
        }

        using var http = CreateHttpClient(TimeSpan.FromSeconds(20));
        using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;

        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var pattern = engine.AssetNamePattern ?? ".zip";
        var requiredExt = pattern.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? ".exe"
            : pattern.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)
                ? ".7z"
                : ".zip";

        foreach (var asset in assets.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
            if (name.Contains(pattern, StringComparison.OrdinalIgnoreCase) &&
                name.EndsWith(requiredExt, StringComparison.OrdinalIgnoreCase))
            {
                return asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
            }
        }

        return null;
    }

    private async Task<string?> Extract7zArchiveToEngineFolderAsync(
        string archive7zPath,
        string targetEngineDir,
        string enginesBinDir,
        IReadOnlyList<string> expectedExecutables,
        Action<string> emit,
        CancellationToken ct)
    {
        var extractor = await Ensure7zExtractorAsync(enginesBinDir, requireNsisSupport: false, emit, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(extractor))
        {
            emit("[Portable] No se pudo obtener 7zr/7za para descomprimir el archivo .7z.");
            return null;
        }

        // If extractor itself lives inside targetEngineDir (e.g. upgrading 7zr.exe -> 7za.exe), copy to temp first!
        string? tempExtractorDir = null;
        if (extractor.StartsWith(targetEngineDir, StringComparison.OrdinalIgnoreCase))
        {
            tempExtractorDir = Path.Combine(Path.GetTempPath(), "recast_extcopy_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tempExtractorDir);
            var copiedExe = Path.Combine(tempExtractorDir, Path.GetFileName(extractor));
            File.Copy(extractor, copiedExe, overwrite: true);
            extractor = copiedExe;
        }

        try
        {
            if (Directory.Exists(targetEngineDir))
            {
                try { Directory.Delete(targetEngineDir, recursive: true); } catch { }
            }

            Directory.CreateDirectory(targetEngineDir);
            var res = await _runner.RunAsync(
                new ProcessRunRequest(extractor, ["x", archive7zPath, $"-o{targetEngineDir}", "-y"]),
                emit,
                ct).ConfigureAwait(false);

            if (!res.IsSuccess)
            {
                emit($"[Portable] Falló la extracción .7z: {res.StdErr}");
                return null;
            }

            return FindPreferredExecutable(targetEngineDir, expectedExecutables);
        }
        finally
        {
            if (tempExtractorDir is not null)
            {
                try { Directory.Delete(tempExtractorDir, recursive: true); } catch { }
            }
        }
    }

    private async Task<string?> ExtractGhostscriptInstallerPortablyAsync(
        string gsInstallerExePath,
        string targetEngineDir,
        string enginesBinDir,
        IReadOnlyList<string> expectedExecutables,
        Action<string> emit,
        CancellationToken ct)
    {
        // 1. Prefer 100% portable NSIS extraction via 7za.exe/7z.exe (zero UAC, zero admin, zero GUI!)
        var extractor = await Ensure7zExtractorAsync(enginesBinDir, requireNsisSupport: true, emit, ct).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(extractor))
        {
            if (Directory.Exists(targetEngineDir))
            {
                try { Directory.Delete(targetEngineDir, recursive: true); } catch { }
            }

            Directory.CreateDirectory(targetEngineDir);
            emit($"[Portable] Extrayendo Ghostscript sin admin mediante {Path.GetFileName(extractor)}…");
            var extract = await _runner.RunAsync(
                new ProcessRunRequest(extractor, ["x", gsInstallerExePath, $"-o{targetEngineDir}", "-y"]),
                emit,
                ct).ConfigureAwait(false);

            var found = FindPreferredExecutable(targetEngineDir, expectedExecutables);
            if (!string.IsNullOrWhiteSpace(found))
            {
                return found;
            }

            emit($"[Portable] Extracción NSIS no encontró gswin64c.exe (exit={extract.ExitCode}).");
        }

        // 2. Fallback: silent NSIS install to a no-space temp dir, then copy into bin/ghostscript
        var tempInstallDir = Path.Combine(Path.GetTempPath(), "recast_gs_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(tempInstallDir);
            emit("[Portable] Ejecutando instalador silencioso de Ghostscript (/S)…");
            var run = await _runner.RunAsync(
                new ProcessRunRequest(gsInstallerExePath, ["/S", "/NCRC", $"/D={tempInstallDir}"]),
                emit,
                ct).ConfigureAwait(false);

            var foundInTemp = FindPreferredExecutable(tempInstallDir, expectedExecutables);
            if (!string.IsNullOrWhiteSpace(foundInTemp))
            {
                if (Directory.Exists(targetEngineDir))
                {
                    try { Directory.Delete(targetEngineDir, recursive: true); } catch { }
                }

                CopyDirectoryRecursive(tempInstallDir, targetEngineDir);
                return FindPreferredExecutable(targetEngineDir, expectedExecutables);
            }

            emit($"[Portable] Instalador silencioso Ghostscript no generó gswin64c.exe (exit={run.ExitCode}).");
        }
        finally
        {
            try { if (Directory.Exists(tempInstallDir)) Directory.Delete(tempInstallDir, recursive: true); } catch { }
        }

        return null;
    }

    private async Task<string?> Ensure7zExtractorAsync(
        string enginesBinDir,
        bool requireNsisSupport,
        Action<string> emit,
        CancellationToken ct)
    {
        // Check if full 7z.exe or 7za.exe is already installed
        var status = await _discovery.ProbeByIdAsync("7zip", ct).ConfigureAwait(false);
        if (status is { IsInstalled: true, ResolvedPath: not null })
        {
            var exeName = Path.GetFileName(status.ResolvedPath);
            if (!requireNsisSupport || !exeName.Equals("7zr.exe", StringComparison.OrdinalIgnoreCase))
            {
                return status.ResolvedPath;
            }
        }

        // Download lightweight 7zr.exe into temp to extract 7z*-extra.7z (which contains x64\7za.exe supporting NSIS + ZIP + TAR + GZ + BZ2)
        var tempBoot = Path.Combine(Path.GetTempPath(), "recast_7zboot_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempBoot);
        try
        {
            var sevenZrPath = Path.Combine(tempBoot, "7zr.exe");
            emit("[Portable] Descargando extractor auxiliar 7zr.exe…");
            await DownloadFileWithProgressAsync("https://www.7-zip.org/a/7zr.exe", sevenZrPath, _ => { }, ct).ConfigureAwait(false);

            if (!requireNsisSupport)
            {
                return sevenZrPath;
            }

            var sevenZipDef = EngineCatalog.All.First(e => e.Id == "7zip");
            var extraUrl = await ResolveDownloadUrlAsync(sevenZipDef, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(extraUrl)) return null;

            var extra7z = Path.Combine(tempBoot, "7z-extra.7z");
            await DownloadFileWithProgressAsync(extraUrl, extra7z, _ => { }, ct).ConfigureAwait(false);

            var target7zDir = Path.Combine(enginesBinDir, "7zip");
            Directory.CreateDirectory(target7zDir);
            var res = await _runner.RunAsync(
                new ProcessRunRequest(sevenZrPath, ["x", extra7z, $"-o{target7zDir}", "-y"]),
                emit,
                ct).ConfigureAwait(false);

            if (res.IsSuccess)
            {
                return FindPreferredExecutable(target7zDir, ["7z.exe", "7za.exe"]);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            emit($"[Portable] Error preparando extractor 7za: {ex.Message}");
        }

        return null;
    }

    private static string? FindPreferredExecutable(string rootDir, IReadOnlyList<string> executableNames)
    {
        if (!Directory.Exists(rootDir)) return null;
        foreach (var exe in executableNames)
        {
            var candidates = Directory.EnumerateFiles(rootDir, exe, SearchOption.AllDirectories).ToList();
            // Prefer x64 builds when multiple architectures exist (e.g. 7z-extra has x64\7za.exe and 7za.exe)
            var x64 = candidates.FirstOrDefault(p => p.Contains("x64", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(x64)) return x64;
            if (candidates.Count > 0) return candidates[0];
        }

        return null;
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destinationDir, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var dir in Directory.EnumerateDirectories(sourceDir))
        {
            CopyDirectoryRecursive(dir, Path.Combine(destinationDir, Path.GetFileName(dir)));
        }
    }

    private static async Task DownloadFileWithProgressAsync(
        string url,
        string destinationPath,
        Action<double> onPercent,
        CancellationToken ct)
    {
        using var http = CreateHttpClient(TimeSpan.FromMinutes(10));
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength ?? -1L;
        await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var output = File.Create(destinationPath);

        var buffer = new byte[81920];
        long readTotal = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            readTotal += read;
            if (totalBytes > 0)
            {
                onPercent(Math.Clamp((double)readTotal / totalBytes * 100.0, 0, 100));
            }
        }
    }

    private static HttpClient CreateHttpClient(TimeSpan timeout)
    {
        var http = new HttpClient { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Recast", AppVersionInfo.Current));
        return http;
    }
}
