using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Pdf.Security;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using SkiaSharp;
using Xunit;
using PdfPigDocument = UglyToad.PdfPig.PdfDocument;
using PdfSharpDocument = PdfSharp.Pdf.PdfDocument;

namespace ConversorUniversal.Tests;

public sealed class PdfSecurityServiceTests : IDisposable
{
    private readonly string _tempDir;

    static PdfSecurityServiceTests()
    {
        try { GlobalFontSettings.UseWindowsFontsUnderWindows = true; } catch { }
    }

    public PdfSecurityServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"recast-sec-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void ProcessRunner_MasksSensitiveArgumentsAndSecrets()
    {
        var args = new[] { "--encrypt", "MiClaveSuperSecreta", "ClavePropietario99", "256", "--", "in.pdf", "out.pdf" };
        var sensitive = new HashSet<int> { 1, 2 };
        var secrets = new[] { "MiClaveSuperSecreta", "ClavePropietario99" };

        var display = ProcessRunner.FormatCommandLine("qpdf.exe", args, sensitive, secrets);
        Assert.DoesNotContain("MiClaveSuperSecreta", display);
        Assert.DoesNotContain("ClavePropietario99", display);
        Assert.Contains("******", display);

        var scrubbed = ProcessRunner.MaskSecrets("Error usando MiClaveSuperSecreta en qpdf", secrets);
        Assert.DoesNotContain("MiClaveSuperSecreta", scrubbed);
        Assert.Contains("******", scrubbed);
    }

    [Fact]
    public void PdfProtectionService_BuildEncryptArgs_EnforcesAes256AndMasksPasswords()
    {
        var opts = new PdfProtectionOptions("UserPass123!", "OwnerPass456!", AllowPrint: true, AllowCopyText: false, AllowModify: false);
        var (args, sensitive, secrets) = PdfProtectionService.BuildEncryptArgs("a.pdf", "b.pdf", opts);

        Assert.Equal("--encrypt", args[0]);
        Assert.Equal("256", args[3]);
        Assert.Contains("--print=full", args);
        Assert.Contains("--extract=n", args);
        Assert.Contains("--modify=none", args);
        Assert.Contains(1, sensitive);
        Assert.Contains(2, sensitive);

        var display = ProcessRunner.FormatCommandLine("qpdf", args, sensitive, secrets);
        Assert.DoesNotContain("UserPass123!", display);
        Assert.DoesNotContain("OwnerPass456!", display);
    }

