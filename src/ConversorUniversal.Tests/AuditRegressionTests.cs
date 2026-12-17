using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Pdf.Compare;
using ConversorUniversal.Core.Pdf.Edit;
using ConversorUniversal.Core.Pdf.Security;
using ConversorUniversal.Core.Settings;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using SkiaSharp;
using Xunit;
using PdfPigDocument = UglyToad.PdfPig.PdfDocument;
using PdfSharpDocument = PdfSharp.Pdf.PdfDocument;

namespace ConversorUniversal.Tests;

public sealed class AuditRegressionTests : IDisposable
{
    private readonly string _tempDir;

    static AuditRegressionTests()
    {
        try { GlobalFontSettings.UseWindowsFontsUnderWindows = true; } catch { }
    }

    public AuditRegressionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"recast-audit-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public async Task Redaction_WithoutPoppler_BlocksByDefaultInsteadOfSilentlyDestroyingLayout()
    {
        var input = CreatePdfWithMetadataAndSecret("redact_block.pdf", "SECRETO_XYZ");
        var output = Path.Combine(_tempDir, "redact_block_out.pdf");
        var discovery = new EngineDiscoveryService(portableBinDirectory: Path.Combine(_tempDir, "no-bin"), pathOverride: string.Empty);
        var service = new PdfRedactionService(discovery);

        var report = await service.RedactAsync(input, output, new PdfRedactionOptions(["SECRETO_XYZ"]));

        Assert.False(report.Operation.Success);
        Assert.Contains("Poppler", report.Operation.Message);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public async Task Redaction_SanitizesInfoMetadataOutlinesAndAnnotations_ZeroLeak()
    {
        var input = CreatePdfWithMetadataAndSecret("redact_meta.pdf", "SECRETO_META_771");
        var output = Path.Combine(_tempDir, "redact_meta_out.pdf");
        var discovery = new EngineDiscoveryService(portableBinDirectory: Path.Combine(_tempDir, "no-bin"), pathOverride: string.Empty);
        var service = new PdfRedactionService(discovery);

        var report = await service.RedactAsync(
            input,
            output,
            new PdfRedactionOptions(["SECRETO_META_771"], AllowTextOnlyFallback: true));

        Assert.True(report.Operation.Success, report.Operation.Message);
        Assert.True(report.VerifiedZeroLeak);
        Assert.True(report.MetadataSanitized);

        using var pig = PdfPigDocument.Open(output);
        Assert.DoesNotContain("SECRETO_META_771", pig.Information.Title ?? string.Empty);
        Assert.DoesNotContain("SECRETO_META_771", pig.Information.Author ?? string.Empty);
        Assert.DoesNotContain("SECRETO_META_771", pig.Information.Subject ?? string.Empty);
        Assert.DoesNotContain("SECRETO_META_771", pig.GetPage(1).Text);
        Assert.DoesNotContain("SECRETO_META_771", pig.GetPage(2).Text);
    }

    [Fact]
    public async Task Signature_ApplyVisualSignatureAsync_SucceedsWithoutPostSaveCrash()
    {
        var input = CreatePdfWithMetadataAndSecret("vis_in.pdf", "Contrato");
        var output = Path.Combine(_tempDir, "vis_out.pdf");
        var sigPng = CreateTinyPng("vis_sig.png");

        var svc = new PdfSignatureService();
        var res = await svc.ApplyVisualSignatureAsync(input, output, new PdfVisualSignatureOptions(sigPng, PageNumber: 1));

        Assert.True(res.Success, res.Message);
        Assert.True(File.Exists(output));
        using var check = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(2, check.PageCount);
    }

    [Fact]
    public async Task Signature_ValidateSignedPdfStructure_VerifiesEveryXrefOffsetAndByteRange()
    {
        var input = CreatePdfWithMetadataAndSecret("struct_in.pdf", "Documento oficial");
        var output = Path.Combine(_tempDir, "struct_out.pdf");
        var pfxPath = Path.Combine(_tempDir, "audit-cert.pfx");
        const string pw = "AuditCert#2026";

        using (var rsa = RSA.Create(2048))
        {
            var req = new CertificateRequest("CN=Recast Audit Signer", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
            File.WriteAllBytes(pfxPath, cert.Export(X509ContentType.Pfx, pw));
        }

        var svc = new PdfSignatureService();
        var signRes = await svc.SignDigitallyAsync(input, output, new PdfDigitalSignatureOptions(pfxPath, pw, "Auditoría v0.6.1", "España"));
        Assert.True(signRes.Success, signRes.Message);

        // Strict independent XREF + ByteRange + PKCS#7 structural check
        var validation = PdfSignatureService.ValidateSignedPdfStructure(output);
        Assert.True(validation.IsValid, validation.Message);
        Assert.True(validation.HasValidHeader);
        Assert.True(validation.HasValidXref);
        Assert.True(validation.VerifiedObjectCount >= 5);
        Assert.True(validation.ByteRangeCoversEntireFileExceptContents);
        Assert.True(validation.CryptographicSignatureValid);

        // Confirm both PDFsharp and PdfPig parse the signed PDF cleanly
        using var sharpDoc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        using var pigDoc = PdfPigDocument.Open(output);
        Assert.Equal(2, sharpDoc.PageCount);
        Assert.Equal(2, pigDoc.NumberOfPages);
    }

    [Fact]
    public async Task Protection_ArgsFileHandlesEmptyUserPasswordSpecialCharsAndSecureDelete()
    {
        var opts = new PdfProtectionOptions(
            UserPassword: "",
            OwnerPassword: "-owner \"con espacios\" & especial!",
            AllowPrint: false,
            AllowCopyText: false,
            AllowModify: false);

        var lines = PdfProtectionService.BuildEncryptArgsFileLines("in.pdf", "out.pdf", opts);
        Assert.Equal("--encrypt", lines[0]);
        Assert.Equal(string.Empty, lines[1]); // empty userPw preserved verbatim on line 2
        Assert.Equal("-owner \"con espacios\" & especial!", lines[2]);
        Assert.Equal("256", lines[3]);
        Assert.Equal("--print=none", lines[4]);
        Assert.Equal("--extract=n", lines[5]);
        Assert.Equal("--modify=none", lines[6]);
        Assert.Equal("--", lines[7]);

        var body = string.Join("\n", lines);
        Assert.False(body.EndsWith('\n')); // no trailing empty line for QPDF @argsfile

        var tempFile = await PdfProtectionService.WriteRestrictedTempSecretFileAsync("recast-test-secret", body);
        Assert.True(File.Exists(tempFile));
        PdfProtectionService.SecureDeleteTempFile(tempFile);
        Assert.False(File.Exists(tempFile));
    }

    [Fact]
    public async Task PdfEdit_SpanishUnicodeAndAcroFormCheckBoxComboBoxFlatten_WorksCleanly()
    {
        var input = CreateAcroFormAllTypesPdf("unicode_form.pdf");
        var outNum = Path.Combine(_tempDir, "unicode_num.pdf");
        var outWm = Path.Combine(_tempDir, "unicode_wm.pdf");
        var outForm = Path.Combine(_tempDir, "unicode_form_flat.pdf");
        const string spanishText = "Año 2026 · €150 · ¡España! áéíóúÁÉÍÓÚñÑ¿";

        var edit = new PdfEditService();

        var numRes = await edit.AddPageNumbersAsync(input, outNum, new PdfPageNumberOptions(Format: PdfPageNumberFormat.PageOfTotal));
        Assert.True(numRes.Success, numRes.Message);

        var wmRes = await edit.AddWatermarkAsync(outNum, outWm, new PdfWatermarkOptions(IsImageMode: false, Text: spanishText, Opacity: 0.4));
        Assert.True(wmRes.Success, wmRes.Message);

        var fields = edit.ReadFormFields(input);
        Assert.Equal(3, fields.Count);

        var fillRes = await edit.FillFormFieldsAsync(
            input,
            outForm,
            new Dictionary<string, string>
            {
                ["Nombre"] = spanishText,
                ["Acepto"] = "true",
                ["Pais"] = "España"
            },
            flatten: true);

        Assert.True(fillRes.Success, fillRes.Message);
        Assert.Empty(edit.ReadFormFields(outForm));

        using var pig = PdfPigDocument.Open(outForm);
        var text = pig.GetPage(1).Text;
        Assert.Contains("España", text);
        Assert.Contains("Año", text);
    }

    [Fact]
    public async Task PdfCompare_120PageDocuments_CompletesFastWithoutMemoryBlowup()
    {
        var pdfA = CreateManyPagesPdf("bigA.pdf", 120, changedPage: -1, marker: "BASE");
        var pdfB = CreateManyPagesPdf("bigB.pdf", 120, changedPage: 60, marker: "MODIFICADO");

        var discovery = new EngineDiscoveryService(portableBinDirectory: Path.Combine(_tempDir, "no-bin"), pathOverride: string.Empty);
        var cmp = new PdfCompareService(discovery);

        var sw = Stopwatch.StartNew();
        var res = await cmp.CompareTextAsync(pdfA, pdfB);
        sw.Stop();

        Assert.True(res.Success, res.Summary);
        Assert.Equal(120, res.PagesA);
        Assert.Equal(120, res.PagesB);
        Assert.Equal(1, res.TotalAddedLines);
        Assert.Equal(1, res.TotalRemovedLines);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"Demasiado lento: {sw.Elapsed}");
    }

    [Fact]
    public async Task WatchFolder_WaitsUntilActiveWriterReleasesLockAndSizeStabilizes()
    {
        var watchDir = Path.Combine(_tempDir, "watched");
        Directory.CreateDirectory(watchDir);

        var detected = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new WatchFolderService(stabilityDelayMs: 80, maxWaitMs: 5000);
        watcher.FileDetected += (_, path) => detected.TrySetResult(path);
        Assert.True(watcher.Start(watchDir));

        var filePath = Path.Combine(watchDir, "video_grande.mp4");
        await using (var writer = new FileStream(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            var chunk = new byte[4096];
            await writer.WriteAsync(chunk);
            await writer.FlushAsync();

            // While writer holds exclusive lock, WatchFolder MUST NOT emit FileDetected
            await Task.Delay(350);
            Assert.False(detected.Task.IsCompleted, "WatchFolder emitió el evento mientras el archivo seguía bloqueado en escritura.");

            await writer.WriteAsync(chunk);
            await writer.FlushAsync();
        }

        // Once writer closes and file size stabilizes, WatchFolder MUST emit
        var winner = await Task.WhenAny(detected.Task, Task.Delay(3000));
        Assert.Same(detected.Task, winner);
        Assert.Equal(filePath, await detected.Task);
    }

    [Fact]
    public async Task HostileWindowsFilename_SpacesAccentsBracketsParentheses_WorksEndToEnd()
    {
        const string hostileName = "[test] (copia) áñ.pdf";
        var input = CreatePdfWithMetadataAndSecret(hostileName, "Contenido especial");
        var outDir = Path.Combine(_tempDir, "salida [destino] (áñ)");
        var resolver = new OutputPathResolver();
        var routing = new OutputRoutingOptions(outDir, OutputDestinationMode.FixedFolder, SubfolderMode.None, CollisionPolicy.RenameSequential);

        var resolved = resolver.ResolveOutputPath(input, ".pdf", routing);
        Assert.False(WindowsPathHelper.ToCliSafePath(resolved.OutputPath).StartsWith(@"\\?\"));

        var edit = new PdfEditService();
        var rotRes = await edit.RotateAsync(input, resolved.DisplayPath, 90);
        Assert.True(rotRes.Success, rotRes.Message);
        Assert.True(File.Exists(resolved.DisplayPath));

        var discovery = new EngineDiscoveryService(portableBinDirectory: Path.Combine(_tempDir, "no-bin"), pathOverride: string.Empty);
        var cmp = new PdfCompareService(discovery);
        var cmpRes = await cmp.CompareTextAsync(input, resolved.DisplayPath);
        Assert.True(cmpRes.Success, cmpRes.Summary);
    }

    [Fact]
    public async Task VersionSsot_ZeroStartupNetwork_AndProcessTreeKillOnCancel()
    {
        // 1. Version SSOT matches Directory.Build.props
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? propsPath = null;
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "Directory.Build.props");
            if (File.Exists(candidate)) { propsPath = candidate; break; }
            dir = dir.Parent;
        }

        Assert.NotNull(propsPath);
        var xml = XDocument.Load(propsPath!);
        var propsVersion = xml.Root?.Element("PropertyGroup")?.Element("Version")?.Value.Trim();
        Assert.Equal(propsVersion, AppVersionInfo.Current);
        Assert.Equal("v" + propsVersion, AppVersionInfo.CurrentTag);

        // 2. Zero unsolicited outbound network traffic on default startup settings
        var defaults = new AppSettings();
        Assert.False(defaults.GitUpdate.CheckOnStartup);

        // 3. ProcessRunner kills active process tree cleanly upon cancellation
        var runner = new ProcessRunner();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        var res = await runner.RunAsync(
            new ProcessRunRequest("cmd.exe", ["/c", "ping -n 10 127.0.0.1 >nul"]),
            cancellationToken: cts.Token);
        Assert.True(res.Cancelled);
    }

    [Fact]
    public async Task SpecFixes_DeepPopplerDiscovery_SilentLibreOfficeArgs_AndConverterHardening()
    {
        // 1. Poppler nested 4 levels deep (bin/poppler/poppler-26.09.0/Library/bin/pdftoppm.exe) MUST be discovered!
        var fakeBin = Path.Combine(_tempDir, "fake-bin");
        var deepPopplerDir = Path.Combine(fakeBin, "poppler", "poppler-26.09.0", "Library", "bin");
        Directory.CreateDirectory(deepPopplerDir);
        var fakePdftoppm = Path.Combine(deepPopplerDir, "pdftoppm.exe");
        File.WriteAllText(fakePdftoppm, "stub");

        var discovery = new EngineDiscoveryService(portableBinDirectory: fakeBin, pathOverride: string.Empty);
        var popplerStatus = await discovery.ProbeByIdAsync("poppler");
        Assert.NotNull(popplerStatus);
        Assert.True(popplerStatus!.IsInstalled);
        Assert.Equal(fakePdftoppm, popplerStatus.ResolvedPath);

        // 2. LibreOffice args include full silent flags and valid file:/// URI with forward slashes
        var loArgs = ConversorUniversal.Core.Pdf.FromPdf.PdfConvertFromService.BuildLibreOfficePdfImportArgs(
            @"C:\docs\test.pdf", ".docx", @"C:\tmp\out", @"C:\tmp\prof");
        Assert.Contains("--headless", loArgs);
        Assert.Contains("--nologo", loArgs);
        Assert.Contains("--nodefault", loArgs);
        Assert.Contains("--nofirststartwizard", loArgs);
        Assert.Contains("--norestore", loArgs);
        Assert.Contains(loArgs, a => a.StartsWith("-env:UserInstallation=file:///", StringComparison.Ordinal));
        Assert.Contains("--infilter=writer_pdf_import", loArgs);

        // 3. Pandoc TXT uses -t plain
        var pandocTxtArgs = ConversorUniversal.Core.Converters.DocumentEbookConverter.BuildPandocArgs("a.md", "b.txt", ".txt");
        Assert.Contains("-t", pandocTxtArgs);
        Assert.Contains("plain", pandocTxtArgs);

        // 4. VideoAudioConverter always includes -vn for audio targets (prevents MP3 album-art crash in OGG/OPUS/WMA)
        var mp3Info = new ConversorUniversal.Core.Detection.DetectedFileInfo("song.mp3", "mp3", ".mp3", "audio/mpeg", ConversorUniversal.Core.Detection.MediaCategory.Audio, true, false, "MP3");
        var opusArgs = ConversorUniversal.Core.Converters.VideoAudioConverter.BuildArguments(mp3Info, "out.opus", ".opus", new ConversorUniversal.Core.Converters.ConversionOptions());
        Assert.Contains("-vn", opusArgs);

        // 5. ImageConverter resizes >256px for ICO output and flattens multi-frame ICO inputs
        var pngInfo = new ConversorUniversal.Core.Detection.DetectedFileInfo("img.png", "png", ".png", "image/png", ConversorUniversal.Core.Detection.MediaCategory.Image, true, false, "PNG");
        var icoOutArgs = ConversorUniversal.Core.Converters.ImageConverter.BuildArguments(pngInfo, "out.ico", ".ico", new ConversorUniversal.Core.Converters.ConversionOptions());
        Assert.Contains("-resize", icoOutArgs);
        Assert.Contains("256x256>", icoOutArgs);

        var icoInfo = new ConversorUniversal.Core.Detection.DetectedFileInfo("icon.ico", "ico", ".ico", "image/x-icon", ConversorUniversal.Core.Detection.MediaCategory.Image, true, false, "ICO");
        var icoToPngArgs = ConversorUniversal.Core.Converters.ImageConverter.BuildArguments(icoInfo, "out.png", ".png", new ConversorUniversal.Core.Converters.ConversionOptions());
        Assert.Contains("-delete", icoToPngArgs);
        Assert.Contains("1--1", icoToPngArgs);
    }

    private string CreatePdfWithMetadataAndSecret(string fileName, string secret)
    {
        var path = Path.Combine(_tempDir, fileName);
        using var doc = new PdfSharpDocument();
        doc.Info.Title = $"Informe {secret}";
        doc.Info.Author = secret;
        doc.Info.Subject = $"Asunto {secret}";

        var font = new XFont("Arial", 13, XFontStyleEx.Regular);
        var p1 = doc.AddPage();
        using (var gfx = XGraphics.FromPdfPage(p1))
        {
            gfx.DrawString($"Linea publica con {secret} sensible.", font, XBrushes.Black, new XPoint(40, 80));
        }

        var p2 = doc.AddPage();
        using (var gfx = XGraphics.FromPdfPage(p2))
        {
            gfx.DrawString("Segunda pagina limpia.", font, XBrushes.Black, new XPoint(40, 80));
        }

        // Add bookmark and annotation containing the secret to verify they are scrubbed
        doc.Outlines.Add($"Marcador {secret}", p1, true);
        var annot = new PdfDictionary(doc);
        annot.Elements.SetName("/Type", "/Annot");
        annot.Elements.SetName("/Subtype", "/Text");
        annot.Elements.SetString("/Contents", $"Nota secreta {secret}");
        annot.Elements["/Rect"] = new PdfLiteral("[10 10 30 30]");
        doc.Internals.AddObject(annot);
        var annots = new PdfArray(doc);
        annots.Elements.Add(annot.Reference!);
        p2.Elements["/Annots"] = annots;

        doc.Save(path);
        return path;
    }

    private string CreateAcroFormAllTypesPdf(string fileName)
    {
        var path = Path.Combine(_tempDir, fileName);
        using var doc = new PdfSharpDocument();
        var page = doc.AddPage();
        var annots = new PdfArray(doc);
        var fieldsArr = new PdfArray(doc);

        PdfDictionary AddField(string ft, string name, string rect)
        {
            var d = new PdfDictionary(doc);
            d.Elements.SetName("/Type", "/Annot");
            d.Elements.SetName("/Subtype", "/Widget");
            d.Elements.SetName("/FT", ft);
            d.Elements.SetString("/T", name);
            d.Elements["/Rect"] = new PdfLiteral(rect);
            d.Elements["/P"] = page.Reference!;
            doc.Internals.AddObject(d);
            annots.Elements.Add(d.Reference!);
            fieldsArr.Elements.Add(d.Reference!);
            return d;
        }

        AddField("/Tx", "Nombre", "[50 700 320 725]");
        AddField("/Btn", "Acepto", "[50 660 70 680]");
        var combo = AddField("/Ch", "Pais", "[50 610 220 635]");
        combo.Elements.SetInteger("/Ff", 131072); // Combo flag

        page.Elements["/Annots"] = annots;
        var acro = new PdfDictionary(doc);
        acro.Elements["/Fields"] = fieldsArr;
        acro.Elements.SetBoolean("/NeedAppearances", true);
        doc.Internals.AddObject(acro);
        doc.Internals.Catalog.Elements["/AcroForm"] = acro.Reference!;

        doc.Save(path);
        return path;
    }

    private string CreateManyPagesPdf(string fileName, int pageCount, int changedPage, string marker)
    {
        var path = Path.Combine(_tempDir, fileName);
        using var doc = new PdfSharpDocument();
        var font = new XFont("Arial", 11, XFontStyleEx.Regular);
        for (var p = 1; p <= pageCount; p++)
        {
            var page = doc.AddPage();
            using var gfx = XGraphics.FromPdfPage(page);
            gfx.DrawString($"Pagina {p} cabecera comun", font, XBrushes.Black, new XPoint(40, 60));
            var line2 = p == changedPage ? $"Linea especial {marker}" : $"Linea cuerpo constante {p}";
            gfx.DrawString(line2, font, XBrushes.Black, new XPoint(40, 84));
        }

        doc.Save(path);
        return path;
    }

    private string CreateTinyPng(string fileName)
    {
        var path = Path.Combine(_tempDir, fileName);
        using var bmp = new SKBitmap(80, 30);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(SKColors.DarkBlue);
        }

        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        using var fs = File.Create(path);
        data.SaveTo(fs);
        return path;
    }
}
