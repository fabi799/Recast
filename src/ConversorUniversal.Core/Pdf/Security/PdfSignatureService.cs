using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using ConversorUniversal.Core.Paths;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace ConversorUniversal.Core.Pdf.Security;

public sealed record PdfVisualSignatureOptions(
    string SignatureImagePngPath,
    int PageNumber = 1,
    double XPercent = 62,
    double YPercent = 82,
    double WidthPercent = 28,
    double HeightPercent = 10,
    string? CaptionText = null);

public sealed record PdfDigitalSignatureOptions(
    string CertificatePfxPath,
    string CertificatePassword,
    string Reason = "Documento firmado localmente con Recast",
    string Location = "Local",
    PdfVisualSignatureOptions? VisualAppearance = null);

public sealed record PdfSignatureVerificationResult(
    bool IsValid,
    bool HasDigitalSignature,
    string SignerSubject,
    DateTimeOffset? SigningTime,
    string Reason,
    string Location,
    string Message);

public sealed record PdfStructureValidationResult(
    bool IsValid,
    bool HasValidHeader,
    bool HasValidXref,
    int VerifiedObjectCount,
    bool ByteRangeCoversEntireFileExceptContents,
    bool CryptographicSignatureValid,
    string Message);

public sealed partial class PdfSignatureService
{
    private const int ContentsHexCapacity = 16384; // 8192 bytes DER capacity
    private const string ByteRangePlaceholder = "[0 0000000000 0000000000 0000000000]"; // 36 chars fixed width

    static PdfSignatureService()
    {
        try
        {
            GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        }
        catch
        {
            // Ignore if already set.
        }
    }