    [Fact]
    public async Task PdfRedactionService_PermanentlyDestroysSecretWord_VerifiedWithPdfPig()
    {
        var input = Path.Combine(_tempDir, "redact_in.pdf");
        var output = Path.Combine(_tempDir, "redact_out.pdf");

        using (var doc = new PdfSharpDocument())
        {
            var font = new XFont("Arial", 14, XFontStyleEx.Regular);

            var p1 = doc.AddPage();
            using (var gfx1 = XGraphics.FromPdfPage(p1))
            {
                gfx1.DrawString("Documento publico con dato SECRET_TOKEN_9941 confidencial.", font, XBrushes.Black, new XPoint(40, 80));
            }

            var p2 = doc.AddPage();
            using (var gfx2 = XGraphics.FromPdfPage(p2))
            {
                gfx2.DrawString("PAGINA_DOS_VECTORIAL_INTACTA", font, XBrushes.Black, new XPoint(40, 80));
            }

            doc.Save(input);
        }

        var discovery = new EngineDiscoveryService(portableBinDirectory: Path.Combine(_tempDir, "empty-bin"), pathOverride: string.Empty);
        var redaction = new PdfRedactionService(discovery);

        var report = await redaction.RedactAsync(input, output, new PdfRedactionOptions(["SECRET_TOKEN_9941"], AllowTextOnlyFallback: true));

        Assert.True(report.Operation.Success, report.Operation.Message);
        Assert.True(report.VerifiedZeroLeak);
        Assert.Equal(1, report.RedactedPagesCount);
        Assert.True(report.RedactedRegionsCount >= 1);

        // Independent verification with PdfPig: secret text MUST NOT exist anywhere in the output PDF
        using var pig = PdfPigDocument.Open(output);
        Assert.Equal(2, pig.NumberOfPages);
        Assert.DoesNotContain("SECRET_TOKEN_9941", pig.GetPage(1).Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PAGINA_DOS_VECTORIAL_INTACTA", pig.GetPage(2).Text);
    }

    [Fact]
    public async Task PdfSignatureService_SignsWithInMemoryPfxAndVerifiesPkcs7()
    {
        var input = Path.Combine(_tempDir, "sign_in.pdf");
        var output = Path.Combine(_tempDir, "sign_out.pdf");
        var pfxPath = Path.Combine(_tempDir, "test-cert.pfx");
        var sigPngPath = Path.Combine(_tempDir, "sig.png");
        const string certPassword = "TestPfxPassword!2026";

        // 1. Create sample PDF
        using (var doc = new PdfSharpDocument())
        {
            var page = doc.AddPage();
            using var gfx = XGraphics.FromPdfPage(page);
            gfx.DrawString("Contrato de prueba para firma PKCS#7", new XFont("Arial", 14, XFontStyleEx.Regular), XBrushes.Black, new XPoint(40, 80));
            doc.Save(input);
        }

        // 2. Create visual signature PNG
        using (var bmp = new SKBitmap(120, 40))
        {
            using (var canvas = new SKCanvas(bmp))
            {
                canvas.Clear(SKColors.Transparent);
                using var paint = new SKPaint { Color = SKColors.DarkBlue, StrokeWidth = 3 };
                canvas.DrawLine(10, 30, 110, 10, paint);
            }

            using var img = SKImage.FromBitmap(bmp);
            using var data = img.Encode(SKEncodedImageFormat.Png, 90);
            using var fs = File.Create(sigPngPath);
            data.SaveTo(fs);
        }

        // 3. Generate self-signed RSA-2048 PFX certificate in memory
        using (var rsa = RSA.Create(2048))
        {
            var req = new CertificateRequest("CN=Recast Test Signer, O=Recast", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
            var pfxBytes = cert.Export(X509ContentType.Pfx, certPassword);
            File.WriteAllBytes(pfxPath, pfxBytes);
        }

        // 4. Sign digitally with visual appearance
        var svc = new PdfSignatureService();
        var res = await svc.SignDigitallyAsync(input, output, new PdfDigitalSignatureOptions(
            CertificatePfxPath: pfxPath,
            CertificatePassword: certPassword,
            Reason: "Aprobado en pruebas xUnit",
            Location: "Madrid",
            VisualAppearance: new PdfVisualSignatureOptions(sigPngPath, PageNumber: 1)));

        Assert.True(res.Success, res.Message);
        // Ensure certificate password NEVER leaked into command or logs
        Assert.DoesNotContain(certPassword, res.ExecutedCommand);
        Assert.DoesNotContain(certPassword, res.TechnicalLog);
        Assert.DoesNotContain(certPassword, res.Message);

        // 5. Verify cryptographic PKCS#7 signature
        var verify = PdfSignatureService.VerifyDigitalSignature(output);
        Assert.True(verify.HasDigitalSignature);
        Assert.True(verify.IsValid, verify.Message);
        Assert.Contains("Recast Test Signer", verify.SignerSubject);
        Assert.Equal("Aprobado en pruebas xUnit", verify.Reason);

        // 6. Tamper 1 byte inside signed range and confirm signature verification detects tampering
        var tamperedPath = Path.Combine(_tempDir, "sign_tampered.pdf");
        var bytes = File.ReadAllBytes(output);
        bytes[10] ^= 0xFF;
        File.WriteAllBytes(tamperedPath, bytes);

        var tamperedVerify = PdfSignatureService.VerifyDigitalSignature(tamperedPath);
        Assert.False(tamperedVerify.IsValid);
    }
}
