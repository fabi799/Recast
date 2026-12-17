using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Paths;

namespace ConversorUniversal.Core.Pdf.Security;

public sealed record PdfProtectionOptions(
    string UserPassword,
    string OwnerPassword,
    bool AllowPrint = true,
    bool AllowCopyText = false,
    bool AllowModify = false);

public sealed class PdfProtectionService
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly EngineDiscoveryService _engines;
    private readonly ProcessRunner _runner;

    public PdfProtectionService(EngineDiscoveryService engines, ProcessRunner? runner = null)
    {
        _engines = engines;
        _runner = runner ?? new ProcessRunner();
    }

    /// <summary>
    /// Builds one-argument-per-line entries for a QPDF @argsfile so plaintext passwords
    /// are NEVER exposed in OS process command-line arguments.
    /// </summary>
    public static IReadOnlyList<string> BuildEncryptArgsFileLines(
        string inputPdf,
        string outputPdf,
        PdfProtectionOptions options)
    {
        var userPw = options.UserPassword ?? string.Empty;
        var ownerPw = string.IsNullOrEmpty(options.OwnerPassword) ? userPw : options.OwnerPassword;
        var cliInput = WindowsPathHelper.ToCliSafePath(inputPdf);
        var cliOutput = WindowsPathHelper.ToCliSafePath(outputPdf);

        return
        [
            "--encrypt",
            userPw,
            ownerPw,
            "256",
            $"--print={(options.AllowPrint ? "full" : "none")}",
            $"--extract={(options.AllowCopyText ? "y" : "n")}",
            $"--modify={(options.AllowModify ? "all" : "none")}",
            "--",
            cliInput,
            cliOutput
        ];
    }

    public static (IReadOnlyList<string> Args, IReadOnlySet<int> SensitiveIndices, IReadOnlyList<string> Secrets)
        BuildEncryptArgs(string inputPdf, string outputPdf, PdfProtectionOptions options)
    {
        var args = BuildEncryptArgsFileLines(inputPdf, outputPdf, options);
        var sensitiveIndices = new HashSet<int> { 1, 2 };
        var secrets = CollectSecrets(options.UserPassword, options.OwnerPassword);
        return (args, sensitiveIndices, secrets);
    }

    public async Task<PdfOperationResult> ProtectAsync(
        string inputPdf,
        string outputPdf,
        PdfProtectionOptions options,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var extInput = WindowsPathHelper.ToExtendedPath(inputPdf);
        var extOutput = WindowsPathHelper.ToExtendedPath(outputPdf);

        if (!File.Exists(extInput))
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

        var originalBytes = new FileInfo(extInput).Length;
        EnsureParentDirectory(extOutput);

        var argsLines = BuildEncryptArgsFileLines(inputPdf, outputPdf, options);
        var secrets = CollectSecrets(options.UserPassword, options.OwnerPassword);
        var maskedDisplay = ProcessRunner.FormatCommandLine(qpdf.ResolvedPath, argsLines, new HashSet<int> { 1, 2 }, secrets);

        string? tempArgsFile = null;
        try
        {
            // Write @argsfile with restricted ACL and NO trailing newline (QPDF treats each line as an exact argv entry)
            var fileBody = string.Join("\n", argsLines);
            tempArgsFile = await WriteRestrictedTempSecretFileAsync("recast-qpdf-enc", fileBody, ct).ConfigureAwait(false);

            var req = new ProcessRunRequest(
                qpdf.ResolvedPath,
                ["@" + tempArgsFile],
                SecretsToMask: secrets);

            var run = await _runner.RunAsync(req, cancellationToken: ct).ConfigureAwait(false);
            sw.Stop();

            if (!run.IsSuccess || !File.Exists(extOutput))
            {
                var err = string.IsNullOrWhiteSpace(run.StdErr) ? run.StdOut : run.StdErr;
                return new PdfOperationResult(
                    false,
                    [],
                    $"QPDF no pudo proteger el PDF: {err}",
                    maskedDisplay,
                    $"{run.StdOut}\n{run.StdErr}".Trim(),
                    sw.Elapsed);
            }

            var resultBytes = new FileInfo(extOutput).Length;
            return new PdfOperationResult(
                true,
                [WindowsPathHelper.StripExtendedPrefix(outputPdf)],
                "PDF cifrado con AES-256 real correctamente (argumentos vía @argsfile protegido).",
                maskedDisplay,
                $"{run.StdOut}\n{run.StdErr}".Trim(),
                sw.Elapsed,
                originalBytes,
                resultBytes);
        }
        finally
        {
            SecureDeleteTempFile(tempArgsFile);
        }
    }

    public async Task<PdfOperationResult> UnlockAsync(
        string inputPdf,
        string outputPdf,
        string? knownPassword = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var extInput = WindowsPathHelper.ToExtendedPath(inputPdf);
        var extOutput = WindowsPathHelper.ToExtendedPath(outputPdf);

        if (!File.Exists(extInput))
        {
            return Fail(sw, $"No se encontró el archivo PDF: {inputPdf}");
        }

        var qpdf = await _engines.ProbeByIdAsync("qpdf", ct).ConfigureAwait(false);
        if (qpdf is null || !qpdf.IsInstalled || string.IsNullOrWhiteSpace(qpdf.ResolvedPath))
        {
            return Fail(sw,
                "Se requiere el motor QPDF para desbloquear PDFs protegidos. Instálalo en 1 clic desde la pestaña Motores.");
        }

        var originalBytes = new FileInfo(extInput).Length;
        EnsureParentDirectory(extOutput);

        string? tempPasswordFile = null;
        try
        {
            var args = new List<string>();
            var secrets = new List<string>();

            if (!string.IsNullOrEmpty(knownPassword))
            {
                tempPasswordFile = await WriteRestrictedTempSecretFileAsync("recast-qpdf-pw", knownPassword, ct).ConfigureAwait(false);
                args.Add($"--password-file={tempPasswordFile}");
                secrets.Add(knownPassword);
            }

            args.Add("--decrypt");
            args.Add("--");
            args.Add(WindowsPathHelper.ToCliSafePath(inputPdf));
            args.Add(WindowsPathHelper.ToCliSafePath(outputPdf));

            var req = new ProcessRunRequest(
                qpdf.ResolvedPath,
                args,
                SecretsToMask: secrets);

            var run = await _runner.RunAsync(req, cancellationToken: ct).ConfigureAwait(false);
            sw.Stop();

            if (!run.IsSuccess || !File.Exists(extOutput))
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

            var resultBytes = new FileInfo(extOutput).Length;
            return new PdfOperationResult(
                true,
                [WindowsPathHelper.StripExtendedPrefix(outputPdf)],
                "PDF desbloqueado y restricciones eliminadas correctamente.",
                run.CommandLineDisplay,
                $"{run.StdOut}\n{run.StdErr}".Trim(),
                sw.Elapsed,
                originalBytes,
                resultBytes);
        }
        finally
        {
            SecureDeleteTempFile(tempPasswordFile);
        }
    }

    public static async Task<string> WriteRestrictedTempSecretFileAsync(string prefix, string content, CancellationToken ct = default)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}.tmp");
        await File.WriteAllTextAsync(path, content, Utf8NoBom, ct).ConfigureAwait(false);

        if (OperatingSystem.IsWindows())
        {
            try
            {
                var fileInfo = new FileInfo(path);
                var security = new FileSecurity();
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                var currentUser = WindowsIdentity.GetCurrent().User;
                if (currentUser is not null)
                {
                    security.AddAccessRule(new FileSystemAccessRule(
                        currentUser,
                        FileSystemRights.FullControl,
                        AccessControlType.Allow));
                    fileInfo.SetAccessControl(security);
                }
            }
            catch
            {
                // Best-effort ACL tightening on restricted filesystems (e.g. FAT32/exFAT).
            }
        }

        return path;
    }

    public static void SecureDeleteTempFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return;
        }

        try
        {
            var len = new FileInfo(path).Length;
            if (len > 0)
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
                var zeros = new byte[Math.Min(len, 4096)];
                long remaining = len;
                while (remaining > 0)
                {
                    var toWrite = (int)Math.Min(remaining, zeros.Length);
                    fs.Write(zeros, 0, toWrite);
                    remaining -= toWrite;
                }

                fs.Flush(flushToDisk: true);
            }
        }
        catch
        {
            // Proceed to delete even if overwrite failed.
        }

        try
        {
            File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private static IReadOnlyList<string> CollectSecrets(string? userPw, string? ownerPw)
    {
        var secrets = new List<string>();
        if (!string.IsNullOrEmpty(userPw)) secrets.Add(userPw);
        if (!string.IsNullOrEmpty(ownerPw) && !secrets.Contains(ownerPw)) secrets.Add(ownerPw);
        return secrets;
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
