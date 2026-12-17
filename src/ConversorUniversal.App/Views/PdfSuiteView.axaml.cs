using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using ConversorUniversal.App.ViewModels;
using SkiaSharp;

namespace ConversorUniversal.App.Views;

public partial class PdfSuiteView : UserControl
{
    private PdfPageThumbnailViewModel? _draggedPage;
    private bool _isDrawingSignature;
    private readonly List<List<Point>> _signatureStrokes = [];
    private Polyline? _activePolyline;

    public PdfSuiteView()
    {
        InitializeComponent();
    }

    private PdfSuiteViewModel? Vm => DataContext as PdfSuiteViewModel;

    private void OnPageCardLoaded(object? sender, RoutedEventArgs e)
    {
        if (sender is Control ctrl)
        {
            ctrl.RemoveHandler(DragDrop.DragOverEvent, OnPageCardDragOver);
            ctrl.RemoveHandler(DragDrop.DropEvent, OnPageCardDrop);
            ctrl.AddHandler(DragDrop.DragOverEvent, OnPageCardDragOver);
            ctrl.AddHandler(DragDrop.DropEvent, OnPageCardDrop);
        }
    }

    private async void OnPageCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (sender is Control ctrl && ctrl.DataContext is PdfPageThumbnailViewModel pageVm)
        {
            _draggedPage = pageVm;
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateText(pageVm.OriginalPageNumber.ToString()));
            await DragDrop.DoDragDropAsync(e, transfer, DragDropEffects.Move);
        }
    }

    private void OnPageCardDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = _draggedPage is not null ? DragDropEffects.Move : DragDropEffects.None;
    }

    private void OnPageCardDrop(object? sender, DragEventArgs e)
    {
        if (Vm is null || _draggedPage is null) return;
        if (sender is Control ctrl && ctrl.DataContext is PdfPageThumbnailViewModel targetVm)
        {
            Vm.ReorderOrganizePage(_draggedPage, targetVm);
        }

        _draggedPage = null;
    }

    private async void OnPickMergePdfsClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar PDFs para unir", allowMultiple: true, ["*.pdf"]);
        if (paths.Count > 0) Vm.AddMergeFiles(paths);
    }

    private async void OnPickSplitPdfClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar PDF", allowMultiple: false, ["*.pdf"]);
        if (paths.Count > 0) Vm.SetSplitPdf(paths[0]);
    }

    private async void OnPickOrganizePdfClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar PDF para organizar", allowMultiple: false, ["*.pdf"]);
        if (paths.Count > 0) await Vm.LoadOrganizePdfAsync(paths[0]);
    }

    private async void OnPickScanImagesClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar fotos o escaneos", allowMultiple: true, ["*.jpg", "*.jpeg", "*.png", "*.webp", "*.tiff", "*.bmp", "*.heic"]);
        if (paths.Count > 0) Vm.AddScanImages(paths);
    }

    private async void OnPickCompressPdfClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar PDF a comprimir", allowMultiple: false, ["*.pdf"]);
        if (paths.Count > 0) Vm.CompressPdfPath = paths[0];
    }

    private async void OnPickRepairPdfClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar PDF a reparar", allowMultiple: false, ["*.pdf"]);
        if (paths.Count > 0) Vm.RepairPdfPath = paths[0];
    }

    private async void OnPickOcrPdfClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar PDF para OCR", allowMultiple: false, ["*.pdf"]);
        if (paths.Count > 0) Vm.OcrPdfPath = paths[0];
    }

    private async void OnPickToPdfImagesClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar imágenes", allowMultiple: true, ["*.jpg", "*.jpeg", "*.png", "*.webp", "*.tiff", "*.tif", "*.heic", "*.heif", "*.bmp"]);
        if (paths.Count > 0) Vm.AddToPdfImages(paths);
    }

    private async void OnPickToPdfDocClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar Office o HTML", allowMultiple: false, ["*.docx", "*.doc", "*.rtf", "*.odt", "*.xlsx", "*.xls", "*.ods", "*.pptx", "*.ppt", "*.odp", "*.html", "*.htm"]);
        if (paths.Count > 0) Vm.ToPdfDocPath = paths[0];
    }

    private async void OnPickToPdfHtmlFolderClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Seleccionar carpeta con index.html",
            AllowMultiple = false
        });
        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path)) Vm.ToPdfDocPath = path;
    }

    private async void OnPickFromPdfImagesClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar PDF", allowMultiple: false, ["*.pdf"]);
        if (paths.Count > 0) Vm.FromPdfImagesPath = paths[0];
    }

    private async void OnPickFromPdfOfficeClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar PDF", allowMultiple: false, ["*.pdf"]);
        if (paths.Count > 0) Vm.FromPdfOfficePath = paths[0];
    }

    private async void OnPickFromPdfArchiveClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar PDF", allowMultiple: false, ["*.pdf"]);
        if (paths.Count > 0) Vm.FromPdfArchivePath = paths[0];
    }

    // --- FASE 5 PICKERS & LIENZO DE FIRMA ---
    private async void OnPickEditToolsPdfClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar PDF", allowMultiple: false, ["*.pdf"]);
        if (paths.Count > 0) Vm.EditToolsPdfPath = paths[0];
    }

    private async void OnPickWatermarkImageClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar imagen para marca de agua", allowMultiple: false, ["*.png", "*.jpg", "*.jpeg"]);
        if (paths.Count > 0) Vm.WmImagePath = paths[0];
    }

    private async void OnPickFormsEditorPdfClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar PDF", allowMultiple: false, ["*.pdf"]);
        if (paths.Count > 0) Vm.LoadFormsFromPdf(paths[0]);
    }

    private async void OnPickEditorImageClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar imagen / sello", allowMultiple: false, ["*.png", "*.jpg", "*.jpeg"]);
        if (paths.Count > 0) Vm.EditorImagePath = paths[0];
    }

    private async void OnPickProtectPdfClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar PDF a proteger", allowMultiple: false, ["*.pdf"]);
        if (paths.Count > 0) Vm.ProtectPdfPath = paths[0];
    }

    private async void OnPickUnlockPdfClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar PDF a desbloquear", allowMultiple: false, ["*.pdf"]);
        if (paths.Count > 0) Vm.UnlockPdfPath = paths[0];
    }

    private async void OnPickSignPdfClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar PDF a firmar", allowMultiple: false, ["*.pdf"]);
        if (paths.Count > 0) Vm.SignPdfPath = paths[0];
    }

    private async void OnPickSignatureImageClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar imagen de firma (PNG)", allowMultiple: false, ["*.png", "*.jpg", "*.jpeg"]);
        if (paths.Count > 0) Vm.SignImagePath = paths[0];
    }

    private async void OnPickSignCertClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar certificado (.p12 / .pfx)", allowMultiple: false, ["*.p12", "*.pfx"]);
        if (paths.Count > 0) Vm.SignCertPfxPath = paths[0];
    }

    private async void OnPickRedactPdfClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar PDF a censurar", allowMultiple: false, ["*.pdf"]);
        if (paths.Count > 0) Vm.RedactPdfPath = paths[0];
    }

    private async void OnPickComparePdfAClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar PDF A", allowMultiple: false, ["*.pdf"]);
        if (paths.Count > 0) Vm.ComparePdfAPath = paths[0];
    }

    private async void OnPickComparePdfBClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var paths = await PickFilesAsync("Seleccionar PDF B", allowMultiple: false, ["*.pdf"]);
        if (paths.Count > 0) Vm.ComparePdfBPath = paths[0];
    }

    private void OnSignatureCanvasPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Canvas canvas) return;
        if (!e.GetCurrentPoint(canvas).Properties.IsLeftButtonPressed) return;

        var pt = e.GetPosition(canvas);
        _isDrawingSignature = true;
        var stroke = new List<Point> { pt };
        _signatureStrokes.Add(stroke);

        IBrush strokeBrush = Brushes.Orange;
        if (Application.Current is not null &&
            Application.Current.TryFindResource("BrushTextPrimary", out var res) &&
            res is IBrush b)
        {
            strokeBrush = b;
        }

        _activePolyline = new Polyline
        {
            Stroke = strokeBrush,
            StrokeThickness = 2.5,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Points = [pt]
        };
        canvas.Children.Add(_activePolyline);
    }

    private void OnSignatureCanvasPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDrawingSignature || _activePolyline is null || sender is not Canvas canvas) return;
        var pt = e.GetPosition(canvas);
        _signatureStrokes[^1].Add(pt);
        _activePolyline.Points.Add(pt);
    }

    private void OnSignatureCanvasPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _isDrawingSignature = false;
        _activePolyline = null;
    }

    private void OnClearDrawnSignatureClick(object? sender, RoutedEventArgs e)
    {
        _signatureStrokes.Clear();
        SignatureDrawCanvas.Children.Clear();
    }

    private void OnSaveDrawnSignatureClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        if (_signatureStrokes.Count == 0)
        {
            Vm.StatusMessage = "Dibuja primero tu firma en el recuadro superior.";
            return;
        }

        var w = Math.Max(320, (int)Math.Ceiling(SignatureDrawCanvas.Bounds.Width * 2));
        var h = Math.Max(120, (int)Math.Ceiling(SignatureDrawCanvas.Bounds.Height * 2));
        var scaleX = w / Math.Max(1.0, SignatureDrawCanvas.Bounds.Width);
        var scaleY = h / Math.Max(1.0, SignatureDrawCanvas.Bounds.Height);

        var info = new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var skCanvas = surface.Canvas;
        skCanvas.Clear(SKColors.Transparent);

        using var paint = new SKPaint
        {
            Color = new SKColor(20, 28, 48, 255), // Tinta azul oscuro estándar sobre papel PDF blanco
            StrokeWidth = 4.5f,
            Style = SKPaintStyle.Stroke,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            IsAntialias = true
        };

        foreach (var stroke in _signatureStrokes)
        {
            if (stroke.Count < 2) continue;
            using var path = new SKPath();
            path.MoveTo((float)(stroke[0].X * scaleX), (float)(stroke[0].Y * scaleY));
            for (var i = 1; i < stroke.Count; i++)
            {
                path.LineTo((float)(stroke[i].X * scaleX), (float)(stroke[i].Y * scaleY));
            }

            skCanvas.DrawPath(path, paint);
        }

        var outPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"recast-sig-{Guid.NewGuid():N}.png");
        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 95);
        using (var fs = File.Create(outPath))
        {
            data.SaveTo(fs);
        }

        Vm.RegisterTempSignatureFile(outPath);
        Vm.SignImagePath = outPath;
        Vm.StatusMessage = "Firma dibujada guardada y lista para estampar en el PDF.";
    }

    private async Task<List<string>> PickFilesAsync(string title, bool allowMultiple, IReadOnlyList<string> patterns)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return [];

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = allowMultiple,
            FileTypeFilter =
            [
                new FilePickerFileType(title) { Patterns = patterns }
            ]
        });

        return files
            .Select(f => f.TryGetLocalPath())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Cast<string>()
            .ToList();
    }
}
