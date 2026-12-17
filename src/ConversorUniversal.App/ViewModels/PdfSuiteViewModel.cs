using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Pdf;

namespace ConversorUniversal.App.ViewModels;

public sealed partial class PdfPageThumbnailViewModel : ViewModelBase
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

public sealed partial class PdfSuiteViewModel : ViewModelBase
{
    private readonly PdfOrganizeService _organizeService;
    private readonly PdfOptimizeService _optimizeService;
    private readonly EngineDiscoveryService _discovery;
    private readonly Func<OutputRoutingOptions> _getRouting;
    private readonly Func<string?> _getBatchFolder;
    private readonly Action<string> _appendLog;
    private readonly Action<string> _openFileLocation;
    private readonly List<PdfToolItemViewModel> _allPdfTools = [];
    private string? _lastThumbCacheDir;

    public ObservableCollection<PdfCategoryFilterViewModel> PdfCategories { get; } = [];
    public ObservableCollection<PdfToolItemViewModel> FilteredPdfTools { get; } = [];

    // Herramienta activa: null = catálogo, o "merge" / "split" / "organize" / "scan" / "compress" / "repair" / "ocr"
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

    // 1. Unir PDF
    public ObservableCollection<PdfFileEntryViewModel> MergeFiles { get; } = [];

    // 2. Dividir / Extraer / Eliminar
    [ObservableProperty]
    private string _splitPdfPath = string.Empty;

    [ObservableProperty]
    private int _splitPageCount;

    [ObservableProperty]
    private int _splitModeIndex; // 0=Rangos, 1=Cada N, 2=Sueltas, 3=Extraer, 4=Eliminar

    [ObservableProperty]
    private string _splitRangeText = "1-2";

    [ObservableProperty]
    private int _splitChunkSize = 2;

    // 3. Organizador Visual
    [ObservableProperty]
    private string _organizePdfPath = string.Empty;

    public ObservableCollection<PdfPageThumbnailViewModel> OrganizePages { get; } = [];

    // 4. Escaneo / Fotos a PDF
    public ObservableCollection<PdfFileEntryViewModel> ScanImages { get; } = [];

    [ObservableProperty]
    private bool _scanDeskew = true;

    [ObservableProperty]
    private bool _scanAutoCrop = true;

    [ObservableProperty]
    private bool _scanEnhanceContrast = true;

    // 5. Comprimir PDF
    [ObservableProperty]
    private string _compressPdfPath = string.Empty;

    [ObservableProperty]
    private int _compressionLevelIndex = 1; // 0=Extrema, 1=Equilibrada, 2=Alta calidad

    // 6. Reparar PDF
    [ObservableProperty]
    private string _repairPdfPath = string.Empty;

    // 7. OCR PDF Local
    [ObservableProperty]
    private string _ocrPdfPath = string.Empty;

    [ObservableProperty]
    private string _ocrLanguage = "spa";

    [ObservableProperty]
    private int _ocrDpiIndex = 1; // 0=200, 1=300

    public IReadOnlyList<string> OcrLanguageOptions { get; } =
    [
        "spa", "eng", "spa+eng", "fra", "deu", "por", "ita"
    ];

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

        _allPdfTools.Add(new PdfToolItemViewModel("A PDF", "Imágenes a PDF", "JPG, PNG, WEBP, TIFF, HEIC con márgenes y formato (Fase 4).", "magick", "upcoming", "IconImage"));
        _allPdfTools.Add(new PdfToolItemViewModel("A PDF", "Office y HTML a PDF", "Word, PowerPoint, Excel y HTML a PDF local (Fase 4).", "libreoffice", "upcoming", "IconPdf"));

