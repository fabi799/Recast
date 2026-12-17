using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Pdf;
using ConversorUniversal.Core.Pdf.FromPdf;
using ConversorUniversal.Core.Pdf.ToPdf;

namespace ConversorUniversal.App.ViewModels;

public sealed partial class PdfPageThumbnailViewModel : ViewModelBase, IDisposable
{
    public int OriginalPageNumber { get; }
    public double WidthPoints { get; }
    public double HeightPoints { get; }
    public string DimensionsLabel => $"{Math.Round(WidthPoints)}×{Math.Round(HeightPoints)} pt";

    [ObservableProperty]
    private int _rotationDegrees;

    [ObservableProperty]
    private bool _isDeleted;

    [ObservableProperty]
    private Bitmap? _thumbnail;

    public bool HasThumbnail => Thumbnail is not null;
    public double CardOpacity => IsDeleted ? 0.38 : 1.0;
    public string RotationLabel => RotationDegrees == 0 ? string.Empty : $"{RotationDegrees}°";
    public string DeleteButtonText => IsDeleted ? "Restaurar" : "Borrar";

    public PdfPageThumbnailViewModel(PdfPageDescriptor descriptor)
    {
        OriginalPageNumber = descriptor.OriginalPageNumber;
        WidthPoints = descriptor.WidthPoints;
        HeightPoints = descriptor.HeightPoints;
        _rotationDegrees = descriptor.RotationDegrees;
        _isDeleted = descriptor.IsDeleted;

        if (!string.IsNullOrWhiteSpace(descriptor.ThumbnailPngPath) && File.Exists(descriptor.ThumbnailPngPath))
        {
            try
            {
                using var fs = File.OpenRead(descriptor.ThumbnailPngPath);
                _thumbnail = new Bitmap(fs);
            }
            catch
            {
                // Fallback gracefully to vector page card.
            }
        }
    }

    partial void OnRotationDegreesChanged(int value) => OnPropertyChanged(nameof(RotationLabel));
    partial void OnIsDeletedChanged(bool value)
    {
        OnPropertyChanged(nameof(CardOpacity));
        OnPropertyChanged(nameof(DeleteButtonText));
    }

    public PdfPageDescriptor ToDescriptor() =>
        new(OriginalPageNumber, WidthPoints, HeightPoints, RotationDegrees, null, IsDeleted);

    public void Dispose()
    {
        Thumbnail?.Dispose();
        Thumbnail = null;
    }
}

public sealed partial class PdfFileEntryViewModel : ViewModelBase
{
    public string FullPath { get; }
    public string FileName { get; }
    public string DetailLabel { get; }

    public PdfFileEntryViewModel(string fullPath, string detailLabel)
    {
        FullPath = fullPath;
        FileName = Path.GetFileName(fullPath);
        DetailLabel = detailLabel;
    }
}

public sealed partial class PdfSuiteViewModel : ViewModelBase, IDisposable
{
    private readonly PdfOrganizeService _organizeService;
    private readonly PdfOptimizeService _optimizeService;
    private readonly PdfConvertToService _convertToService;
    private readonly PdfConvertFromService _convertFromService;
    private readonly EngineDiscoveryService _discovery;
    private readonly Func<OutputRoutingOptions> _getRouting;
    private readonly Func<string?> _getBatchFolder;
    private readonly Action<string> _appendLog;
    private readonly Action<string> _openFileLocation;
    private readonly List<PdfToolItemViewModel> _allPdfTools = [];
    private string? _lastThumbCacheDir;

    public ObservableCollection<PdfCategoryFilterViewModel> PdfCategories { get; } = [];
    public ObservableCollection<PdfToolItemViewModel> FilteredPdfTools { get; } = [];

    [ObservableProperty]
    private string? _activeToolId;

