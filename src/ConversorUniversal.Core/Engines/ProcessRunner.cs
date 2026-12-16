using System.Diagnostics;
using System.Text;

namespace ConversorUniversal.Core.Engines;

public sealed record ProcessRunRequest(
    string ExecutablePath,
    IReadOnlyList<string> Arguments,
    string? WorkingDirectory = null);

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
    public static string FormatCommandLine(string executable, IReadOnlyList<string> arguments)
    {
        var sb = new StringBuilder();
        sb.Append(QuoteIfNeeded(executable));
        foreach (var arg in arguments)
        {
            sb.Append(' ');
            sb.Append(QuoteIfNeeded(arg));
        }

        return sb.ToString();
    }

    public async Task<ProcessRunResult> RunAsync(
        ProcessRunRequest request,
        Action<string>? onOutputLine = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var commandDisplay = FormatCommandLine(request.ExecutablePath, request.Arguments);
        var sw = Stopwatch.StartNew();

        var startInfo = new ProcessStartInfo
        {
            FileName = request.ExecutablePath,
            WorkingDirectory = string.IsNullOrWhiteSpace(request.WorkingDirectory)
                ? Environment.CurrentDirectory
                : request.WorkingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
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
            lock (sync) { stdOut.AppendLine(e.Data); }
            onOutputLine?.Invoke(e.Data);
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (sync) { stdErr.AppendLine(e.Data); }
            onOutputLine?.Invoke(e.Data);
        };

        try
        {
            if (!process.Start())
            {
                sw.Stop();
                return new ProcessRunResult(-1, string.Empty, "No se pudo iniciar el proceso.", commandDisplay, sw.Elapsed, false);
            }
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new ProcessRunResult(-1, string.Empty, ex.Message, commandDisplay, sw.Elapsed, false);
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            sw.Stop();
            return new ProcessRunResult(
                process.ExitCode,
                stdOut.ToString().TrimEnd(),
                stdErr.ToString().TrimEnd(),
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
            return new ProcessRunResult(-1, stdOut.ToString().TrimEnd(), stdErr.ToString().TrimEnd(), commandDisplay, sw.Elapsed, true);
        }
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