        _allPdfTools.Add(new PdfToolItemViewModel("Desde PDF", "PDF a JPG / PNG", "Renderizado con DPI configurable o extraer imágenes (Fase 4).", "poppler", "upcoming", "IconImage"));
        _allPdfTools.Add(new PdfToolItemViewModel("Desde PDF", "PDF a Word / PPT / Excel", "Exporta a DOCX, PPTX o extrae tablas a XLSX (Fase 4).", "libreoffice", "upcoming", "IconConvert"));
        _allPdfTools.Add(new PdfToolItemViewModel("Desde PDF", "PDF/A y Markdown", "Archivado PDF/A o exportación limpia a .md (Fase 4).", "ghostscript", "upcoming", "IconPdf"));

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
    }

    partial void OnLastOutputPathChanged(string? value) => OnPropertyChanged(nameof(HasLastOutput));

    [RelayCommand]
    private void FilterPdfCategory(PdfCategoryFilterViewModel? selected)
    {
        if (selected is null) return;
        foreach (var c in PdfCategories)
        {
            c.IsSelected = ReferenceEquals(c, selected);
        }

        ApplyPdfFilter(selected.Name);
    }

    private void ApplyPdfFilter(string category)
    {
        FilteredPdfTools.Clear();
        var items = category == "Todas"
            ? _allPdfTools
            : _allPdfTools.Where(t => t.Category.Equals(category, StringComparison.OrdinalIgnoreCase));

        foreach (var item in items)
        {
            FilteredPdfTools.Add(item);
        }
    }

    [RelayCommand]
    private void OpenTool(PdfToolItemViewModel? tool)
    {
        if (tool is null) return;
        if (tool.TargetPhase == "upcoming")
        {
            StatusMessage = $"«{tool.Name}» estará disponible en la siguiente fase.";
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
        ActiveToolId = null;
        ActiveToolTitle = "Suite PDF";
        StatusMessage = string.Empty;
    }

    [RelayCommand]
    private void OpenLastOutput()
    {
        if (!string.IsNullOrWhiteSpace(LastOutputPath))
        {
            _openFileLocation(LastOutputPath);
        }
    }

    // --- 1. UNIR PDF ---
    public void AddMergeFiles(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (!File.Exists(path)) continue;
            var pages = SafePageCount(path);
            MergeFiles.Add(new PdfFileEntryViewModel(path, pages > 0 ? $"{pages} pág." : "PDF"));
        }
    }

    [RelayCommand]
    private void MoveMergeUp(PdfFileEntryViewModel? item)
    {
        if (item is null) return;
        var idx = MergeFiles.IndexOf(item);
        if (idx > 0) MergeFiles.Move(idx, idx - 1);
    }

    [RelayCommand]
    private void MoveMergeDown(PdfFileEntryViewModel? item)
    {
        if (item is null) return;
        var idx = MergeFiles.IndexOf(item);
        if (idx >= 0 && idx < MergeFiles.Count - 1) MergeFiles.Move(idx, idx + 1);
    }

    [RelayCommand]
    private void RemoveMergeFile(PdfFileEntryViewModel? item)
    {
        if (item is not null) MergeFiles.Remove(item);
    }

    [RelayCommand]
    private async Task ExecuteMergeAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var res = await _organizeService.MergeAsync(MergeFiles.Select(f => f.FullPath).ToList(), _getRouting(), _getBatchFolder());
            ApplyResult(res);
        }
        finally { IsBusy = false; }
    }

    // --- 2. DIVIDIR / EXTRAER / ELIMINAR ---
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

    // --- 3. ORGANIZADOR VISUAL ---
    public async Task LoadOrganizePdfAsync(string path)
    {
        if (IsBusy) return;
        IsBusy = true;
        OrganizePdfPath = path;
        OrganizePages.Clear();
        StatusMessage = "Cargando páginas y miniaturas…";

        try
        {
            CleanupThumbCache();
            _lastThumbCacheDir = Path.Combine(Path.GetTempPath(), "recast_thumbs_" + Guid.NewGuid().ToString("N"));
            var poppler = await _discovery.ProbeEngineAsync(EngineCatalog.All.Single(e => e.Id == "poppler"));
            var descriptors = await _organizeService.LoadPageDescriptorsAsync(path, poppler.ResolvedPath, _lastThumbCacheDir);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                foreach (var desc in descriptors)
                {
                    OrganizePages.Add(new PdfPageThumbnailViewModel(desc));
                }

                StatusMessage = poppler.IsInstalled
                    ? $"{OrganizePages.Count} páginas cargadas con miniaturas. Arrastra o usa las flechas para reordenar."
                    : $"{OrganizePages.Count} páginas cargadas (instala Poppler en Motores para ver miniaturas gráficas).";
            });
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error leyendo PDF: {ex.Message}";
        }
        finally { IsBusy = false; }
    }

    public void ReorderOrganizePage(PdfPageThumbnailViewModel dragged, PdfPageThumbnailViewModel target)
    {
        var oldIdx = OrganizePages.IndexOf(dragged);
        var newIdx = OrganizePages.IndexOf(target);
        if (oldIdx >= 0 && newIdx >= 0 && oldIdx != newIdx)
        {
            OrganizePages.Move(oldIdx, newIdx);
        }
    }

    [RelayCommand]
    private void MovePageLeft(PdfPageThumbnailViewModel? page)
    {
        if (page is null) return;
        var idx = OrganizePages.IndexOf(page);
        if (idx > 0) OrganizePages.Move(idx, idx - 1);
    }

    [RelayCommand]
    private void MovePageRight(PdfPageThumbnailViewModel? page)
    {
        if (page is null) return;
        var idx = OrganizePages.IndexOf(page);
        if (idx >= 0 && idx < OrganizePages.Count - 1) OrganizePages.Move(idx, idx + 1);
    }

    [RelayCommand]
    private void RotatePage90(PdfPageThumbnailViewModel? page)
    {
        if (page is not null) page.RotationDegrees = (page.RotationDegrees + 90) % 360;
    }

    [RelayCommand]
    private void ToggleDeletePage(PdfPageThumbnailViewModel? page)
    {
        if (page is not null) page.IsDeleted = !page.IsDeleted;
    }

    [RelayCommand]
    private async Task SaveOrganizedPdfAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(OrganizePdfPath) || OrganizePages.Count == 0) return;
        IsBusy = true;
        try
        {
            var list = OrganizePages.Select(p => p.ToDescriptor()).ToList();
            var res = await _organizeService.ApplyVisualOrganizationAsync(OrganizePdfPath, list, _getRouting(), _getBatchFolder());
            ApplyResult(res);
        }
        finally { IsBusy = false; }
    }

    // --- 4. ESCANEO / FOTOS A PDF ---
    public void AddScanImages(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (File.Exists(path))
            {
                ScanImages.Add(new PdfFileEntryViewModel(path, Path.GetExtension(path).TrimStart('.').ToUpperInvariant()));
            }
        }
    }

    [RelayCommand]
    private void RemoveScanImage(PdfFileEntryViewModel? item)
    {
        if (item is not null) ScanImages.Remove(item);
    }

    [RelayCommand]
    private async Task ExecuteScanToPdfAsync()
    {
        if (IsBusy || ScanImages.Count == 0) return;
        IsBusy = true;
        try
        {
            var magick = await _discovery.ProbeEngineAsync(EngineCatalog.All.Single(e => e.Id == "magick"));
            var opts = new ScanToPdfOptions(ScanDeskew, ScanAutoCrop, ScanEnhanceContrast);
            var res = await _organizeService.ScanImagesToPdfAsync(
                ScanImages.Select(i => i.FullPath).ToList(),
                opts,
                _getRouting(),
                _getBatchFolder(),
                magick.ResolvedPath);
            ApplyResult(res);
        }
        finally { IsBusy = false; }
    }

    // --- 5. COMPRIMIR PDF ---
    [RelayCommand]
    private async Task ExecuteCompressAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(CompressPdfPath)) return;
        IsBusy = true;
        try
        {
            var level = (PdfCompressionLevel)Math.Clamp(CompressionLevelIndex, 0, 2);
            var res = await _optimizeService.CompressAsync(CompressPdfPath, level, _getRouting(), _getBatchFolder());
            ApplyResult(res);
        }
        finally { IsBusy = false; }
    }

    // --- 6. REPARAR PDF ---
    [RelayCommand]
    private async Task ExecuteRepairAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(RepairPdfPath)) return;
        IsBusy = true;
        try
        {
            var res = await _optimizeService.RepairAsync(RepairPdfPath, _getRouting(), _getBatchFolder());
            ApplyResult(res);
        }
        finally { IsBusy = false; }
    }

    // --- 7. OCR PDF LOCAL ---
    [RelayCommand]
    private async Task ExecuteOcrAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(OcrPdfPath)) return;
        IsBusy = true;
        ProgressPercent = 5;
        try
        {
            var dpi = OcrDpiIndex == 0 ? 200 : 300;
            var res = await _optimizeService.OcrPdfAsync(
                OcrPdfPath,
                OcrLanguage,
                dpi,
                _getRouting(),
                _getBatchFolder(),
                onProgress: (pct, msg) => Dispatcher.UIThread.Post(() =>
                {
                    ProgressPercent = pct;
                    StatusMessage = msg;
                }));
            ApplyResult(res);
        }
        finally { IsBusy = false; }
    }

    private void ApplyResult(PdfOperationResult res)
    {
        StatusMessage = res.Message;
        LastOutputPath = res.OutputPaths.FirstOrDefault();
        _appendLog($"[Suite PDF] {res.Message}");
        if (!string.IsNullOrWhiteSpace(res.ExecutedCommand))
        {
            _appendLog($"$ {res.ExecutedCommand}");
        }
    }

    private int SafePageCount(string path)
    {
        try { return _organizeService.GetPageCount(path); }
        catch { return 0; }
    }

    private void CleanupThumbCache()
    {
        if (!string.IsNullOrWhiteSpace(_lastThumbCacheDir) && Directory.Exists(_lastThumbCacheDir))
        {
            try { Directory.Delete(_lastThumbCacheDir, recursive: true); } catch { }
        }
    }
}
