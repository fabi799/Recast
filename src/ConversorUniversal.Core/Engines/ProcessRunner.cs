using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

namespace ConversorUniversal.Core.Engines;

public sealed record ProcessRunRequest(
    string ExecutablePath,
    IReadOnlyList<string> Arguments,
    string? WorkingDirectory = null,
    IReadOnlySet<int>? SensitiveArgumentIndices = null,
    IReadOnlyList<string>? SecretsToMask = null);

public sealed record ProcessRunResult(
    int ExitCode,
    string StdOut,
    string StdErr,
    string CommandLineDisplay,
    TimeSpan Duration,
    bool Cancelled)
{
    public bool IsSuccess => !Cancelled && ExitCode == 0;
}

public sealed class ProcessRunner
{
    public const string SecretPlaceholder = "******";
    private static readonly ConcurrentDictionary<int, Process> ActiveProcesses = new();

    public static void KillAllActiveProcesses()
    {
        foreach (var kvp in ActiveProcesses)
        {
            try
            {
                if (!kvp.Value.HasExited)
                {
                    kvp.Value.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Ignore race conditions during shutdown.
            }
        }

        ActiveProcesses.Clear();
    }

    public static string FormatCommandLine(
        string executable,
        IReadOnlyList<string> arguments,
        IReadOnlySet<int>? sensitiveArgumentIndices = null,
        IReadOnlyList<string>? secretsToMask = null)
    {
        var sb = new StringBuilder();
        sb.Append(QuoteIfNeeded(executable));
        for (var i = 0; i < arguments.Count; i++)
        {
            sb.Append(' ');
            if (sensitiveArgumentIndices is not null && sensitiveArgumentIndices.Contains(i))
            {
                sb.Append(SecretPlaceholder);
            }
            else
            {
                sb.Append(QuoteIfNeeded(MaskSecrets(arguments[i], secretsToMask)));
            }
        }

        return sb.ToString();
    }

    public static string MaskSecrets(string text, IReadOnlyList<string>? secrets)
    {
        if (string.IsNullOrEmpty(text) || secrets is null || secrets.Count == 0)
        {
            return text;
        }

        var result = text;
        foreach (var secret in secrets)
        {
            if (!string.IsNullOrEmpty(secret))
            {
                result = result.Replace(secret, SecretPlaceholder, StringComparison.Ordinal);
            }
        }

        return result;
    }

    public async Task<ProcessRunResult> RunAsync(
        ProcessRunRequest request,
        Action<string>? onOutputLine = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var secrets = BuildEffectiveSecrets(request);
        var commandDisplay = FormatCommandLine(
            request.ExecutablePath,
            request.Arguments,
            request.SensitiveArgumentIndices,
            secrets);
        var sw = Stopwatch.StartNew();

        var startInfo = new ProcessStartInfo
        {
            FileName = request.ExecutablePath,
            WorkingDirectory = string.IsNullOrWhiteSpace(request.WorkingDirectory)
                ? Environment.CurrentDirectory
                : request.WorkingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var arg in request.Arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = startInfo };
        var stdOut = new StringBuilder();
        var stdErr = new StringBuilder();
        var sync = new object();

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            var safeLine = MaskSecrets(e.Data, secrets);
            lock (sync) { stdOut.AppendLine(safeLine); }
            onOutputLine?.Invoke(safeLine);
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            var safeLine = MaskSecrets(e.Data, secrets);
            lock (sync) { stdErr.AppendLine(safeLine); }
            onOutputLine?.Invoke(safeLine);
        };

        var pid = -1;
        try
        {
            if (!process.Start())
            {
                sw.Stop();
                return new ProcessRunResult(-1, string.Empty, "No se pudo iniciar el proceso.", commandDisplay, sw.Elapsed, false);
            }

            pid = process.Id;
            ActiveProcesses[pid] = process;
            try { process.StandardInput.Close(); } catch { }
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new ProcessRunResult(-1, string.Empty, MaskSecrets(ex.Message, secrets), commandDisplay, sw.Elapsed, false);
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            sw.Stop();
            return new ProcessRunResult(
                process.ExitCode,
                MaskSecrets(stdOut.ToString().TrimEnd(), secrets),
                MaskSecrets(stdErr.ToString().TrimEnd(), secrets),
                commandDisplay,
                sw.Elapsed,
                false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Ignore kill race if process already exited.
            }

            sw.Stop();
            return new ProcessRunResult(
                -1,
                MaskSecrets(stdOut.ToString().TrimEnd(), secrets),
                MaskSecrets(stdErr.ToString().TrimEnd(), secrets),
                commandDisplay,
                sw.Elapsed,
                true);
        }
        finally
        {
            if (pid > 0)
            {
                ActiveProcesses.TryRemove(pid, out _);
            }
        }
    }

    private static IReadOnlyList<string>? BuildEffectiveSecrets(ProcessRunRequest request)
    {
        List<string>? list = null;
        if (request.SecretsToMask is not null)
        {
            foreach (var s in request.SecretsToMask)
            {
                if (!string.IsNullOrEmpty(s))
                {
                    list ??= [];
                    list.Add(s);
                }
            }
        }

        if (request.SensitiveArgumentIndices is not null)
        {
            foreach (var idx in request.SensitiveArgumentIndices)
            {
                if (idx >= 0 && idx < request.Arguments.Count && !string.IsNullOrEmpty(request.Arguments[idx]))
                {
                    list ??= [];
                    if (!list.Contains(request.Arguments[idx]))
                    {
                        list.Add(request.Arguments[idx]);
                    }
                }
            }
        }

        return list;
    }

    private static string QuoteIfNeeded(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "\"\"";
        }

        if (value.Contains(' ') || value.Contains('\t') || value.Contains('"'))
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        return value;
    }
}
