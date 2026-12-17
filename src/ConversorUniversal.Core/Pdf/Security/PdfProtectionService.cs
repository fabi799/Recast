using System.Diagnostics;
using ConversorUniversal.Core.Engines;

namespace ConversorUniversal.Core.Pdf.Security;

public sealed record PdfProtectionOptions(
    string UserPassword,
    string OwnerPassword,
    bool AllowPrint = true,
    bool AllowCopyText = false,
    bool AllowModify = false);

public sealed class PdfProtectionService
{
    private readonly EngineDiscoveryService _engines;
    private readonly ProcessRunner _runner;

    public PdfProtectionService(EngineDiscoveryService engines, ProcessRunner? runner = null)
    {
        _engines = engines;
        _runner = runner ?? new ProcessRunner();
    }

    public static (IReadOnlyList<string> Args, IReadOnlySet<int> SensitiveIndices, IReadOnlyList<string> Secrets)
        BuildEncryptArgs(string inputPdf, string outputPdf, PdfProtectionOptions options)
    {
        var userPw = options.UserPassword ?? string.Empty;
        var ownerPw = string.IsNullOrEmpty(options.OwnerPassword) ? userPw : options.OwnerPassword;

        var args = new List<string>
        {
            "--encrypt",
            userPw,
            ownerPw,
            "256",
            $"--print={(options.AllowPrint ? "full" : "none")}",
            $"--extract={(options.AllowCopyText ? "y" : "n")}",
            $"--modify={(options.AllowModify ? "all" : "none")}",
            "--",
            inputPdf,
            outputPdf
        };

        var sensitiveIndices = new HashSet<int> { 1, 2 };
        var secrets = new List<string>();
        if (!string.IsNullOrEmpty(userPw)) secrets.Add(userPw);
        if (!string.IsNullOrEmpty(ownerPw) && !secrets.Contains(ownerPw)) secrets.Add(ownerPw);

        return (args, sensitiveIndices, secrets);
    }

    public async Task<PdfOperationResult> ProtectAsync(
        string inputPdf,
        string outputPdf,
        PdfProtectionOptions options,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        if (!File.Exists(inputPdf))
        {
            return Fail(sw, $"No se encontró el archivo PDF: {inputPdf}");
        }

        if (string.IsNullOrEmpty(options.UserPassword) && string.IsNullOrEmpty(options.OwnerPassword))
        {
            return Fail(sw, "Introduce al menos una contraseña de apertura o de propietario.");
        }

        var qpdf = await _engines.ProbeByIdAsync("qpdf", ct).ConfigureAwait(false);
        if (qpdf is null || !qpdf.IsInstalled || string.IsNullOrWhiteSpace(qpdf.ResolvedPath))
        {
            return Fail(sw,
                "Se requiere el motor QPDF para aplicar cifrado AES-256 real. Instálalo en 1 clic desde la pestaña Motores (nunca se simula con RC4).");
        }

        var originalBytes = new FileInfo(inputPdf).Length;
        EnsureParentDirectory(outputPdf);

        var (args, sensitiveIndices, secrets) = BuildEncryptArgs(inputPdf, outputPdf, options);
        var req = new ProcessRunRequest(
            qpdf.ResolvedPath,
            args,
            SensitiveArgumentIndices: sensitiveIndices,
            SecretsToMask: secrets);

        var run = await _runner.RunAsync(req, cancellationToken: ct).ConfigureAwait(false);
        sw.Stop();

        if (!run.IsSuccess || !File.Exists(outputPdf))
        {
            var err = string.IsNullOrWhiteSpace(run.StdErr) ? run.StdOut : run.StdErr;
            return new PdfOperationResult(
                false,
                [],
                $"QPDF no pudo proteger el PDF: {err}",
                run.CommandLineDisplay,
                $"{run.StdOut}\n{run.StdErr}".Trim(),
                sw.Elapsed);
        }

        var resultBytes = new FileInfo(outputPdf).Length;
        return new PdfOperationResult(
            true,
            [outputPdf],
            "PDF cifrado con AES-256 real correctamente.",
            run.CommandLineDisplay,
            $"{run.StdOut}\n{run.StdErr}".Trim(),
            sw.Elapsed,
            originalBytes,
            resultBytes);
    }

    public async Task<PdfOperationResult> UnlockAsync(
        string inputPdf,
        string outputPdf,
        string? knownPassword = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        if (!File.Exists(inputPdf))
        {
            return Fail(sw, $"No se encontró el archivo PDF: {inputPdf}");
        }

        var qpdf = await _engines.ProbeByIdAsync("qpdf", ct).ConfigureAwait(false);
        if (qpdf is null || !qpdf.IsInstalled || string.IsNullOrWhiteSpace(qpdf.ResolvedPath))
        {
            return Fail(sw,
                "Se requiere el motor QPDF para desbloquear PDFs protegidos. Instálalo en 1 clic desde la pestaña Motores.");
        }

        var originalBytes = new FileInfo(inputPdf).Length;
        EnsureParentDirectory(outputPdf);

        string? tempPasswordFile = null;
        try
        {
            var args = new List<string>();
            var secrets = new List<string>();

            if (!string.IsNullOrEmpty(knownPassword))
            {
                tempPasswordFile = Path.Combine(Path.GetTempPath(), $"recast-qpdf-pw-{Guid.NewGuid():N}.tmp");
                await File.WriteAllTextAsync(tempPasswordFile, knownPassword, ct).ConfigureAwait(false);
                args.Add($"--password-file={tempPasswordFile}");
                secrets.Add(knownPassword);
            }

            args.Add("--decrypt");
            args.Add(inputPdf);
            args.Add(outputPdf);

            var req = new ProcessRunRequest(
                qpdf.ResolvedPath,
                args,
                SecretsToMask: secrets);

            var run = await _runner.RunAsync(req, cancellationToken: ct).ConfigureAwait(false);
            sw.Stop();

            if (!run.IsSuccess || !File.Exists(outputPdf))
            {
                var err = string.IsNullOrWhiteSpace(run.StdErr) ? run.StdOut : run.StdErr;
                return new PdfOperationResult(
                    false,
                    [],
                    $"No se pudo desbloquear el PDF (verifica la contraseña): {err}",
                    run.CommandLineDisplay,
                    $"{run.StdOut}\n{run.StdErr}".Trim(),
                    sw.Elapsed);
            }

            var resultBytes = new FileInfo(outputPdf).Length;
            return new PdfOperationResult(
                true,
                [outputPdf],
                "PDF desbloqueado y restricciones eliminadas correctamente.",
                run.CommandLineDisplay,
                $"{run.StdOut}\n{run.StdErr}".Trim(),
                sw.Elapsed,
                originalBytes,
                resultBytes);
        }
        finally
        {
            if (tempPasswordFile is not null)
            {
                try
                {
                    if (File.Exists(tempPasswordFile))
                    {
                        File.Delete(tempPasswordFile);
                    }
                }
                catch
                {
                    // Best-effort cleanup of temp password file.
                }
            }
        }
    }

    private static void EnsureParentDirectory(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }

    private static PdfOperationResult Fail(Stopwatch sw, string message)
    {
        sw.Stop();
        return new PdfOperationResult(false, [], message, "qpdf", message, sw.Elapsed);
    }
}
