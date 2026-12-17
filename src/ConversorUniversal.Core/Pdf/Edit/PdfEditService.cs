using System.Diagnostics;
using System.Globalization;
using ConversorUniversal.Core.Paths;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.AcroForms;
using PdfSharp.Pdf.IO;
using SkiaSharp;

namespace ConversorUniversal.Core.Pdf.Edit;

public enum PdfPageNumberPosition
{
    TopLeft = 0,
    TopCenter = 1,
    TopRight = 2,
    BottomLeft = 3,
    BottomCenter = 4,
    BottomRight = 5
}

public enum PdfPageNumberFormat
{
    NumberOnly = 0,       // "1"
    NumberSlashTotal = 1, // "1 / 12"
    PageOfTotal = 2       // "Página 1 de 12"
}

public sealed record PdfPageNumberOptions(
    PdfPageNumberPosition Position = PdfPageNumberPosition.BottomCenter,
    PdfPageNumberFormat Format = PdfPageNumberFormat.NumberSlashTotal,
    int StartNumber = 1,
    string? PageRangeSpec = null,
    double FontSize = 11,
    string ColorHex = "#333333",
    double Opacity = 0.9,
    double MarginPoints = 24);

public enum PdfWatermarkPosition
{
    Center = 0,
    Tile = 1,
    TopLeft = 2,
    TopRight = 3,
    BottomLeft = 4,
    BottomRight = 5
}

public enum PdfWatermarkLayer
{
    OverContent = 0,
    BehindContent = 1
}

public sealed record PdfWatermarkOptions(
    bool IsImageMode = false,
    string Text = "CONFIDENCIAL",
    string? ImagePath = null,
    double AngleDegrees = -35,
    double Opacity = 0.25,
    double ScaleOrFontSize = 48,
    string ColorHex = "#808080",
    PdfWatermarkPosition Position = PdfWatermarkPosition.Center,
    PdfWatermarkLayer Layer = PdfWatermarkLayer.OverContent,
    string? PageRangeSpec = null);

public enum PdfCropUnit
{
    Millimeters = 0,
    Points = 1
}

public sealed record PdfCropOptions(
    double Top = 0,
    double Bottom = 0,
    double Left = 0,
    double Right = 0,
    PdfCropUnit Unit = PdfCropUnit.Millimeters,
    string? PageRangeSpec = null);

public sealed record PdfFormFieldInfo(
    string Name,
    string FieldType,
    string Value,
    bool IsChecked,
    IReadOnlyList<string> Options,
    bool IsReadOnly);

public enum PdfEditorAnnotationKind
{
    Text = 0,
    Image = 1,
    Rectangle = 2,
    Highlight = 3,
    Line = 4
}

public sealed record PdfEditorAnnotation(
    PdfEditorAnnotationKind Kind,
    int PageNumber,
    double XPercent,
    double YPercent,
    double WidthPercent = 25,
    double HeightPercent = 8,
    string? Text = null,
    string? ImagePath = null,
    string ColorHex = "#E09F3E",
    double Opacity = 1.0,
    double FontSize = 14,
    double StrokeWidth = 2.0);

public sealed class PdfEditService
{
    private const double PointsPerMillimeter = 72.0 / 25.4;

    static PdfEditService()
    {
        try
        {
            GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        }
        catch
        {
            // Ignore if already configured.
        }
    }

