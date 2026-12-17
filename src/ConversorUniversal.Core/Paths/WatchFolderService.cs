using System.Collections.Concurrent;
using System.Diagnostics;

namespace ConversorUniversal.Core.Paths;

public sealed class WatchFolderService : IDisposable
{
    private static readonly HashSet<string> IgnoredExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".tmp", ".part", ".crdownload", ".opdownload", ".partial"
    };

    private readonly object _sync = new();
    private readonly ConcurrentDictionary<string, DateTime> _recentEvents = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _pendingPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _stabilityDelayMs;
    private readonly int _maxWaitMs;
    private FileSystemWatcher? _watcher;
    private CancellationTokenSource? _watchCts;
    private bool _disposed;

    public WatchFolderService(int stabilityDelayMs = 400, int maxWaitMs = 300_000)
    {
        _stabilityDelayMs = Math.Clamp(stabilityDelayMs, 50, 5000);
        _maxWaitMs = Math.Clamp(maxWaitMs, 1000, 3_600_000);
    }

    public event EventHandler<string>? FileDetected;
    public event EventHandler<string>? WatcherError;

    public bool IsRunning => _watcher is { EnableRaisingEvents: true };
    public string? WatchedFolder { get; private set; }

    public bool Start(string folderPath)
    {
        lock (_sync)
        {
            StopInternal();

            if (string.IsNullOrWhiteSpace(folderPath))
            {
                return false;
            }

            try
            {
                Directory.CreateDirectory(folderPath);

                var watcher = new FileSystemWatcher(folderPath)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.Size
                };

                watcher.Created += OnFileEvent;
                watcher.Renamed += OnRenamedEvent;
                watcher.Error += OnWatcherError;
                watcher.EnableRaisingEvents = true;

                _watchCts = new CancellationTokenSource();
                _watcher = watcher;
                WatchedFolder = folderPath;
                return true;
            }
            catch (Exception ex)
            {
                WatcherError?.Invoke(this, $"No se pudo iniciar Watch Folder en '{folderPath}': {ex.Message}");
                return false;
            }
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            StopInternal();
        }
    }

    private void StopInternal()
    {
        try { _watchCts?.Cancel(); } catch { }
        try { _watchCts?.Dispose(); } catch { }
        _watchCts = null;

        if (_watcher is null)
        {
            return;
        }

        _watcher.EnableRaisingEvents = false;
        _watcher.Created -= OnFileEvent;
        _watcher.Renamed -= OnRenamedEvent;
        _watcher.Error -= OnWatcherError;
        _watcher.Dispose();
        _watcher = null;
        WatchedFolder = null;
        _recentEvents.Clear();
        _pendingPaths.Clear();
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        ScheduleEmission(e.FullPath);
    }

    private void OnRenamedEvent(object sender, RenamedEventArgs e)
    {
        ScheduleEmission(e.FullPath);
    }

    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        WatcherError?.Invoke(this, $"Error en Watch Folder: {e.GetException().Message}");
    }

    private void ScheduleEmission(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || ShouldIgnoreFile(fullPath))
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (_recentEvents.TryGetValue(fullPath, out var lastSeen) && (now - lastSeen).TotalMilliseconds < 1200)
        {
            return;
        }

        // Deduplicate concurrent stability waiters for the same path
        if (!_pendingPaths.TryAdd(fullPath, 0))
        {
            return;
        }

        _recentEvents[fullPath] = now;
        var ct = _watchCts?.Token ?? CancellationToken.None;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(Math.Min(_stabilityDelayMs, 300), ct).ConfigureAwait(false);
                if (_disposed || !IsRunning || ct.IsCancellationRequested)
                {
                    return;
                }

                if (await WaitUntilFileStableAsync(fullPath, _stabilityDelayMs, _maxWaitMs, ct).ConfigureAwait(false))
                {
                    if (!_disposed && IsRunning && !ct.IsCancellationRequested)
                    {
                        FileDetected?.Invoke(this, fullPath);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped or disposed cleanly.
            }
            finally
            {
                _pendingPaths.TryRemove(fullPath, out _);
            }
        }, ct);
    }

    private static bool ShouldIgnoreFile(string path)
    {
        var name = Path.GetFileName(path);
        if (string.IsNullOrWhiteSpace(name) || name.StartsWith("~$", StringComparison.Ordinal))
        {
            return true;
        }

        var ext = Path.GetExtension(name);
        return !string.IsNullOrEmpty(ext) && IgnoredExtensions.Contains(ext);
    }

    /// <summary>
    /// Waits asynchronously until the file has no active writer (FileShare.Read succeeds)
    /// AND its byte length has remained unchanged across consecutive checks.
    /// Prevents premature enqueueing during large multi-GB file copies.
    /// </summary>
    public static async Task<bool> WaitUntilFileStableAsync(
        string path,
        int stabilityDelayMs = 400,
        int maxWaitMs = 300_000,
        CancellationToken ct = default)
    {
        var extended = WindowsPathHelper.ToExtendedPath(path);
        var sw = Stopwatch.StartNew();
        long? previousLength = null;
        var stablePolls = 0;

        while (sw.ElapsedMilliseconds < maxWaitMs)
        {
            ct.ThrowIfCancellationRequested();

            if (!File.Exists(extended))
            {
                return false;
            }

            try
            {
                // FileShare.Read fails with IOException on Windows if any process still has the file open for writing!
                using var stream = new FileStream(extended, FileMode.Open, FileAccess.Read, FileShare.Read);
                var currentLength = stream.Length;

                if (previousLength.HasValue && previousLength.Value == currentLength)
                {
                    stablePolls++;
                    var requiredPolls = currentLength > 0 ? 1 : 2;
                    if (stablePolls >= requiredPolls)
                    {
                        return true;
                    }
                }
                else
                {
                    previousLength = currentLength;
                    stablePolls = 0;
                }
            }
            catch (IOException)
            {
                // File is still locked by an active writer; reset stability counter and wait.
                previousLength = null;
                stablePolls = 0;
            }
            catch (UnauthorizedAccessException)
            {
                previousLength = null;
                stablePolls = 0;
            }
            catch
            {
                return false;
            }

            await Task.Delay(stabilityDelayMs, ct).ConfigureAwait(false);
        }

        return false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }
}