    public bool IsCatalogVisible => string.IsNullOrWhiteSpace(ActiveToolId);
    public bool IsMergeVisible => ActiveToolId == "merge";
    public bool IsSplitVisible => ActiveToolId == "split";
    public bool IsOrganizeVisible => ActiveToolId == "organize";
    public bool IsScanVisible => ActiveToolId == "scan";
    public bool IsCompressVisible => ActiveToolId == "compress";
    public bool IsRepairVisible => ActiveToolId == "repair";
    public bool IsOcrVisible => ActiveToolId == "ocr";
    public bool IsToPdfImagesVisible => ActiveToolId == "to_pdf_images";
    public bool IsToPdfDocsVisible => ActiveToolId == "to_pdf_docs";
    public bool IsFromPdfImagesVisible => ActiveToolId == "from_pdf_images";
    public bool IsFromPdfOfficeVisible => ActiveToolId == "from_pdf_office";
    public bool IsFromPdfArchiveMdVisible => ActiveToolId == "from_pdf_archive_md";

    [ObservableProperty]
    private string _activeToolTitle = "Suite PDF";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private string? _lastOutputPath;

    public bool HasLastOutput => !string.IsNullOrWhiteSpace(LastOutputPath);

    // --- FASE 3: ORGANIZAR Y OPTIMIZAR ---
    public ObservableCollection<PdfFileEntryViewModel> MergeFiles { get; } = [];

    [ObservableProperty] private string _splitPdfPath = string.Empty;
    [ObservableProperty] private int _splitPageCount;
    [ObservableProperty] private int _splitModeIndex;
    [ObservableProperty] private string _splitRangeText = "1-2";
    [ObservableProperty] private int _splitChunkSize = 2;

    [ObservableProperty] private string _organizePdfPath = string.Empty;
    public ObservableCollection<PdfPageThumbnailViewModel> OrganizePages { get; } = [];

    public ObservableCollection<PdfFileEntryViewModel> ScanImages { get; } = [];
    [ObservableProperty] private bool _scanDeskew = true;
    [ObservableProperty] private bool _scanAutoCrop = true;
    [ObservableProperty] private bool _scanEnhanceContrast = true;

    [ObservableProperty] private string _compressPdfPath = string.Empty;
    [ObservableProperty] private int _compressionLevelIndex = 1;

    [ObservableProperty] private string _repairPdfPath = string.Empty;

    [ObservableProperty] private string _ocrPdfPath = string.Empty;
    [ObservableProperty] private string _ocrLanguage = "spa";
    [ObservableProperty] private int _ocrDpiIndex = 1;

    public IReadOnlyList<string> OcrLanguageOptions { get; } =
    [
        "spa", "eng", "spa+eng", "fra", "deu", "por", "ita"
    ];

    // --- FASE 4: CONVERTIR A PDF ---
    public ObservableCollection<PdfFileEntryViewModel> ToPdfImages { get; } = [];
    [ObservableProperty] private int _toPdfPageSizeIndex = 1; // 0=Fit, 1=A4, 2=Letter
    [ObservableProperty] private int _toPdfOrientationIndex = 0; // 0=Auto, 1=Portrait, 2=Landscape
    [ObservableProperty] private int _toPdfMarginIndex = 1; // 0=None, 1=Small, 2=Large

    [ObservableProperty] private string _toPdfDocPath = string.Empty;

    // --- FASE 4: CONVERTIR DESDE PDF ---
    [ObservableProperty] private string _fromPdfImagesPath = string.Empty;
    [ObservableProperty] private int _fromPdfImageModeIndex = 0; // 0=RenderPages, 1=ExtractEmbedded
    [ObservableProperty] private int _fromPdfImageFormatIndex = 0; // 0=PNG, 1=JPG
    [ObservableProperty] private int _fromPdfImageDpiIndex = 1; // 0=150, 1=300, 2=600
    [ObservableProperty] private int _fromPdfJpegQuality = 90;
    [ObservableProperty] private bool _fromPdfPreserveEmbeddedOriginal = false;

    [ObservableProperty] private string _fromPdfOfficePath = string.Empty;
    [ObservableProperty] private int _fromPdfOfficeTargetIndex = 0; // 0=DOCX, 1=PPTX, 2=XLSX
    [ObservableProperty] private bool _fromPdfExcelCombineSheets = false;

    [ObservableProperty] private string _fromPdfArchivePath = string.Empty;
    [ObservableProperty] private int _fromPdfArchiveTargetIndex = 0; // 0=Markdown (.md), 1=PDF/A-2b