    public Task<PdfOperationResult> RotateAsync(
        string inputPdf,
        string outputPdf,
        int angleDegrees,
        string? pageRangeSpec = null,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var extInput = WindowsPathHelper.ToExtendedPath(inputPdf);
                var extOutput = WindowsPathHelper.ToExtendedPath(outputPdf);
                if (!File.Exists(extInput))
                {
                    return Fail(sw, $"No se encontró el archivo PDF: {inputPdf}");
                }

                var normalizedAngle = ((angleDegrees % 360) + 360) % 360;
                if (normalizedAngle is not (90 or 180 or 270))
                {
                    return Fail(sw, "El ángulo de rotación debe ser 90°, 180° o 270°.");
                }

                var originalBytes = new FileInfo(extInput).Length;
                using var doc = PdfReader.Open(extInput, PdfDocumentOpenMode.Modify);
                var totalPages = doc.PageCount;
                var targetPages = ResolveTargetPages(pageRangeSpec, totalPages);

                foreach (var pageNum in targetPages)
                {
                    ct.ThrowIfCancellationRequested();
                    var page = doc.Pages[pageNum - 1];
                    page.Rotate = (page.Rotate + normalizedAngle) % 360;
                }

                EnsureParentDirectory(extOutput);
                doc.Save(extOutput);
                sw.Stop();

                var resultBytes = new FileInfo(extOutput).Length;
                return new PdfOperationResult(
                    true,
                    [outputPdf],
                    $"Rotadas {targetPages.Count} página(s) {normalizedAngle}° correctamente.",
                    $"PDFsharp (nativo): Rotate {normalizedAngle}° en {targetPages.Count}/{totalPages} páginas",
                    $"Entrada: {inputPdf}\nSalida: {outputPdf}\nPáginas rotadas: {string.Join(", ", targetPages)}",
                    sw.Elapsed,
                    originalBytes,
                    resultBytes);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Fail(sw, $"Error al rotar PDF: {ex.Message}");
            }
        }, ct);
    }

    public Task<PdfOperationResult> AddPageNumbersAsync(
        string inputPdf,
        string outputPdf,
        PdfPageNumberOptions options,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                if (!File.Exists(inputPdf))
                {
                    return Fail(sw, $"No se encontró el archivo PDF: {inputPdf}");
                }

                var originalBytes = new FileInfo(inputPdf).Length;
                using var doc = PdfReader.Open(inputPdf, PdfDocumentOpenMode.Modify);
                var targetPages = ResolveTargetPages(options.PageRangeSpec, doc.PageCount);
                var totalDisplay = options.StartNumber + doc.PageCount - 1;

                var color = ParseXColor(options.ColorHex, options.Opacity, XColors.DimGray);
                var brush = new XSolidBrush(color);
                var fontSize = Math.Clamp(options.FontSize, 6, 72);
                var font = new XFont("Arial", fontSize, XFontStyleEx.Regular);
                var margin = Math.Clamp(options.MarginPoints, 8, 120);

                foreach (var pageNum in targetPages)
                {
                    ct.ThrowIfCancellationRequested();
                    var page = doc.Pages[pageNum - 1];
                    var displayNumber = options.StartNumber + (pageNum - 1);
                    var label = options.Format switch
                    {
                        PdfPageNumberFormat.NumberOnly => displayNumber.ToString(CultureInfo.InvariantCulture),
                        PdfPageNumberFormat.NumberSlashTotal => $"{displayNumber} / {totalDisplay}",
                        PdfPageNumberFormat.PageOfTotal => $"Página {displayNumber} de {totalDisplay}",
                        _ => displayNumber.ToString(CultureInfo.InvariantCulture)
                    };

                    using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
                    var w = page.Width.Point;
                    var h = page.Height.Point;

                    var rect = options.Position switch
                    {
                        PdfPageNumberPosition.TopLeft => new XRect(margin, margin, w - 2 * margin, fontSize * 1.8),
                        PdfPageNumberPosition.TopCenter => new XRect(margin, margin, w - 2 * margin, fontSize * 1.8),
                        PdfPageNumberPosition.TopRight => new XRect(margin, margin, w - 2 * margin, fontSize * 1.8),
                        PdfPageNumberPosition.BottomLeft => new XRect(margin, h - margin - fontSize * 1.8, w - 2 * margin, fontSize * 1.8),
                        PdfPageNumberPosition.BottomCenter => new XRect(margin, h - margin - fontSize * 1.8, w - 2 * margin, fontSize * 1.8),
                        PdfPageNumberPosition.BottomRight => new XRect(margin, h - margin - fontSize * 1.8, w - 2 * margin, fontSize * 1.8),
                        _ => new XRect(margin, h - margin - fontSize * 1.8, w - 2 * margin, fontSize * 1.8)
                    };

                    var format = options.Position switch
                    {
                        PdfPageNumberPosition.TopLeft or PdfPageNumberPosition.BottomLeft => XStringFormats.CenterLeft,
                        PdfPageNumberPosition.TopRight or PdfPageNumberPosition.BottomRight => XStringFormats.CenterRight,
                        _ => XStringFormats.Center
                    };

                    gfx.DrawString(label, font, brush, rect, format);
                }

                EnsureParentDirectory(outputPdf);
                doc.Save(outputPdf);
                sw.Stop();

                var resultBytes = new FileInfo(outputPdf).Length;
                return new PdfOperationResult(
                    true,
                    [outputPdf],
                    $"Numeración añadida a {targetPages.Count} página(s).",
                    $"PDFsharp (nativo): PageNumbers ({options.Position}, {options.Format}, inicio={options.StartNumber})",
                    $"Entrada: {inputPdf}\nSalida: {outputPdf}\nPáginas numeradas: {targetPages.Count}",
                    sw.Elapsed,
                    originalBytes,
                    resultBytes);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Fail(sw, $"Error al numerar páginas: {ex.Message}");
            }
        }, ct);
    }

    public Task<PdfOperationResult> AddWatermarkAsync(
        string inputPdf,
        string outputPdf,
        PdfWatermarkOptions options,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                if (!File.Exists(inputPdf))
                {
                    return Fail(sw, $"No se encontró el archivo PDF: {inputPdf}");
                }

                if (options.IsImageMode)
                {
                    if (string.IsNullOrWhiteSpace(options.ImagePath) || !File.Exists(options.ImagePath))
                    {
                        return Fail(sw, "Selecciona una imagen válida (PNG/JPG) para la marca de agua.");
                    }
                }
                else if (string.IsNullOrWhiteSpace(options.Text))
                {
                    return Fail(sw, "Introduce un texto para la marca de agua.");
                }

                var originalBytes = new FileInfo(inputPdf).Length;
                var opacity = Math.Clamp(options.Opacity, 0.05, 1.0);
                var pageOptions = options.Layer == PdfWatermarkLayer.BehindContent
                    ? XGraphicsPdfPageOptions.Prepend
                    : XGraphicsPdfPageOptions.Append;

                byte[]? alphaImagePng = null;
                if (options.IsImageMode)
                {
                    alphaImagePng = RenderImageWithOpacityPng(options.ImagePath!, opacity);
                }

                using var doc = PdfReader.Open(inputPdf, PdfDocumentOpenMode.Modify);
                var targetPages = ResolveTargetPages(options.PageRangeSpec, doc.PageCount);

                var color = ParseXColor(options.ColorHex, opacity, XColors.Gray);
                var brush = new XSolidBrush(color);
                var fontSize = Math.Clamp(options.ScaleOrFontSize, 8, 180);
                var font = new XFont("Arial", fontSize, XFontStyleEx.Bold);

                foreach (var pageNum in targetPages)
                {
                    ct.ThrowIfCancellationRequested();
                    var page = doc.Pages[pageNum - 1];
                    using var gfx = XGraphics.FromPdfPage(page, pageOptions);
                    var w = page.Width.Point;
                    var h = page.Height.Point;

                    if (options.IsImageMode && alphaImagePng is not null)
                    {
                        using var ms = new MemoryStream(alphaImagePng);
                        using var xImg = XImage.FromStream(ms);
                        var scaleFactor = Math.Clamp(options.ScaleOrFontSize / 100.0, 0.05, 2.0);
                        var drawW = Math.Min(w * 0.85, xImg.PointWidth * scaleFactor);
                        var drawH = drawW * (xImg.PointHeight / Math.Max(1.0, xImg.PointWidth));

                        foreach (var (cx, cy) in GetWatermarkCenters(w, h, options.Position, drawW, drawH))
                        {
                            var state = gfx.Save();
                            gfx.TranslateTransform(cx, cy);
                            if (Math.Abs(options.AngleDegrees) > 0.01)
                            {
                                gfx.RotateTransform(options.AngleDegrees);
                            }

                            gfx.DrawImage(xImg, -drawW / 2.0, -drawH / 2.0, drawW, drawH);
                            gfx.Restore(state);
                        }
                    }
                    else
                    {
                        var textSize = gfx.MeasureString(options.Text, font);
                        foreach (var (cx, cy) in GetWatermarkCenters(w, h, options.Position, textSize.Width, textSize.Height))
                        {
                            var state = gfx.Save();
                            gfx.TranslateTransform(cx, cy);
                            if (Math.Abs(options.AngleDegrees) > 0.01)
                            {
                                gfx.RotateTransform(options.AngleDegrees);
                            }

                            gfx.DrawString(options.Text, font, brush, new XPoint(0, 0), XStringFormats.Center);
                            gfx.Restore(state);
                        }
                    }
                }

                EnsureParentDirectory(outputPdf);
                doc.Save(outputPdf);
                sw.Stop();

                var resultBytes = new FileInfo(outputPdf).Length;
                return new PdfOperationResult(
                    true,
                    [outputPdf],
                    $"Marca de agua aplicada en {targetPages.Count} página(s).",
                    $"PDFsharp (nativo): Watermark ({(options.IsImageMode ? "Imagen" : "Texto")}, {options.Position}, capa={options.Layer})",
                    $"Entrada: {inputPdf}\nSalida: {outputPdf}\nOpacidad: {opacity:P0}, Ángulo: {options.AngleDegrees}°",
                    sw.Elapsed,
                    originalBytes,
                    resultBytes);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Fail(sw, $"Error al aplicar marca de agua: {ex.Message}");
            }
        }, ct);
    }

    public Task<PdfOperationResult> CropAsync(
        string inputPdf,
        string outputPdf,
        PdfCropOptions options,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                if (!File.Exists(inputPdf))
                {
                    return Fail(sw, $"No se encontró el archivo PDF: {inputPdf}");
                }

                if (options.Top < 0 || options.Bottom < 0 || options.Left < 0 || options.Right < 0)
                {
                    return Fail(sw, "Los márgenes de recorte no pueden ser negativos.");
                }

                var factor = options.Unit == PdfCropUnit.Millimeters ? PointsPerMillimeter : 1.0;
                var topPt = options.Top * factor;
                var bottomPt = options.Bottom * factor;
                var leftPt = options.Left * factor;
                var rightPt = options.Right * factor;

                var originalBytes = new FileInfo(inputPdf).Length;
                using var doc = PdfReader.Open(inputPdf, PdfDocumentOpenMode.Modify);
                var targetPages = ResolveTargetPages(options.PageRangeSpec, doc.PageCount);

                foreach (var pageNum in targetPages)
                {
                    ct.ThrowIfCancellationRequested();
                    var page = doc.Pages[pageNum - 1];
                    var baseBox = page.CropBox.IsZero ? page.MediaBox : page.CropBox;

                    var x1 = baseBox.X1;
                    var y1 = baseBox.Y1;
                    var x2 = baseBox.X2;
                    var y2 = baseBox.Y2;

                    var rotation = ((page.Rotate % 360) + 360) % 360;
                    switch (rotation)
                    {
                        case 90:
                            x1 += topPt;
                            x2 -= bottomPt;
                            y1 += leftPt;
                            y2 -= rightPt;
                            break;
                        case 180:
                            x1 += rightPt;
                            x2 -= leftPt;
                            y1 += topPt;
                            y2 -= bottomPt;
                            break;
                        case 270:
                            x1 += bottomPt;
                            x2 -= topPt;
                            y1 += rightPt;
                            y2 -= leftPt;
                            break;
                        default: // 0
                            x1 += leftPt;
                            x2 -= rightPt;
                            y1 += bottomPt;
                            y2 -= topPt;
                            break;
                    }

                    if (x2 - x1 < 12 || y2 - y1 < 12)
                    {
                        return Fail(sw, $"Los márgenes de recorte son demasiado grandes para la página {pageNum}.");
                    }

                    page.CropBox = new PdfRectangle(new XPoint(x1, y1), new XPoint(x2, y2));
                }

                EnsureParentDirectory(outputPdf);
                doc.Save(outputPdf);
                sw.Stop();

                var resultBytes = new FileInfo(outputPdf).Length;
                return new PdfOperationResult(
                    true,
                    [outputPdf],
                    $"Recorte aplicado a {targetPages.Count} página(s).",
                    $"PDFsharp (nativo): CropBox (T={options.Top}, B={options.Bottom}, L={options.Left}, R={options.Right} {options.Unit})",
                    $"Entrada: {inputPdf}\nSalida: {outputPdf}\nPáginas recortadas: {targetPages.Count}",
                    sw.Elapsed,
                    originalBytes,
                    resultBytes);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Fail(sw, $"Error al recortar PDF: {ex.Message}");
            }
        }, ct);
    }

    public IReadOnlyList<PdfFormFieldInfo> ReadFormFields(string inputPdf)
    {
        if (!File.Exists(inputPdf))
        {
            return [];
        }

        using var doc = PdfReader.Open(inputPdf, PdfDocumentOpenMode.Import);
        if (!doc.Internals.Catalog.Elements.ContainsKey("/AcroForm"))
        {
            return [];
        }

        if (doc.AcroForm is null || doc.AcroForm.Fields.Count == 0)
        {
            return [];
        }

        var results = new List<PdfFormFieldInfo>();
        CollectFormFields(doc.AcroForm.Fields, results);
        return results;
    }

    public Task<PdfOperationResult> FillFormFieldsAsync(
        string inputPdf,
        string outputPdf,
        IReadOnlyDictionary<string, string> fieldValues,
        bool flatten = false,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                if (!File.Exists(inputPdf))
                {
                    return Fail(sw, $"No se encontró el archivo PDF: {inputPdf}");
                }

                var originalBytes = new FileInfo(inputPdf).Length;
                using var doc = PdfReader.Open(inputPdf, PdfDocumentOpenMode.Modify);
                if (!doc.Internals.Catalog.Elements.ContainsKey("/AcroForm") || doc.AcroForm is null)
                {
                    return Fail(sw, "Este PDF no contiene campos de formulario interactivos (AcroForm).");
                }

                // Ensure PDF viewers regenerate field appearances
                doc.AcroForm.Elements.SetBoolean("/NeedAppearances", true);

                var updatedCount = 0;
                var flattenedStamps = new List<(int PageIndex, PdfRectangle Rect, string Text, bool IsCheckMark)>();

                ApplyFieldValues(doc, doc.AcroForm.Fields, fieldValues, ref updatedCount, flattenedStamps, ct);

                if (flatten)
                {
                    var font = new XFont("Arial", 10, XFontStyleEx.Regular);
                    var brush = XBrushes.Black;
                    var checkPen = new XPen(XColors.Black, 1.5);

                    foreach (var group in flattenedStamps.GroupBy(s => s.PageIndex))
                    {
                        if (group.Key < 0 || group.Key >= doc.PageCount) continue;
                        var page = doc.Pages[group.Key];
                        using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
                        var pageHeight = page.Height.Point;

                        foreach (var stamp in group)
                        {
                            var x = stamp.Rect.X1 + 2;
                            var y = pageHeight - stamp.Rect.Y2;
                            var width = Math.Max(10, stamp.Rect.Width - 4);
                            var height = Math.Max(12, stamp.Rect.Height);

                            if (stamp.IsCheckMark)
                            {
                                // Draw crisp vector checkmark (avoids missing U+2713 glyph tofu in standard Arial)
                                var size = Math.Min(width, height);
                                var cx = x + (width - size) / 2.0;
                                var cy = y + (height - size) / 2.0;
                                gfx.DrawLines(checkPen,
                                [
                                    new XPoint(cx + size * 0.18, cy + size * 0.55),
                                    new XPoint(cx + size * 0.42, cy + size * 0.80),
                                    new XPoint(cx + size * 0.85, cy + size * 0.22)
                                ]);
                            }
                            else if (!string.IsNullOrEmpty(stamp.Text))
                            {
                                gfx.DrawString(stamp.Text, font, brush, new XRect(x, y, width, height), XStringFormats.CenterLeft);
                            }
                        }
                    }

                    // Remove interactive widget annotations and AcroForm dictionary
                    for (var i = 0; i < doc.PageCount; i++)
                    {
                        var page = doc.Pages[i];
                        var annots = page.Elements.GetArray("/Annots");
                        if (annots is null) continue;
                        for (var a = annots.Elements.Count - 1; a >= 0; a--)
                        {
                            var item = annots.Elements.GetDictionary(a);
                            if (item is not null && string.Equals(item.Elements.GetName("/Subtype"), "/Widget", StringComparison.OrdinalIgnoreCase))
                            {
                                annots.Elements.RemoveAt(a);
                            }
                        }
                    }

                    doc.Internals.Catalog.Elements.Remove("/AcroForm");
                }

                EnsureParentDirectory(outputPdf);
                doc.Save(outputPdf);
                sw.Stop();

                var resultBytes = new FileInfo(outputPdf).Length;
                return new PdfOperationResult(
                    true,
                    [outputPdf],
                    flatten
                        ? $"Formulario rellenado ({updatedCount} campo(s)) y aplanado permanentemente."
                        : $"Formulario actualizado ({updatedCount} campo(s) editables).",
                    $"PDFsharp (nativo): AcroForm Fill (campos={updatedCount}, flatten={flatten})",
                    $"Entrada: {inputPdf}\nSalida: {outputPdf}",
                    sw.Elapsed,
                    originalBytes,
                    resultBytes);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Fail(sw, $"Error al rellenar formulario PDF: {ex.Message}");
            }
        }, ct);
    }

    public Task<PdfOperationResult> ApplyEditorAnnotationsAsync(
        string inputPdf,
        string outputPdf,
        IReadOnlyList<PdfEditorAnnotation> annotations,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                if (!File.Exists(inputPdf))
                {
                    return Fail(sw, $"No se encontró el archivo PDF: {inputPdf}");
                }

                if (annotations.Count == 0)
                {
                    return Fail(sw, "Añade al menos una anotación antes de guardar.");
                }

                var originalBytes = new FileInfo(inputPdf).Length;
                using var doc = PdfReader.Open(inputPdf, PdfDocumentOpenMode.Modify);

                foreach (var group in annotations.GroupBy(a => a.PageNumber))
                {
                    ct.ThrowIfCancellationRequested();
                    if (group.Key < 1 || group.Key > doc.PageCount)
                    {
                        return Fail(sw, $"La anotación apunta a la página {group.Key}, fuera de rango (1-{doc.PageCount}).");
                    }

                    var page = doc.Pages[group.Key - 1];
                    var pw = page.Width.Point;
                    var ph = page.Height.Point;

                    using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);

                    foreach (var ann in group)
                    {
                        var x = Math.Clamp(ann.XPercent, 0, 100) / 100.0 * pw;
                        var y = Math.Clamp(ann.YPercent, 0, 100) / 100.0 * ph;
                        var w = Math.Clamp(ann.WidthPercent, 1, 100) / 100.0 * pw;
                        var h = Math.Clamp(ann.HeightPercent, 1, 100) / 100.0 * ph;
                        var color = ParseXColor(ann.ColorHex, ann.Opacity, XColors.DarkOrange);

                        switch (ann.Kind)
                        {
                            case PdfEditorAnnotationKind.Text:
                                if (!string.IsNullOrWhiteSpace(ann.Text))
                                {
                                    var font = new XFont("Arial", Math.Clamp(ann.FontSize, 6, 96), XFontStyleEx.Regular);
                                    gfx.DrawString(ann.Text, font, new XSolidBrush(color), new XRect(x, y, w, h), XStringFormats.TopLeft);
                                }
                                break;

                            case PdfEditorAnnotationKind.Image:
                                if (!string.IsNullOrWhiteSpace(ann.ImagePath) && File.Exists(ann.ImagePath))
                                {
                                    var imgBytes = RenderImageWithOpacityPng(ann.ImagePath, Math.Clamp(ann.Opacity, 0.05, 1.0));
                                    using var ms = new MemoryStream(imgBytes);
                                    using var xImg = XImage.FromStream(ms);
                                    gfx.DrawImage(xImg, x, y, w, h);
                                }
                                break;

                            case PdfEditorAnnotationKind.Rectangle:
                                var pen = new XPen(color, Math.Clamp(ann.StrokeWidth, 0.5, 20));
                                gfx.DrawRectangle(pen, x, y, w, h);
                                break;

                            case PdfEditorAnnotationKind.Highlight:
                                var hlColor = ParseXColor(ann.ColorHex, Math.Clamp(ann.Opacity, 0.1, 0.55), XColors.Yellow);
                                gfx.DrawRectangle(new XSolidBrush(hlColor), x, y, w, h);
                                break;

                            case PdfEditorAnnotationKind.Line:
                                var linePen = new XPen(color, Math.Clamp(ann.StrokeWidth, 0.5, 20));
                                gfx.DrawLine(linePen, x, y, x + w, y + h);
                                break;
                        }
                    }
                }

                EnsureParentDirectory(outputPdf);
                doc.Save(outputPdf);
                sw.Stop();

                var resultBytes = new FileInfo(outputPdf).Length;
                return new PdfOperationResult(
                    true,
                    [outputPdf],
                    $"Aplicadas {annotations.Count} anotación(es) al PDF.",
                    $"PDFsharp (nativo): Editor ({annotations.Count} anotaciones)",
                    $"Entrada: {inputPdf}\nSalida: {outputPdf}",
                    sw.Elapsed,
                    originalBytes,
                    resultBytes);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Fail(sw, $"Error al aplicar anotaciones: {ex.Message}");
            }
        }, ct);
    }

    private static void CollectFormFields(PdfAcroField.PdfAcroFieldCollection fields, List<PdfFormFieldInfo> output)
    {
        for (var i = 0; i < fields.Count; i++)
        {
            var field = fields[i];
            if (field is null) continue;

            if (field.HasKids && field is not PdfRadioButtonField)
            {
                CollectFormFields(field.Fields, output);
                continue;
            }

            var name = field.Name;
            if (string.IsNullOrWhiteSpace(name)) continue;

            var isReadOnly = field.ReadOnly;
            switch (field)
            {
                case PdfTextField tf:
                    output.Add(new PdfFormFieldInfo(name, "Texto", tf.Text ?? string.Empty, false, [], isReadOnly));
                    break;
                case PdfCheckBoxField cb:
                    output.Add(new PdfFormFieldInfo(name, "Casilla", cb.Checked ? "Sí" : "No", cb.Checked, [], isReadOnly));
                    break;
                case PdfComboBoxField combo:
                    output.Add(new PdfFormFieldInfo(name, "Desplegable", combo.Value?.ToString()?.Trim('(', ')') ?? string.Empty, false, ExtractChoiceOptions(combo), isReadOnly));
                    break;
                case PdfListBoxField list:
                    output.Add(new PdfFormFieldInfo(name, "Lista", list.Value?.ToString()?.Trim('(', ')') ?? string.Empty, false, ExtractChoiceOptions(list), isReadOnly));
                    break;
                case PdfRadioButtonField radio:
                    output.Add(new PdfFormFieldInfo(name, "Opción", radio.Value?.ToString()?.Trim('/') ?? string.Empty, false, [], isReadOnly));
                    break;
                default:
                    output.Add(new PdfFormFieldInfo(name, "Campo", field.Value?.ToString()?.Trim('(', ')') ?? string.Empty, false, [], isReadOnly));
                    break;
            }
        }
    }

    private static IReadOnlyList<string> ExtractChoiceOptions(PdfAcroField field)
    {
        var opts = new List<string>();
        var arr = field.Elements.GetArray("/Opt");
        if (arr is null) return opts;

        for (var i = 0; i < arr.Elements.Count; i++)
        {
            var item = arr.Elements[i];
            if (item is PdfString ps)
            {
                opts.Add(ps.Value);
            }
            else if (item is PdfArray pair && pair.Elements.Count > 0)
            {
                opts.Add(pair.Elements[pair.Elements.Count - 1].ToString()?.Trim('(', ')') ?? string.Empty);
            }
        }

        return opts;
    }

    private static void ApplyFieldValues(
        PdfDocument doc,
        PdfAcroField.PdfAcroFieldCollection fields,
        IReadOnlyDictionary<string, string> values,
        ref int updatedCount,
        List<(int PageIndex, PdfRectangle Rect, string Text, bool IsCheckMark)> flattenedStamps,
        CancellationToken ct)
    {
        for (var i = 0; i < fields.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var field = fields[i];
            if (field is null) continue;

            if (field.HasKids && field is not PdfRadioButtonField)
            {
                ApplyFieldValues(doc, field.Fields, values, ref updatedCount, flattenedStamps, ct);
                continue;
            }

            if (string.IsNullOrWhiteSpace(field.Name) || !values.TryGetValue(field.Name, out var newValue))
            {
                continue;
            }

            var displayForFlatten = newValue;
            var isCheckMark = false;
            switch (field)
            {
                case PdfTextField tf:
                    tf.Text = newValue;
                    updatedCount++;
                    break;
                case PdfCheckBoxField cb:
                    var isChecked = newValue.Equals("true", StringComparison.OrdinalIgnoreCase)
                                    || newValue.Equals("sí", StringComparison.OrdinalIgnoreCase)
                                    || newValue.Equals("si", StringComparison.OrdinalIgnoreCase)
                                    || newValue.Equals("1", StringComparison.Ordinal);
                    var onState = cb.Elements.GetDictionary("/AP")?.Elements.GetDictionary("/N")?.Elements.Keys
                        .FirstOrDefault(k => !string.Equals(k, "/Off", StringComparison.OrdinalIgnoreCase))
                        ?? "/Yes";
                    var stateName = isChecked ? new PdfName(onState) : new PdfName("/Off");
                    cb.Elements["/V"] = stateName;
                    cb.Elements["/AS"] = stateName;
                    displayForFlatten = string.Empty;
                    isCheckMark = isChecked;
                    updatedCount++;
                    break;
                case PdfComboBoxField combo:
                    combo.Value = new PdfString(newValue);
                    updatedCount++;
                    break;
                case PdfListBoxField list:
                    list.Value = new PdfString(newValue);
                    updatedCount++;
                    break;
                case PdfRadioButtonField radio:
                    radio.Value = new PdfName(newValue.StartsWith('/') ? newValue : "/" + newValue);
                    updatedCount++;
                    break;
                default:
                    field.Value = new PdfString(newValue);
                    updatedCount++;
                    break;
            }

            var rect = field.Elements.GetRectangle("/Rect");
            if (!rect.IsZero)
            {
                var pageIndex = FindFieldPageIndex(doc, field);
                flattenedStamps.Add((pageIndex, rect, displayForFlatten, isCheckMark));
            }
        }
    }

    private static int FindFieldPageIndex(PdfDocument doc, PdfAcroField field)
    {
        var pageRef = field.Elements.GetReference("/P");
        if (pageRef is not null)
        {
            for (var p = 0; p < doc.PageCount; p++)
            {
                if (ReferenceEquals(doc.Pages[p], pageRef.Value))
                {
                    return p;
                }
            }
        }

        // Fallback: search /Annots arrays on each page
        for (var p = 0; p < doc.PageCount; p++)
        {
            var annots = doc.Pages[p].Elements.GetArray("/Annots");
            if (annots is null) continue;
            for (var a = 0; a < annots.Elements.Count; a++)
            {
                if (ReferenceEquals(annots.Elements.GetDictionary(a), field))
                {
                    return p;
                }
            }
        }

        return 0;
    }

    private static IReadOnlyList<(double X, double Y)> GetWatermarkCenters(
        double pageW,
        double pageH,
        PdfWatermarkPosition position,
        double itemW,
        double itemH)
    {
        var padX = Math.Max(36, itemW * 0.6);
        var padY = Math.Max(36, itemH * 0.8);
        return position switch
        {
            PdfWatermarkPosition.TopLeft => [(padX, padY)],
            PdfWatermarkPosition.TopRight => [(pageW - padX, padY)],
            PdfWatermarkPosition.BottomLeft => [(padX, pageH - padY)],
            PdfWatermarkPosition.BottomRight => [(pageW - padX, pageH - padY)],
            PdfWatermarkPosition.Tile => BuildTileCenters(pageW, pageH),
            _ => [(pageW / 2.0, pageH / 2.0)]
        };
    }

    private static IReadOnlyList<(double X, double Y)> BuildTileCenters(double pageW, double pageH)
    {
        var list = new List<(double, double)>(9);
        for (var r = 1; r <= 3; r++)
        {
            for (var c = 1; c <= 3; c++)
            {
                list.Add((pageW * c / 4.0, pageH * r / 4.0));
            }
        }

        return list;
    }

    private static byte[] RenderImageWithOpacityPng(string imagePath, double opacity)
    {
        using var original = SKBitmap.Decode(imagePath)
            ?? throw new InvalidOperationException($"No se pudo decodificar la imagen: {imagePath}");

        var info = new SKImageInfo(original.Width, original.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        var alpha = (byte)Math.Clamp((int)Math.Round(opacity * 255), 1, 255);
        using var paint = new SKPaint
        {
            Color = SKColors.White.WithAlpha(alpha),
            IsAntialias = true
        };
        canvas.DrawBitmap(original, 0, 0, paint);

        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 95);
        return data.ToArray();
    }

    private static IReadOnlyList<int> ResolveTargetPages(string? pageRangeSpec, int totalPages)
    {
        if (string.IsNullOrWhiteSpace(pageRangeSpec))
        {
            return Enumerable.Range(1, totalPages).ToList();
        }

        return PdfPageRangeParser.ParseDistinctPages(pageRangeSpec, totalPages);
    }

    private static XColor ParseXColor(string hex, double opacity, XColor fallback)
    {
        var alpha = (byte)Math.Clamp((int)Math.Round(opacity * 255), 5, 255);
        if (string.IsNullOrWhiteSpace(hex))
        {
            return XColor.FromArgb(alpha, fallback.R, fallback.G, fallback.B);
        }

        var clean = hex.Trim().TrimStart('#');
        if (clean.Length == 6 &&
            byte.TryParse(clean[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) &&
            byte.TryParse(clean[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) &&
            byte.TryParse(clean[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
        {
            return XColor.FromArgb(alpha, r, g, b);
        }

        return XColor.FromArgb(alpha, fallback.R, fallback.G, fallback.B);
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
        return new PdfOperationResult(false, [], message, "PDFsharp (nativo)", message, sw.Elapsed);
    }
}
