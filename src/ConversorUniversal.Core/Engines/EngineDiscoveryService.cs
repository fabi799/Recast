using ConversorUniversal.Core.Settings;

namespace ConversorUniversal.Core.Engines;

public sealed class EngineDiscoveryService
{
    private readonly ProcessRunner _runner;
    private readonly string _portableBinDirectory;
    private readonly string? _bundledBinDirectory;
    private readonly string? _pathOverride;

    public EngineDiscoveryService(
        ProcessRunner? runner = null,
        string? portableBinDirectory = null,
        string? pathOverride = null,
        AppRuntimeEnvironment? runtimeEnv = null)
    {
        var env = runtimeEnv ?? AppRuntimeEnvironment.CreateDefault();
        _runner = runner ?? new ProcessRunner();
        _portableBinDirectory = string.IsNullOrWhiteSpace(portableBinDirectory)
            ? env.EnginesBinDirectory
            : portableBinDirectory;
        _bundledBinDirectory = string.IsNullOrWhiteSpace(portableBinDirectory) &&
                               !string.Equals(env.BundledEnginesDirectory, env.EnginesBinDirectory, StringComparison.OrdinalIgnoreCase)
            ? env.BundledEnginesDirectory
            : null;
        _pathOverride = pathOverride;
    }

    public string PortableBinDirectory => _portableBinDirectory;

    public async Task<IReadOnlyList<EngineStatus>> ScanAllAsync(CancellationToken cancellationToken = default)
    {
        var tasks = EngineCatalog.All.Select(engine => ProbeEngineAsync(engine, cancellationToken));
        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    public async Task<EngineStatus?> ProbeByIdAsync(string engineId, CancellationToken cancellationToken = default)
    {
        var def = EngineCatalog.All.FirstOrDefault(e => e.Id.Equals(engineId, StringComparison.OrdinalIgnoreCase));
        if (def is null)
        {
            return null;
        }

        return await ProbeEngineAsync(def, cancellationToken).ConfigureAwait(false);
    }

    public async Task<EngineStatus> ProbeEngineAsync(EngineDefinition engine, CancellationToken cancellationToken = default)
    {
        // 1. Prioridad máxima: carpeta bin/ de usuario o portable (profundidad 6 para poppler/Library/bin/)
        var portableMatch = FindInDirectoryTree(_portableBinDirectory, engine.ExecutableNames, maxDepth: 6);
        if (portableMatch is not null)
        {
            var version = await TryReadVersionAsync(portableMatch, engine.VersionArgs, cancellationToken).ConfigureAwait(false);
            return new EngineStatus(engine, true, portableMatch, EngineSource.PortableBin, version);
        }

        // 1b. Carpeta bin/ embebida junto al ejecutable (Setup.exe con -IncludeEngines)
        if (!string.IsNullOrWhiteSpace(_bundledBinDirectory))
        {
            var bundledMatch = FindInDirectoryTree(_bundledBinDirectory, engine.ExecutableNames, maxDepth: 6);
            if (bundledMatch is not null)
            {
                var version = await TryReadVersionAsync(bundledMatch, engine.VersionArgs, cancellationToken).ConfigureAwait(false);
                return new EngineStatus(engine, true, bundledMatch, EngineSource.PortableBin, version);
            }
        }

        // 2. PATH del sistema
        var pathMatch = FindInSystemPath(engine.ExecutableNames);
        if (pathMatch is not null)
        {
            var version = await TryReadVersionAsync(pathMatch, engine.VersionArgs, cancellationToken).ConfigureAwait(false);
            return new EngineStatus(engine, true, pathMatch, EngineSource.SystemPath, version);
        }

        // 3. Rutas estándar de Windows
        foreach (var root in engine.StandardSearchRoots)
        {
            var standardMatch = FindInDirectoryTree(root, engine.ExecutableNames, maxDepth: 6);
            if (standardMatch is not null)
            {
                var version = await TryReadVersionAsync(standardMatch, engine.VersionArgs, cancellationToken).ConfigureAwait(false);
                return new EngineStatus(engine, true, standardMatch, EngineSource.StandardWindowsPath, version);
            }
        }

        return new EngineStatus(engine, false, null, EngineSource.Missing, "No detectado");
    }

    public async Task<ProcessRunResult> InstallWithWingetAsync(
        EngineDefinition engine,
        Action<string>? onLogLine = null,
        CancellationToken cancellationToken = default)
    {
        var wingetPath = FindInSystemPath(["winget.exe"]) ?? "winget";
        var request = new ProcessRunRequest(
            ExecutablePath: wingetPath,
            Arguments:
            [
                "install",
                "--id", engine.WingetId,
                "--exact",
                "--silent",
                "--disable-interactivity",
                "--accept-package-agreements",
                "--accept-source-agreements"
            ]);

        return await _runner.RunAsync(request, onLogLine, cancellationToken).ConfigureAwait(false);
    }

    private string? FindInSystemPath(IReadOnlyList<string> executableNames)
    {
        var pathEnv = _pathOverride ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var segments = pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var dir in segments)
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (var exe in executableNames)
            {
                var candidate = Path.Combine(dir, exe);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static string? FindInDirectoryTree(string rootDirectory, IReadOnlyList<string> executableNames, int maxDepth)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory) || !Directory.Exists(rootDirectory))
        {
            return null;
        }

        return SearchRecursive(rootDirectory, executableNames, 0, maxDepth);
    }

    private static string? SearchRecursive(string currentDir, IReadOnlyList<string> executableNames, int depth, int maxDepth)
    {
        try
        {
            foreach (var exe in executableNames)
            {
                var direct = Path.Combine(currentDir, exe);
                if (File.Exists(direct))
                {
                    return direct;
                }
            }

            if (depth >= maxDepth)
            {
                return null;
            }

            foreach (var subDir in Directory.EnumerateDirectories(currentDir))
            {
                var found = SearchRecursive(subDir, executableNames, depth + 1, maxDepth);
                if (found is not null)
                {
                    return found;
                }
            }
        }
        catch
        {
            // Ignore access-denied folders in Program Files.
        }

        return null;
    }

    private async Task<string> TryReadVersionAsync(string executablePath, IReadOnlyList<string> versionArgs, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));

            var result = await _runner.RunAsync(
                new ProcessRunRequest(executablePath, versionArgs),
                cancellationToken: timeoutCts.Token).ConfigureAwait(false);

            var combined = !string.IsNullOrWhiteSpace(result.StdOut) ? result.StdOut : result.StdErr;
            if (string.IsNullOrWhiteSpace(combined))
            {
                return "Detectado";
            }

            var firstLine = combined
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault();

            if (string.IsNullOrWhiteSpace(firstLine))
            {
                return "Detectado";
            }

            return firstLine.Length > 72 ? firstLine[..72] + "…" : firstLine;
        }
        catch
        {
            return "Detectado";
        }
    }
}