    public PdfSuiteViewModel(
        EngineDiscoveryService discovery,
        OutputPathResolver outputResolver,
        Func<OutputRoutingOptions> getRouting,
        Func<string?> getBatchFolder,
        Action<string> appendLog,
        Action<string> openFileLocation)
    {
        _discovery = discovery;
        _organizeService = new PdfOrganizeService(outputResolver);
        _optimizeService = new PdfOptimizeService(discovery, outputResolver);
        _convertToService = new PdfConvertToService(discovery, outputResolver);
        _convertFromService = new PdfConvertFromService(discovery, outputResolver);
        _getRouting = getRouting;
        _getBatchFolder = getBatchFolder;
        _appendLog = appendLog;
        _openFileLocation = openFileLocation;

        PopulateCatalog();
    }

    private void PopulateCatalog()
    {
        string[] cats = ["Todas", "Organizar", "Optimizar", "A PDF", "Desde PDF", "Editar", "Seguridad"];
        foreach (var cat in cats)
        {
            PdfCategories.Add(new PdfCategoryFilterViewModel(cat, cat == "Todas"));
        }

        _allPdfTools.Add(new PdfToolItemViewModel("Organizar", "Unir PDF", "Combina varios PDF en el orden que elijas (100 % nativo).", "native", "merge", "IconMerge"));
        _allPdfTools.Add(new PdfToolItemViewModel("Organizar", "Dividir, Extraer y Eliminar", "Rangos, cada N páginas, páginas sueltas o quitar páginas.", "native", "split", "IconMerge"));
        _allPdfTools.Add(new PdfToolItemViewModel("Organizar", "Organizador visual", "Cuadrícula de miniaturas drag & drop para reordenar, rotar o borrar.", "poppler", "organize", "IconPdf"));
        _allPdfTools.Add(new PdfToolItemViewModel("Organizar", "Escaneo / Fotos a PDF", "Recorte, enderezado y mejora de contraste a PDF.", "magick", "scan", "IconImage"));

        _allPdfTools.Add(new PdfToolItemViewModel("Optimizar", "Comprimir PDF", "3 niveles: extrema, equilibrada y alta calidad.", "ghostscript", "compress", "IconCompress"));
        _allPdfTools.Add(new PdfToolItemViewModel("Optimizar", "Reparar PDF", "Reconstruye tablas XREF y recupera archivos dañados.", "qpdf", "repair", "IconEngine"));
        _allPdfTools.Add(new PdfToolItemViewModel("Optimizar", "OCR PDF Local", "Convierte escaneos en PDF con texto buscable sin nube.", "tesseract", "ocr", "IconPdf"));

        _allPdfTools.Add(new PdfToolItemViewModel("A PDF", "Imágenes a PDF", "JPG, PNG, WEBP, TIFF, HEIC con tamaño de página, orientación y márgenes.", "native", "to_pdf_images", "IconImage"));
        _allPdfTools.Add(new PdfToolItemViewModel("A PDF", "Office y HTML a PDF", "Word, Excel, PowerPoint (LibreOffice) y HTML con Edge headless.", "native", "to_pdf_docs", "IconPdf"));

        _allPdfTools.Add(new PdfToolItemViewModel("Desde PDF", "PDF a JPG / PNG", "Renderizar páginas (150/300/600 DPI) o extraer imágenes incrustadas.", "poppler", "from_pdf_images", "IconImage"));
        _allPdfTools.Add(new PdfToolItemViewModel("Desde PDF", "PDF a Word / PPT / Excel", "DOCX/PPTX con filtros LibreOffice y tablas XLSX 100 % nativo.", "native", "from_pdf_office", "IconConvert"));
        _allPdfTools.Add(new PdfToolItemViewModel("Desde PDF", "PDF/A y Markdown", "Exportación limpia a Markdown (nativo) o archivado PDF/A-2b.", "native", "from_pdf_archive_md", "IconPdf"));

        _allPdfTools.Add(new PdfToolItemViewModel("Editar", "Rotar, Numerar y Marca de agua", "Rotación, numeración, marca de agua y recorte (Fase 5).", "qpdf", "upcoming", "IconEdit"));
        _allPdfTools.Add(new PdfToolItemViewModel("Editar", "Editor y Formularios", "Anotaciones, texto, formas y rellenado de campos (Fase 5).", "poppler", "upcoming", "IconEdit"));

        _allPdfTools.Add(new PdfToolItemViewModel("Seguridad", "Proteger y Desbloquear", "Cifrado AES-256 con permisos o quitar contraseña (Fase 5).", "qpdf", "upcoming", "IconShield"));
        _allPdfTools.Add(new PdfToolItemViewModel("Seguridad", "Firmar, Censurar y Comparar", "Firma visual/.p12, censura real permanente y diff (Fase 5).", "qpdf", "upcoming", "IconShield"));

        ApplyPdfFilter("Todas");
    }