    public Task<PdfOperationResult> ApplyVisualSignatureAsync(
        string inputPdf,
        string outputPdf,
        PdfVisualSignatureOptions options,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var extInput = WindowsPathHelper.ToExtendedPath(inputPdf);
                var extOutput = WindowsPathHelper.ToExtendedPath(outputPdf);
                var extImg = WindowsPathHelper.ToExtendedPath(options.SignatureImagePngPath);

                if (!File.Exists(extInput))
                {
                    return Fail(sw, $"No se encontró el archivo PDF: {inputPdf}");
                }

                if (string.IsNullOrWhiteSpace(options.SignatureImagePngPath) || !File.Exists(extImg))
                {
                    return Fail(sw, "Dibuja o importa una imagen de firma válida (PNG) antes de firmar.");
                }

                var originalBytes = new FileInfo(extInput).Length;
                int targetPage;
                using (var doc = PdfReader.Open(extInput, PdfDocumentOpenMode.Modify))
                {
                    targetPage = Math.Clamp(options.PageNumber, 1, doc.PageCount);
                    StampVisualAppearance(doc, options);

                    EnsureParentDirectory(extOutput);
                    doc.Save(extOutput);
                }

                sw.Stop();
                var resultBytes = new FileInfo(extOutput).Length;
                return new PdfOperationResult(
                    true,
                    [WindowsPathHelper.StripExtendedPrefix(outputPdf)],
                    $"Firma visual estampada en la página {targetPage}.",
                    "PDFsharp (nativo): Firma visual",
                    $"Entrada: {inputPdf}\nSalida: {outputPdf}",
                    sw.Elapsed,
                    originalBytes,
                    resultBytes);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Fail(sw, $"Error al estampar firma visual: {ex.Message}");
            }
        }, ct);
    }

    public Task<PdfOperationResult> SignDigitallyAsync(
        string inputPdf,
        string outputPdf,
        PdfDigitalSignatureOptions options,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var extInput = WindowsPathHelper.ToExtendedPath(inputPdf);
                var extOutput = WindowsPathHelper.ToExtendedPath(outputPdf);
                var extPfx = WindowsPathHelper.ToExtendedPath(options.CertificatePfxPath);

                if (!File.Exists(extInput))
                {
                    return Fail(sw, $"No se encontró el archivo PDF: {inputPdf}");
                }

                if (string.IsNullOrWhiteSpace(options.CertificatePfxPath) || !File.Exists(extPfx))
                {
                    return Fail(sw, "Selecciona un certificado digital local válido (.p12 / .pfx).");
                }

                X509Certificate2 cert;
                try
                {
                    cert = X509CertificateLoader.LoadPkcs12FromFile(
                        extPfx,
                        options.CertificatePassword,
                        X509KeyStorageFlags.Exportable);
                }
                catch (CryptographicException)
                {
                    return Fail(sw, "No se pudo abrir el certificado .p12/.pfx (verifica la contraseña).");
                }

                using (cert)
                {
                    if (!cert.HasPrivateKey)
                    {
                        return Fail(sw, "El certificado seleccionado no contiene clave privada para firmar.");
                    }

                    ct.ThrowIfCancellationRequested();
                    var originalBytes = new FileInfo(extInput).Length;

                    // 1. Open PDF, optionally stamp visual appearance, and embed /Sig dictionary + /AcroForm /SigFlags 3
                    byte[] preparedBytes;
                    using (var doc = PdfReader.Open(extInput, PdfDocumentOpenMode.Modify))
                    {
                        if (options.VisualAppearance is not null &&
                            !string.IsNullOrWhiteSpace(options.VisualAppearance.SignatureImagePngPath) &&
                            File.Exists(WindowsPathHelper.ToExtendedPath(options.VisualAppearance.SignatureImagePngPath)))
                        {
                            StampVisualAppearance(doc, options.VisualAppearance);
                        }

                        var targetPageIndex = options.VisualAppearance is not null
                            ? Math.Clamp(options.VisualAppearance.PageNumber, 1, doc.PageCount) - 1
                            : 0;
                        var targetPage = doc.Pages[targetPageIndex];

                        var now = DateTimeOffset.Now;
                        var pdfDate = FormatPdfDate(now);
                        var signerName = cert.GetNameInfo(X509NameType.SimpleName, false);
                        if (string.IsNullOrWhiteSpace(signerName)) signerName = cert.Subject;

                        var sigDict = new PdfDictionary(doc);
                        sigDict.Elements.SetName("/Type", "/Sig");
                        sigDict.Elements.SetName("/Filter", "/Adobe.PPKLite");
                        sigDict.Elements.SetName("/SubFilter", "/adbe.pkcs7.detached");
                        sigDict.Elements.SetString("/Name", signerName);
                        if (!string.IsNullOrWhiteSpace(options.Reason))
                        {
                            sigDict.Elements.SetString("/Reason", options.Reason);
                        }

                        if (!string.IsNullOrWhiteSpace(options.Location))
                        {
                            sigDict.Elements.SetString("/Location", options.Location);
                        }

                        sigDict.Elements.SetString("/M", pdfDate);
                        sigDict.Elements["/ByteRange"] = new PdfLiteral(ByteRangePlaceholder);
                        sigDict.Elements["/Contents"] = new PdfLiteral("<" + new string('0', ContentsHexCapacity) + ">");
                        doc.Internals.AddObject(sigDict);

                        var sigField = new PdfDictionary(doc);
                        sigField.Elements.SetName("/Type", "/Annot");
                        sigField.Elements.SetName("/Subtype", "/Widget");
                        sigField.Elements.SetName("/FT", "/Sig");
                        sigField.Elements.SetString("/T", $"RecastSignature_{now:yyyyMMddHHmmss}");
                        sigField.Elements.SetInteger("/F", 132);
                        sigField.Elements["/V"] = sigDict.Reference!;
                        sigField.Elements["/P"] = targetPage.Reference!;
                        sigField.Elements["/Rect"] = new PdfLiteral("[0 0 0 0]");
                        doc.Internals.AddObject(sigField);

                        var annots = targetPage.Elements.GetArray("/Annots");
                        if (annots is null)
                        {
                            annots = new PdfArray(doc);
                            targetPage.Elements["/Annots"] = annots;
                        }

                        annots.Elements.Add(sigField.Reference!);

                        var acroForm = doc.Internals.Catalog.Elements.GetDictionary("/AcroForm");
                        if (acroForm is null)
                        {
                            acroForm = new PdfDictionary(doc);
                            doc.Internals.AddObject(acroForm);
                            doc.Internals.Catalog.Elements["/AcroForm"] = acroForm.Reference!;
                        }

                        acroForm.Elements.SetInteger("/SigFlags", 3);
                        var fields = acroForm.Elements.GetArray("/Fields");
                        if (fields is null)
                        {
                            fields = new PdfArray(doc);
                            acroForm.Elements["/Fields"] = fields;
                        }

                        fields.Elements.Add(sigField.Reference!);

                        using var ms = new MemoryStream();
                        doc.Save(ms, closeStream: false);
                        preparedBytes = ms.ToArray();
                    }

                    ct.ThrowIfCancellationRequested();

                    // 2. Locate exact byte positions of /ByteRange placeholder and /Contents <0000...> inside the /Sig dict
                    var placeholderBytes = Encoding.ASCII.GetBytes(ByteRangePlaceholder);
                    var byteRangePos = IndexOfSequence(preparedBytes, placeholderBytes, 0);
                    if (byteRangePos < 0)
                    {
                        return Fail(sw, "No se pudo localizar el marcador /ByteRange en el PDF generado.");
                    }

                    var contentsMarker = Encoding.ASCII.GetBytes("<" + new string('0', 64));
                    var contentsLtPos = IndexOfSequence(preparedBytes, contentsMarker, byteRangePos);
                    if (contentsLtPos < 0)
                    {
                        contentsLtPos = IndexOfSequence(preparedBytes, contentsMarker, 0);
                    }

                    if (contentsLtPos < 0)
                    {
                        return Fail(sw, "No se pudo localizar el marcador /Contents en el PDF generado.");
                    }

                    var contentsGtPos = contentsLtPos + 1 + ContentsHexCapacity;
                    if (contentsGtPos >= preparedBytes.Length || preparedBytes[contentsGtPos] != (byte)'>')
                    {
                        return Fail(sw, "Estructura /Contents inesperada al calcular /ByteRange.");
                    }

                    var range1Len = contentsLtPos;
                    var range2Start = contentsGtPos + 1;
                    var range2Len = preparedBytes.Length - range2Start;

                    var actualByteRange = $"[0 {range1Len} {range2Start} {range2Len}]";
                    if (actualByteRange.Length > ByteRangePlaceholder.Length)
                    {
                        return Fail(sw, "El tamaño del PDF excede el ancho reservado de /ByteRange.");
                    }

                    // Patch in-place with identical byte length so ZERO XREF byte offsets shift!
                    var paddedByteRange = actualByteRange.PadRight(ByteRangePlaceholder.Length, ' ');
                    var paddedBytes = Encoding.ASCII.GetBytes(paddedByteRange);
                    Buffer.BlockCopy(paddedBytes, 0, preparedBytes, byteRangePos, paddedBytes.Length);

                    // 3. Compute detached PKCS#7 / CMS signature over the exact two byte ranges
                    var signedContent = new byte[range1Len + range2Len];
                    Buffer.BlockCopy(preparedBytes, 0, signedContent, 0, range1Len);
                    Buffer.BlockCopy(preparedBytes, range2Start, signedContent, range1Len, range2Len);

                    var contentInfo = new ContentInfo(signedContent);
                    var signedCms = new SignedCms(contentInfo, detached: true);
                    var signer = new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber, cert)
                    {
                        DigestAlgorithm = new Oid("2.16.840.1.101.3.4.2.1"), // SHA-256
                        IncludeOption = X509IncludeOption.ExcludeRoot
                    };
                    signer.SignedAttributes.Add(new Pkcs9SigningTime(DateTime.UtcNow));
                    signedCms.ComputeSignature(signer, silent: true);

                    var cmsDer = signedCms.Encode();
                    var cmsHex = Convert.ToHexString(cmsDer);
                    if (cmsHex.Length > ContentsHexCapacity)
                    {
                        return Fail(sw, $"La firma PKCS#7 ({cmsDer.Length} bytes) excede la capacidad reservada.");
                    }

                    var hexBytes = Encoding.ASCII.GetBytes(cmsHex);
                    Buffer.BlockCopy(hexBytes, 0, preparedBytes, contentsLtPos + 1, hexBytes.Length);

                    EnsureParentDirectory(extOutput);
                    File.WriteAllBytes(extOutput, preparedBytes);
                    sw.Stop();

                    var resultBytes = new FileInfo(extOutput).Length;
                    return new PdfOperationResult(
                        true,
                        [WindowsPathHelper.StripExtendedPrefix(outputPdf)],
                        $"PDF firmado digitalmente (PKCS#7 / SHA-256) con certificado '{cert.GetNameInfo(X509NameType.SimpleName, false)}'.",
                        $"SignedCms PKCS#7 detached (SHA-256) — certificado: {Path.GetFileName(options.CertificatePfxPath)} (contraseña oculta)",
                        $"Entrada: {inputPdf}\nSalida: {outputPdf}\nByteRange: {actualByteRange}\nFirma DER: {cmsDer.Length} bytes",
                        sw.Elapsed,
                        originalBytes,
                        resultBytes);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Fail(sw, $"Error al firmar digitalmente el PDF: {ex.Message}");
            }
        }, ct);
    }

    public static PdfSignatureVerificationResult VerifyDigitalSignature(string pdfPath)
    {
        var extPath = WindowsPathHelper.ToExtendedPath(pdfPath);
        if (!File.Exists(extPath))
        {
            return new PdfSignatureVerificationResult(false, false, string.Empty, null, string.Empty, string.Empty, "Archivo no encontrado.");
        }

        var bytes = File.ReadAllBytes(extPath);
        var ascii = Encoding.Latin1.GetString(bytes);

        var matches = ByteRangeRegex().Matches(ascii);
        if (matches.Count == 0)
        {
            return new PdfSignatureVerificationResult(false, false, string.Empty, null, string.Empty, string.Empty, "El PDF no contiene ningún campo /ByteRange de firma digital.");
        }

        var brMatch = matches[^1];
        var offset1 = int.Parse(brMatch.Groups[1].Value, CultureInfo.InvariantCulture);
        var len1 = int.Parse(brMatch.Groups[2].Value, CultureInfo.InvariantCulture);
        var offset2 = int.Parse(brMatch.Groups[3].Value, CultureInfo.InvariantCulture);
        var len2 = int.Parse(brMatch.Groups[4].Value, CultureInfo.InvariantCulture);

        if (offset1 < 0 || len1 <= 0 || offset2 <= offset1 + len1 || offset2 + len2 > bytes.Length)
        {
            return new PdfSignatureVerificationResult(false, true, string.Empty, null, string.Empty, string.Empty, "Los desplazamientos de /ByteRange están corruptos o fuera de rango.");
        }

        var startHex = offset1 + len1;
        var endHex = offset2 - 1;
        if (bytes[startHex] != (byte)'<' || bytes[endHex] != (byte)'>')
        {
            return new PdfSignatureVerificationResult(false, true, string.Empty, null, string.Empty, string.Empty, "El delimitador /Contents <...> no coincide con /ByteRange.");
        }

        var hexSpan = Encoding.ASCII.GetString(bytes, startHex + 1, endHex - startHex - 1).Trim();
        var rawCms = Convert.FromHexString(hexSpan);
        var cmsDer = TrimTrailingPadding(rawCms);

        var signedContent = new byte[len1 + len2];
        Buffer.BlockCopy(bytes, offset1, signedContent, 0, len1);
        Buffer.BlockCopy(bytes, offset2, signedContent, len1, len2);

        try
        {
            var signedCms = new SignedCms(new ContentInfo(signedContent), detached: true);
            signedCms.Decode(cmsDer);
            signedCms.CheckSignature(verifySignatureOnly: true);

            var signerInfo = signedCms.SignerInfos.Count > 0 ? signedCms.SignerInfos[0] : null;
            var subject = signerInfo?.Certificate?.Subject ?? "Firmante desconocido";
            DateTimeOffset? signingTime = null;
            if (signerInfo is not null)
            {
                foreach (var attr in signerInfo.SignedAttributes)
                {
                    if (attr.Values.Count > 0 && attr.Values[0] is Pkcs9SigningTime st)
                    {
                        signingTime = new DateTimeOffset(st.SigningTime.ToUniversalTime(), TimeSpan.Zero);
                        break;
                    }
                }
            }

            var reason = ExtractPdfStringValue(ascii, "/Reason");
            var location = ExtractPdfStringValue(ascii, "/Location");

            return new PdfSignatureVerificationResult(
                true,
                true,
                subject,
                signingTime,
                reason,
                location,
                "Firma criptográfica PKCS#7 íntegra y válida.");
        }
        catch (Exception ex)
        {
            return new PdfSignatureVerificationResult(false, true, string.Empty, null, string.Empty, string.Empty, $"Firma inválida o documento alterado: {ex.Message}");
        }
    }

    public static PdfStructureValidationResult ValidateSignedPdfStructure(string pdfPath)
    {
        var extPath = WindowsPathHelper.ToExtendedPath(pdfPath);
        if (!File.Exists(extPath))
        {
            return new PdfStructureValidationResult(false, false, false, 0, false, false, "Archivo no encontrado.");
        }

        var bytes = File.ReadAllBytes(extPath);
        var ascii = Encoding.Latin1.GetString(bytes);

        var hasHeader = ascii.StartsWith("%PDF-", StringComparison.Ordinal);
        if (!hasHeader)
        {
            return new PdfStructureValidationResult(false, false, false, 0, false, false, "Cabecera %PDF- inválida.");
        }

        // 1. Validate XREF table: locate startxref and verify every in-use object offset points to "<obj> <gen> obj"
        var startXrefMatches = StartXrefRegex().Matches(ascii);
        if (startXrefMatches.Count == 0)
        {
            return new PdfStructureValidationResult(false, true, false, 0, false, false, "No se encontró startxref.");
        }

        var xrefOffset = int.Parse(startXrefMatches[^1].Groups[1].Value, CultureInfo.InvariantCulture);
        if (xrefOffset <= 0 || xrefOffset >= bytes.Length)
        {
            return new PdfStructureValidationResult(false, true, false, 0, false, false, $"Offset startxref fuera de rango: {xrefOffset}.");
        }

        var xrefSlice = ascii[xrefOffset..];
        var trailerIdx = xrefSlice.IndexOf("trailer", StringComparison.Ordinal);
        if (!xrefSlice.StartsWith("xref", StringComparison.Ordinal) || trailerIdx < 0)
        {
            return new PdfStructureValidationResult(false, true, false, 0, false, false, "Tabla xref estándar no encontrada en startxref.");
        }

        var xrefLines = xrefSlice[..trailerIdx]
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var verifiedObjects = 0;
        var currentObjNum = 0;
        for (var i = 1; i < xrefLines.Length; i++)
        {
            var line = xrefLines[i];
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && int.TryParse(parts[0], out var startNum))
            {
                currentObjNum = startNum;
                continue;
            }

            if (parts.Length == 3 && parts[2] == "n" &&
                int.TryParse(parts[0], out var objOffset) &&
                int.TryParse(parts[1], out var objGen))
            {
                var expectedHeader = $"{currentObjNum} {objGen} obj";
                if (objOffset < 0 || objOffset + expectedHeader.Length > ascii.Length ||
                    !ascii.AsSpan(objOffset, expectedHeader.Length).SequenceEqual(expectedHeader))
                {
                    return new PdfStructureValidationResult(
                        false, true, false, verifiedObjects, false, false,
                        $"Desplazamiento XREF corrupto para objeto {currentObjNum} {objGen} en offset {objOffset}.");
                }

                verifiedObjects++;
                currentObjNum++;
            }
            else if (parts.Length == 3 && parts[2] == "f")
            {
                currentObjNum++;
            }
        }

        var hasValidXref = verifiedObjects > 0;

        // 2. Verify /ByteRange covers 100% of file except /Contents <...>
        var brMatches = ByteRangeRegex().Matches(ascii);
        if (brMatches.Count == 0)
        {
            return new PdfStructureValidationResult(false, true, hasValidXref, verifiedObjects, false, false, "No se encontró /ByteRange.");
        }

        var br = brMatches[^1];
        var o1 = int.Parse(br.Groups[1].Value, CultureInfo.InvariantCulture);
        var l1 = int.Parse(br.Groups[2].Value, CultureInfo.InvariantCulture);
        var o2 = int.Parse(br.Groups[3].Value, CultureInfo.InvariantCulture);
        var l2 = int.Parse(br.Groups[4].Value, CultureInfo.InvariantCulture);

        var fullCoverage = o1 == 0
                           && l1 > 0
                           && o2 > l1 + 2
                           && o2 + l2 == bytes.Length
                           && bytes[l1] == (byte)'<'
                           && bytes[o2 - 1] == (byte)'>';

        // 3. Verify cryptographic PKCS#7 signature
        var sigVerify = VerifyDigitalSignature(extPath);
        var allOk = hasHeader && hasValidXref && fullCoverage && sigVerify.IsValid;

        return new PdfStructureValidationResult(
            allOk,
            hasHeader,
            hasValidXref,
            verifiedObjects,
            fullCoverage,
            sigVerify.IsValid,
            allOk
                ? $"Estructura PDF íntegra ({verifiedObjects} objetos XREF verificados, ByteRange 100 % exacto y firma PKCS#7 válida)."
                : $"Validación fallida: XREF={hasValidXref}, ByteRange={fullCoverage}, Firma={sigVerify.Message}");
    }

    private static void StampVisualAppearance(PdfDocument doc, PdfVisualSignatureOptions options)
    {
        var pageIndex = Math.Clamp(options.PageNumber, 1, doc.PageCount) - 1;
        var page = doc.Pages[pageIndex];
        var pw = page.Width.Point;
        var ph = page.Height.Point;

        var x = Math.Clamp(options.XPercent, 0, 98) / 100.0 * pw;
        var y = Math.Clamp(options.YPercent, 0, 98) / 100.0 * ph;
        var w = Math.Clamp(options.WidthPercent, 4, 95) / 100.0 * pw;
        var h = Math.Clamp(options.HeightPercent, 3, 50) / 100.0 * ph;

        using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
        using var xImg = XImage.FromFile(WindowsPathHelper.ToExtendedPath(options.SignatureImagePngPath));
        gfx.DrawImage(xImg, x, y, w, h);

        if (!string.IsNullOrWhiteSpace(options.CaptionText))
        {
            var font = new XFont("Arial", 7.5, XFontStyleEx.Regular);
            gfx.DrawString(options.CaptionText, font, XBrushes.DimGray, new XRect(x, y + h + 2, w, 14), XStringFormats.TopLeft);
        }
    }

    private static byte[] TrimTrailingPadding(byte[] derWithPadding)
    {
        if (derWithPadding.Length < 4 || derWithPadding[0] != 0x30)
        {
            return derWithPadding;
        }

        var lenByte = derWithPadding[1];
        int headerLen;
        int contentLen;
        if ((lenByte & 0x80) == 0)
        {
            headerLen = 2;
            contentLen = lenByte;
        }
        else
        {
            var numLenBytes = lenByte & 0x7F;
            if (numLenBytes < 1 || numLenBytes > 4 || 2 + numLenBytes > derWithPadding.Length)
            {
                return derWithPadding;
            }

            headerLen = 2 + numLenBytes;
            contentLen = 0;
            for (var i = 0; i < numLenBytes; i++)
            {
                contentLen = (contentLen << 8) | derWithPadding[2 + i];
            }
        }

        var totalLen = headerLen + contentLen;
        if (totalLen > 0 && totalLen <= derWithPadding.Length)
        {
            var exact = new byte[totalLen];
            Buffer.BlockCopy(derWithPadding, 0, exact, 0, totalLen);
            return exact;
        }

        return derWithPadding;
    }

    private static string ExtractPdfStringValue(string ascii, string key)
    {
        var idx = ascii.LastIndexOf(key + "(", StringComparison.Ordinal);
        if (idx < 0) idx = ascii.LastIndexOf(key + " (", StringComparison.Ordinal);
        if (idx < 0) return string.Empty;

        var start = ascii.IndexOf('(', idx);
        if (start < 0) return string.Empty;
        var end = ascii.IndexOf(')', start + 1);
        return end > start ? ascii[(start + 1)..end] : string.Empty;
    }

    private static int IndexOfSequence(byte[] haystack, byte[] needle, int startIndex)
    {
        if (needle.Length == 0 || startIndex < 0 || haystack.Length - startIndex < needle.Length) return -1;
        for (var i = startIndex; i <= haystack.Length - needle.Length; i++)
        {
            var match = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j])
                {
                    match = false;
                    break;
                }
            }

            if (match) return i;
        }

        return -1;
    }

    private static string FormatPdfDate(DateTimeOffset dt)
    {
        var offset = dt.Offset;
        var sign = offset >= TimeSpan.Zero ? "+" : "-";
        var abs = offset.Duration();
        return $"D:{dt:yyyyMMddHHmmss}{sign}{abs.Hours:00}'{abs.Minutes:00}'";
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
        return new PdfOperationResult(false, [], message, "PdfSignatureService", message, sw.Elapsed);
    }

    [GeneratedRegex(@"/ByteRange\s*\[\s*(\d+)\s+(\d+)\s+(\d+)\s+(\d+)\s*\]")]
    private static partial Regex ByteRangeRegex();

    [GeneratedRegex(@"startxref\s+(\d+)")]
    private static partial Regex StartXrefRegex();
}
