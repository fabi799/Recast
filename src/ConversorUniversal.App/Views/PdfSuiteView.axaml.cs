using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ConversorUniversal.App.ViewModels;

namespace ConversorUniversal.App.Views;

public partial class PdfSuiteView : UserControl
{
    private PdfPageThumbnailViewModel? _draggedPage;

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