    public void RefreshEngineReadiness(Func<string, bool> isInstalled)
    {
        foreach (var tool in _allPdfTools)
        {
            tool.IsEngineReady = tool.RequiredEngineId == "native" || isInstalled(tool.RequiredEngineId);
        }
    }

    partial void OnActiveToolIdChanged(string? value)
    {
        OnPropertyChanged(nameof(IsCatalogVisible));
        OnPropertyChanged(nameof(IsMergeVisible));
        OnPropertyChanged(nameof(IsSplitVisible));
        OnPropertyChanged(nameof(IsOrganizeVisible));
        OnPropertyChanged(nameof(IsScanVisible));
        OnPropertyChanged(nameof(IsCompressVisible));
        OnPropertyChanged(nameof(IsRepairVisible));
        OnPropertyChanged(nameof(IsOcrVisible));
        OnPropertyChanged(nameof(IsToPdfImagesVisible));
        OnPropertyChanged(nameof(IsToPdfDocsVisible));
        OnPropertyChanged(nameof(IsFromPdfImagesVisible));
        OnPropertyChanged(nameof(IsFromPdfOfficeVisible));
        OnPropertyChanged(nameof(IsFromPdfArchiveMdVisible));
    }

    partial void OnLastOutputPathChanged(string? value) => OnPropertyChanged(nameof(HasLastOutput));

    [RelayCommand]
    private void FilterPdfCategory(PdfCategoryFilterViewModel? selected)
    {
        if (selected is null) return;
        foreach (var c in PdfCategories) c.IsSelected = ReferenceEquals(c, selected);
        ApplyPdfFilter(selected.Name);
    }

    private void ApplyPdfFilter(string category)
    {
        FilteredPdfTools.Clear();
        var items = category == "Todas"
            ? _allPdfTools
            : _allPdfTools.Where(t => t.Category.Equals(category, StringComparison.OrdinalIgnoreCase));

        foreach (var item in items) FilteredPdfTools.Add(item);
    }

    [RelayCommand]
    private void OpenTool(PdfToolItemViewModel? tool)
    {
        if (tool is null) return;
        if (tool.TargetPhase == "upcoming")
        {
            StatusMessage = $"«{tool.Name}» estará disponible en la Fase 5.";
            return;
        }

        ActiveToolTitle = tool.Name;
        ActiveToolId = tool.TargetPhase;
        StatusMessage = string.Empty;
        LastOutputPath = null;
    }

    [RelayCommand]
    private void BackToCatalog()
    {
        ReleaseThumbnailsAndCleanupCache();
        ActiveToolId = null;
        ActiveToolTitle = "Suite PDF";
        StatusMessage = string.Empty;
    }

    [RelayCommand]
    private void OpenLastOutput()
    {
        if (!string.IsNullOrWhiteSpace(LastOutputPath)) _openFileLocation(LastOutputPath);
    }

