using System.Collections.Concurrent;

namespace ConversorUniversal.Core.Paths;

public sealed class WatchFolderService : IDisposable
{
    private static readonly HashSet<string> IgnoredExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".tmp", ".part", ".crdownload", ".opdownload", ".partial"
    };

    private readonly object _sync = new();
    private readonly ConcurrentDictionary<string, DateTime> _recentEvents = new(StringComparer.OrdinalIgnoreCase);
    private FileSystemWatcher? _watcher;
    private bool _disposed;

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

        _recentEvents[fullPath] = now;

        _ = Task.Run(async () =>
        {
            await Task.Delay(600).ConfigureAwait(false);
            if (_disposed || !IsRunning)
            {
                return;
            }

            if (await WaitUntilFileReadableAsync(fullPath).ConfigureAwait(false))
            {
                FileDetected?.Invoke(this, fullPath);
            }
        });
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

    private static async Task<bool> WaitUntilFileReadableAsync(string path)
    {
        var extended = WindowsPathHelper.ToExtendedPath(path);
        for (var attempt = 0; attempt < 8; attempt++)
        {
            if (!File.Exists(extended))
            {
                return false;
            }

            try
            {
                using var stream = new FileStream(extended, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                return true;
            }
            catch (IOException)
            {
                await Task.Delay(250).ConfigureAwait(false);
            }
            catch
            {
                return false;
            }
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
