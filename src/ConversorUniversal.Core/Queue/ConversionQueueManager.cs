using System.Collections.Concurrent;
using ConversorUniversal.Core.Converters;
using ConversorUniversal.Core.Paths;

namespace ConversorUniversal.Core.Queue;

public sealed class ConversionQueueManager : IDisposable
{
    private readonly UniversalConversionRouter _router;
    private readonly SemaphoreSlim _concurrencyGate;
    private readonly ConcurrentDictionary<Guid, ConversionJobRecord> _jobs = new();
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _jobTokens = new();
    private readonly object _pauseSync = new();
    private TaskCompletionSource<bool> _pauseTcs;
    private CancellationTokenSource _batchCts = new();
    private int _activeWorkers;
    private bool _isPaused;

    public event EventHandler<ConversionJobRecord>? JobUpdated;
    public event EventHandler? QueueStateChanged;

    public bool HasActiveJobs => Volatile.Read(ref _activeWorkers) > 0 ||
                                 _jobs.Values.Any(j => j.Status is JobStatus.Pending or JobStatus.Running or JobStatus.Paused);

    public bool IsPaused => _isPaused;
    public int TotalCount => _jobs.Count;
    public int CompletedCount => _jobs.Values.Count(j => j.Status is JobStatus.Completed or JobStatus.Skipped or JobStatus.Failed or JobStatus.Cancelled);

    public double GlobalProgressPercent
    {
        get
        {
            var snapshot = _jobs.Values.ToList();
            if (snapshot.Count == 0) return 0;
            return snapshot.Average(j => j.Status is JobStatus.Completed or JobStatus.Skipped ? 100.0 : j.ProgressPercent);
        }
    }

    public ConversionQueueManager(UniversalConversionRouter router, int maxConcurrency = 2)
    {
        _router = router;
        _concurrencyGate = new SemaphoreSlim(Math.Max(1, maxConcurrency));
        _pauseTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pauseTcs.TrySetResult(true);
    }

    public async Task<IReadOnlyList<ConversionJobRecord>> RunBatchAsync(
        IEnumerable<ConversionJobRequest> requests,
        OutputRoutingOptions routingOptions,
        string? batchCustomFolder = null,
        CancellationToken externalCancellation = default)
    {
        _jobs.Clear();
        _batchCts.Dispose();
        _batchCts = CancellationTokenSource.CreateLinkedTokenSource(externalCancellation);
        Resume();

        var records = requests.Select(r => new ConversionJobRecord(r)).ToList();
        foreach (var rec in records)
        {
            _jobs[rec.Id] = rec;
            JobUpdated?.Invoke(this, rec);
        }

        QueueStateChanged?.Invoke(this, EventArgs.Empty);

        var tasks = records.Select(rec => ExecuteSingleJobAsync(rec, routingOptions, batchCustomFolder, _batchCts.Token)).ToList();
        await Task.WhenAll(tasks).ConfigureAwait(false);

        QueueStateChanged?.Invoke(this, EventArgs.Empty);
        return records;
    }

    public void Pause()
    {
        lock (_pauseSync)
        {
            if (_isPaused) return;
            _isPaused = true;
            _pauseTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        foreach (var job in _jobs.Values.Where(j => j.Status == JobStatus.Pending))
        {
            job.Status = JobStatus.Paused;
            job.Message = "En pausa";
            JobUpdated?.Invoke(this, job);
        }

        QueueStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Resume()
    {
        lock (_pauseSync)
        {
            if (!_isPaused) return;
            _isPaused = false;
            _pauseTcs.TrySetResult(true);
        }

        foreach (var job in _jobs.Values.Where(j => j.Status == JobStatus.Paused))
        {
            job.Status = JobStatus.Pending;
            job.Message = "En cola";
            JobUpdated?.Invoke(this, job);
        }

        QueueStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void CancelJob(Guid jobId)
    {
        if (_jobTokens.TryGetValue(jobId, out var cts))
        {
            try { cts.Cancel(); } catch { }
        }
    }

    public void CancelAll()
    {
        Resume();
        try { _batchCts.Cancel(); } catch { }
        foreach (var cts in _jobTokens.Values)
        {
            try { cts.Cancel(); } catch { }
        }
    }

    private async Task ExecuteSingleJobAsync(
        ConversionJobRecord job,
        OutputRoutingOptions routingOptions,
        string? batchCustomFolder,
        CancellationToken batchToken)
    {
        using var jobCts = CancellationTokenSource.CreateLinkedTokenSource(batchToken);
        _jobTokens[job.Id] = jobCts;
        var ct = jobCts.Token;

        try
        {
            await WaitIfPausedAsync(ct).ConfigureAwait(false);
            await _concurrencyGate.WaitAsync(ct).ConfigureAwait(false);
            Interlocked.Increment(ref _activeWorkers);

            try
            {
                await WaitIfPausedAsync(ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();

                job.Status = JobStatus.Running;
                job.Message = "Convirtiendo…";
                job.ProgressPercent = 5;
                JobUpdated?.Invoke(this, job);
                QueueStateChanged?.Invoke(this, EventArgs.Empty);

                var result = await _router.ExecuteAsync(
                    inputFilePath: job.SourcePath,
                    targetExtension: job.TargetExtension,
                    routingOptions: routingOptions,
                    conversionOptions: job.Options,
                    batchCustomFolder: batchCustomFolder,
                    onProgress: pct =>
                    {
                        job.ProgressPercent = pct;
                        JobUpdated?.Invoke(this, job);
                        QueueStateChanged?.Invoke(this, EventArgs.Empty);
                    },
                    onLogLine: _ => { },
                    cancellationToken: ct).ConfigureAwait(false);

                job.ExecutedCommand = result.ExecutedCommand;
                job.TechnicalLog = result.TechnicalLog;
                job.Duration = result.Duration;
                job.OutputPath = result.OutputPath;
                job.Message = result.Message;

                if (result.Cancelled)
                {
                    job.Status = JobStatus.Cancelled;
                }
                else if (result.Skipped)
                {
                    job.Status = JobStatus.Skipped;
                    job.ProgressPercent = 100;
                }
                else if (result.Success)
                {
                    job.Status = JobStatus.Completed;
                    job.ProgressPercent = 100;
                }
                else
                {
                    job.Status = JobStatus.Failed;
                }
            }
            finally
            {
                Interlocked.Decrement(ref _activeWorkers);
                _concurrencyGate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            job.Status = JobStatus.Cancelled;
            job.Message = "Cancelado";
        }
        catch (Exception ex)
        {
            job.Status = JobStatus.Failed;
            job.Message = $"Error inesperado: {ex.Message}";
            job.TechnicalLog = ex.ToString();
        }
        finally
        {
            _jobTokens.TryRemove(job.Id, out _);
            JobUpdated?.Invoke(this, job);
            QueueStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private Task WaitIfPausedAsync(CancellationToken ct)
    {
        Task waitTask;
        lock (_pauseSync)
        {
            waitTask = _pauseTcs.Task;
        }

        return waitTask.WaitAsync(ct);
    }

    public void Dispose()
    {
        CancelAll();
        _batchCts.Dispose();
        _concurrencyGate.Dispose();
    }
}