    // --- FASE 3 COMMANDS ---
    public void AddMergeFiles(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (!File.Exists(path)) continue;
            var pages = SafePageCount(path);
            MergeFiles.Add(new PdfFileEntryViewModel(path, pages > 0 ? $"{pages} pág." : "PDF"));
        }
    }

    [RelayCommand] private void MoveMergeUp(PdfFileEntryViewModel? item) { if (item is not null) { var idx = MergeFiles.IndexOf(item); if (idx > 0) MergeFiles.Move(idx, idx - 1); } }
    [RelayCommand] private void MoveMergeDown(PdfFileEntryViewModel? item) { if (item is not null) { var idx = MergeFiles.IndexOf(item); if (idx >= 0 && idx < MergeFiles.Count - 1) MergeFiles.Move(idx, idx + 1); } }
    [RelayCommand] private void RemoveMergeFile(PdfFileEntryViewModel? item) { if (item is not null) MergeFiles.Remove(item); }

    [RelayCommand]
    private async Task ExecuteMergeAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try { ApplyResult(await _organizeService.MergeAsync(MergeFiles.Select(f => f.FullPath).ToList(), _getRouting(), _getBatchFolder())); }
        finally { IsBusy = false; }
    }

    public void SetSplitPdf(string path)
    {
        SplitPdfPath = path;
        SplitPageCount = SafePageCount(path);
        StatusMessage = SplitPageCount > 0 ? $"PDF cargado: {SplitPageCount} página(s)." : "No se pudo leer el número de páginas.";
    }

    [RelayCommand]
    private async Task ExecuteSplitAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(SplitPdfPath)) return;
        IsBusy = true;
        try
        {
            PdfOperationResult res = SplitModeIndex switch
            {
                0 => await _organizeService.SplitByRangesAsync(SplitPdfPath, SplitRangeText, _getRouting(), _getBatchFolder()),
                1 => await _organizeService.SplitEveryNPagesAsync(SplitPdfPath, Math.Max(1, SplitChunkSize), _getRouting(), _getBatchFolder()),
                2 => await _organizeService.SplitToSinglePagesAsync(SplitPdfPath, _getRouting(), _getBatchFolder()),
                3 => await _organizeService.ExtractPagesAsync(SplitPdfPath, SplitRangeText, _getRouting(), _getBatchFolder()),
                _ => await _organizeService.DeletePagesAsync(SplitPdfPath, SplitRangeText, _getRouting(), _getBatchFolder())
            };
            ApplyResult(res);
        }
        finally { IsBusy = false; }
    }

    public async Task LoadOrganizePdfAsync(string path)
    {
        if (IsBusy) return;
        IsBusy = true;
        OrganizePdfPath = path;
        ReleaseThumbnailsAndCleanupCache();
        StatusMessage = "Cargando páginas y miniaturas…";

        try
        {
            _lastThumbCacheDir = Path.Combine(Path.GetTempPath(), "recast_thumbs_" + Guid.NewGuid().ToString("N"));
            var poppler = await _discovery.ProbeEngineAsync(EngineCatalog.All.Single(e => e.Id == "poppler"));
            var descriptors = await _organizeService.LoadPageDescriptorsAsync(path, poppler.ResolvedPath, _lastThumbCacheDir);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                foreach (var desc in descriptors) OrganizePages.Add(new PdfPageThumbnailViewModel(desc));
                StatusMessage = poppler.IsInstalled
                    ? $"{OrganizePages.Count} páginas cargadas con miniaturas. Arrastra o usa las flechas."
                    : $"{OrganizePages.Count} páginas cargadas (instala Poppler en Motores para miniaturas gráficas).";
            });
        }
        catch (Exception ex) { StatusMessage = $"Error leyendo PDF: {ex.Message}"; }
        finally { IsBusy = false; }
    }

    public void ReorderOrganizePage(PdfPageThumbnailViewModel dragged, PdfPageThumbnailViewModel target)
    {
        var oldIdx = OrganizePages.IndexOf(dragged);
        var newIdx = OrganizePages.IndexOf(target);
        if (oldIdx >= 0 && newIdx >= 0 && oldIdx != newIdx) OrganizePages.Move(oldIdx, newIdx);
    }

    [RelayCommand] private void MovePageLeft(PdfPageThumbnailViewModel? p) { if (p is not null) { var i = OrganizePages.IndexOf(p); if (i > 0) OrganizePages.Move(i, i - 1); } }
    [RelayCommand] private void MovePageRight(PdfPageThumbnailViewModel? p) { if (p is not null) { var i = OrganizePages.IndexOf(p); if (i >= 0 && i < OrganizePages.Count - 1) OrganizePages.Move(i, i + 1); } }
    [RelayCommand] private void RotatePage90(PdfPageThumbnailViewModel? p) { if (p is not null) p.RotationDegrees = (p.RotationDegrees + 90) % 360; }
    [RelayCommand] private void ToggleDeletePage(PdfPageThumbnailViewModel? p) { if (p is not null) p.IsDeleted = !p.IsDeleted; }

    [RelayCommand]
    private async Task SaveOrganizedPdfAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(OrganizePdfPath) || OrganizePages.Count == 0) return;
        IsBusy = true;
        try { ApplyResult(await _organizeService.ApplyVisualOrganizationAsync(OrganizePdfPath, OrganizePages.Select(p => p.ToDescriptor()).ToList(), _getRouting(), _getBatchFolder())); }
        finally { IsBusy = false; }
    }

    public void AddScanImages(IEnumerable<string> paths)
    {
        foreach (var path in paths)
            if (File.Exists(path)) ScanImages.Add(new PdfFileEntryViewModel(path, Path.GetExtension(path).TrimStart('.').ToUpperInvariant()));
    }

    [RelayCommand] private void RemoveScanImage(PdfFileEntryViewModel? item) { if (item is not null) ScanImages.Remove(item); }

    [RelayCommand]
    private async Task ExecuteScanToPdfAsync()
    {
        if (IsBusy || ScanImages.Count == 0) return;
        IsBusy = true;
        try
        {
            var magick = await _discovery.ProbeEngineAsync(EngineCatalog.All.Single(e => e.Id == "magick"));
            var res = await _organizeService.ScanImagesToPdfAsync(ScanImages.Select(i => i.FullPath).ToList(), new ScanToPdfOptions(ScanDeskew, ScanAutoCrop, ScanEnhanceContrast), _getRouting(), _getBatchFolder(), magick.ResolvedPath);
            ApplyResult(res);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ExecuteCompressAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(CompressPdfPath)) return;
        IsBusy = true;
        try { ApplyResult(await _optimizeService.CompressAsync(CompressPdfPath, (PdfCompressionLevel)Math.Clamp(CompressionLevelIndex, 0, 2), _getRouting(), _getBatchFolder())); }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ExecuteRepairAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(RepairPdfPath)) return;
        IsBusy = true;
        try { ApplyResult(await _optimizeService.RepairAsync(RepairPdfPath, _getRouting(), _getBatchFolder())); }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task DownloadOcrLanguageAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        ProgressPercent = 10;
        try
        {
            var res = await _optimizeService.DownloadTrainedDataAsync(
                OcrLanguage,
                _discovery.PortableBinDirectory,
                onProgress: (pct, msg) => Dispatcher.UIThread.Post(() => { ProgressPercent = pct; StatusMessage = msg; }));
            ApplyResult(res);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ExecuteOcrAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(OcrPdfPath)) return;
        IsBusy = true;
        ProgressPercent = 5;
        try
        {
            var dpi = OcrDpiIndex == 0 ? 200 : 300;
            var res = await _optimizeService.OcrPdfAsync(OcrPdfPath, OcrLanguage, dpi, _getRouting(), _getBatchFolder(),
                onProgress: (pct, msg) => Dispatcher.UIThread.Post(() => { ProgressPercent = pct; StatusMessage = msg; }));
            ApplyResult(res);
        }
        finally { IsBusy = false; }
    }

    // --- FASE 4: CONVERTIR A PDF ---
    public void AddToPdfImages(IEnumerable<string> paths)
    {
        foreach (var path in paths)
            if (File.Exists(path)) ToPdfImages.Add(new PdfFileEntryViewModel(path, Path.GetExtension(path).TrimStart('.').ToUpperInvariant()));
    }

    [RelayCommand] private void RemoveToPdfImage(PdfFileEntryViewModel? item) { if (item is not null) ToPdfImages.Remove(item); }

    [RelayCommand]
    private async Task ExecuteToPdfImagesAsync()
    {
        if (IsBusy || ToPdfImages.Count == 0) return;
        IsBusy = true;
        try
        {
            var opts = new ImagesToPdfOptions(
                (PdfPageSizePreset)Math.Clamp(ToPdfPageSizeIndex, 0, 2),
                (PdfPageOrientation)Math.Clamp(ToPdfOrientationIndex, 0, 2),
                (PdfPageMarginPreset)Math.Clamp(ToPdfMarginIndex, 0, 2));
            ApplyResult(await _convertToService.ImagesToPdfAsync(ToPdfImages.Select(i => i.FullPath).ToList(), opts, _getRouting(), _getBatchFolder()));
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ExecuteToPdfDocsAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(ToPdfDocPath)) return;
        IsBusy = true;
        try
        {
            var isHtml = Directory.Exists(ToPdfDocPath) ||
                         ToPdfDocPath.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ||
                         ToPdfDocPath.EndsWith(".htm", StringComparison.OrdinalIgnoreCase);

            var res = isHtml
                ? await _convertToService.HtmlToPdfAsync(ToPdfDocPath, _getRouting(), _getBatchFolder())
                : await _convertToService.OfficeToPdfAsync(ToPdfDocPath, _getRouting(), _getBatchFolder());
            ApplyResult(res);
        }
        finally { IsBusy = false; }
    }

    // --- FASE 4: CONVERTIR DESDE PDF ---
    [RelayCommand]
    private async Task ExecuteFromPdfImagesAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(FromPdfImagesPath)) return;
        IsBusy = true;
        try
        {
            var dpi = FromPdfImageDpiIndex switch { 0 => 150, 2 => 600, _ => 300 };
            var res = await _convertFromService.PdfToImagesAsync(
                FromPdfImagesPath,
                (PdfImageExportMode)Math.Clamp(FromPdfImageModeIndex, 0, 1),
                (PdfImageFormat)Math.Clamp(FromPdfImageFormatIndex, 0, 1),
                dpi,
                FromPdfJpegQuality,
                FromPdfPreserveEmbeddedOriginal,
                _getRouting(),
                _getBatchFolder());
            ApplyResult(res);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ExecuteFromPdfOfficeAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(FromPdfOfficePath)) return;
        IsBusy = true;
        try
        {
            var res = FromPdfOfficeTargetIndex switch
            {
                0 => await _convertFromService.PdfToOfficeAsync(FromPdfOfficePath, ".docx", _getRouting(), _getBatchFolder()),
                1 => await _convertFromService.PdfToOfficeAsync(FromPdfOfficePath, ".pptx", _getRouting(), _getBatchFolder()),
                _ => await _convertFromService.PdfToExcelAsync(FromPdfOfficePath, FromPdfExcelCombineSheets, _getRouting(), _getBatchFolder())
            };
            ApplyResult(res);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ExecuteFromPdfArchiveMdAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(FromPdfArchivePath)) return;
        IsBusy = true;
        try
        {
            var res = FromPdfArchiveTargetIndex == 0
                ? await _convertFromService.PdfToMarkdownAsync(FromPdfArchivePath, _getRouting(), _getBatchFolder())
                : await _convertFromService.PdfToPdfAAsync(FromPdfArchivePath, _getRouting(), _getBatchFolder());
            ApplyResult(res);
        }
        finally { IsBusy = false; }
    }

    private void ApplyResult(PdfOperationResult res)
    {
        StatusMessage = res.Message;
        LastOutputPath = res.OutputPaths.FirstOrDefault();
        _appendLog($"[Suite PDF] {res.Message}");
        if (!string.IsNullOrWhiteSpace(res.ExecutedCommand)) _appendLog($"$ {res.ExecutedCommand}");
    }

    private int SafePageCount(string path)
    {
        try { return _organizeService.GetPageCount(path); }
        catch { return 0; }
    }

    private void ReleaseThumbnailsAndCleanupCache()
    {
        foreach (var page in OrganizePages)
        {
            page.Dispose();
        }

        OrganizePages.Clear();

        if (!string.IsNullOrWhiteSpace(_lastThumbCacheDir) && Directory.Exists(_lastThumbCacheDir))
        {
            try { Directory.Delete(_lastThumbCacheDir, recursive: true); } catch { }
            _lastThumbCacheDir = null;
        }
    }

    public void Dispose()
    {
        ReleaseThumbnailsAndCleanupCache();
    }
}
