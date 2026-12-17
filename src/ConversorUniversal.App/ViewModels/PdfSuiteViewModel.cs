using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Pdf;
using ConversorUniversal.Core.Pdf.Compare;
using ConversorUniversal.Core.Pdf.Edit;
using ConversorUniversal.Core.Pdf.FromPdf;
using ConversorUniversal.Core.Pdf.Security;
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

public sealed partial class PdfFormFieldEntryViewModel : ViewModelBase
{
    public string Name { get; }
    public string FieldType { get; }
    public bool IsReadOnly { get; }
    public bool IsCheckBox => FieldType == "Casilla";
    public bool IsTextLike => !IsCheckBox;

    [ObservableProperty] private string _value;
    [ObservableProperty] private bool _isChecked;

    public PdfFormFieldEntryViewModel(PdfFormFieldInfo info)
    {
        Name = info.Name;
        FieldType = info.FieldType;
        IsReadOnly = info.IsReadOnly;
        _value = info.Value;
        _isChecked = info.IsChecked;
    }
}

public sealed class PdfEditorAnnotationEntryViewModel
{
    public PdfEditorAnnotation Model { get; }
    public string Summary { get; }

    public PdfEditorAnnotationEntryViewModel(PdfEditorAnnotation model)
    {
        Model = model;
        var kindLabel = model.Kind switch
        {
            PdfEditorAnnotationKind.Text => $"Texto: \"{model.Text}\"",
            PdfEditorAnnotationKind.Image => $"Imagen: {Path.GetFileName(model.ImagePath)}",
            PdfEditorAnnotationKind.Rectangle => "Rectángulo",
            PdfEditorAnnotationKind.Highlight => "Resaltado",
            PdfEditorAnnotationKind.Line => "Línea",
            _ => model.Kind.ToString()
        };
        Summary = $"Pág. {model.PageNumber} · {kindLabel} ({model.XPercent:0}%, {model.YPercent:0}%)";
    }
}

public sealed class PdfDiffLineViewModel
{
    public string Prefix { get; }
    public string Text { get; }
    public int PageNumber { get; }
    public bool IsAdded { get; }
    public bool IsRemoved { get; }
    public string DisplayLine => $"[P{PageNumber}] {Prefix}{Text}";

    public PdfDiffLineViewModel(PdfDiffLine line)
    {
        PageNumber = line.PageNumber;
        Text = line.Text;
        IsAdded = line.Kind == PdfDiffLineKind.Added;
        IsRemoved = line.Kind == PdfDiffLineKind.Removed;
        Prefix = line.Kind switch
        {
            PdfDiffLineKind.Added => "+ ",
            PdfDiffLineKind.Removed => "- ",
            _ => "  "
        };
    }
}

public sealed partial class PdfSuiteViewModel : ViewModelBase, IDisposable
{
    private readonly PdfOrganizeService _organizeService;
    private readonly PdfOptimizeService _optimizeService;
    private readonly PdfConvertToService _convertToService;
    private readonly PdfConvertFromService _convertFromService;
    private readonly PdfEditService _editService;
    private readonly PdfProtectionService _protectionService;
    private readonly PdfRedactionService _redactionService;
    private readonly PdfSignatureService _signatureService;
    private readonly PdfCompareService _compareService;
    private readonly OutputPathResolver _outputResolver;
    private readonly EngineDiscoveryService _discovery;
    private readonly Func<OutputRoutingOptions> _getRouting;
    private readonly Func<string?> _getBatchFolder;
    private readonly Action<string> _appendLog;
    private readonly Action<string> _openFileLocation;
    private readonly List<PdfToolItemViewModel> _allPdfTools = [];
    private string? _lastThumbCacheDir;
    private string? _compareTempDir;
    private readonly List<string> _tempSignaturePaths = [];
    private CancellationTokenSource _operationCts = new();
    private PdfCompareResult? _lastCompareResult;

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
    public bool IsEditPdfToolsVisible => ActiveToolId == "edit_pdf_tools";
    public bool IsEditPdfFormsVisible => ActiveToolId == "edit_pdf_forms";
    public bool IsSecProtectUnlockVisible => ActiveToolId == "sec_protect_unlock";
    public bool IsSecSignRedactCompareVisible => ActiveToolId == "sec_sign_redact_compare";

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
        "spa", "cat", "spa+cat", "eng", "spa+eng", "fra", "deu", "por", "ita"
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

    // --- FASE 5: EDITAR (ROTAR / NUMERAR / MARCA DE AGUA / RECORTAR) ---
    [ObservableProperty] private string _editToolsPdfPath = string.Empty;
    [ObservableProperty] private int _editToolsSubTabIndex = 0; // 0=Rotar, 1=Numerar, 2=MarcaAgua, 3=Recortar
    public bool IsEditRotateTab => EditToolsSubTabIndex == 0;
    public bool IsEditPageNumTab => EditToolsSubTabIndex == 1;
    public bool IsEditWatermarkTab => EditToolsSubTabIndex == 2;
    public bool IsEditCropTab => EditToolsSubTabIndex == 3;

    [ObservableProperty] private int _editRotateAngleIndex = 0; // 0=90, 1=180, 2=270
    [ObservableProperty] private string _editPageRangeSpec = string.Empty;

    [ObservableProperty] private int _pageNumPositionIndex = 4; // BottomCenter
    [ObservableProperty] private int _pageNumFormatIndex = 1; // 1 / N
    [ObservableProperty] private int _pageNumStartNumber = 1;
    [ObservableProperty] private double _pageNumFontSize = 11;
    [ObservableProperty] private double _pageNumOpacity = 0.9;

    [ObservableProperty] private int _wmModeIndex = 0; // 0=Texto, 1=Imagen
    public bool IsWmTextMode => WmModeIndex == 0;
    public bool IsWmImageMode => WmModeIndex == 1;
    [ObservableProperty] private string _wmText = "CONFIDENCIAL";
    [ObservableProperty] private string _wmImagePath = string.Empty;
    [ObservableProperty] private double _wmAngle = -35;
    [ObservableProperty] private double _wmOpacity = 0.25;
    [ObservableProperty] private double _wmSize = 48;
    [ObservableProperty] private int _wmPositionIndex = 0; // 0=Centro, 1=Mosaico, 2-5=Esquinas
    [ObservableProperty] private int _wmLayerIndex = 0; // 0=Encima, 1=Detrás

    [ObservableProperty] private double _cropTop = 10;
    [ObservableProperty] private double _cropBottom = 10;
    [ObservableProperty] private double _cropLeft = 10;
    [ObservableProperty] private double _cropRight = 10;
    [ObservableProperty] private int _cropUnitIndex = 0; // 0=mm, 1=pt

    // --- FASE 5: FORMULARIOS Y EDITOR BÁSICO ---
    [ObservableProperty] private string _formsEditorPdfPath = string.Empty;
    [ObservableProperty] private int _editFormsSubTabIndex = 0; // 0=Formularios, 1=Editor
    public bool IsFormsSubTab => EditFormsSubTabIndex == 0;
    public bool IsEditorSubTab => EditFormsSubTabIndex == 1;
    public ObservableCollection<PdfFormFieldEntryViewModel> FormFields { get; } = [];
    [ObservableProperty] private bool _flattenFormOnSave = false;

    [ObservableProperty] private int _editorKindIndex = 0; // 0=Texto, 1=Imagen, 2=Rect, 3=Resaltado, 4=Línea
    [ObservableProperty] private int _editorPageNumber = 1;
    [ObservableProperty] private double _editorXPercent = 12;
    [ObservableProperty] private double _editorYPercent = 15;
    [ObservableProperty] private double _editorWPercent = 30;
    [ObservableProperty] private double _editorHPercent = 8;
    [ObservableProperty] private string _editorText = "Anotación";
    [ObservableProperty] private string _editorImagePath = string.Empty;
    [ObservableProperty] private double _editorFontSize = 14;
    [ObservableProperty] private double _editorOpacity = 0.9;
    public ObservableCollection<PdfEditorAnnotationEntryViewModel> PendingAnnotations { get; } = [];

    // --- FASE 5: SEGURIDAD (PROTEGER AES-256 / DESBLOQUEAR) ---
    [ObservableProperty] private int _secProtectSubTabIndex = 0; // 0=Proteger, 1=Desbloquear
    public bool IsProtectSubTab => SecProtectSubTabIndex == 0;
    public bool IsUnlockSubTab => SecProtectSubTabIndex == 1;
    [ObservableProperty] private string _protectPdfPath = string.Empty;
    [ObservableProperty] private string _protectUserPassword = string.Empty;
    [ObservableProperty] private string _protectOwnerPassword = string.Empty;
    [ObservableProperty] private bool _protectAllowPrint = true;
    [ObservableProperty] private bool _protectAllowCopy = false;
    [ObservableProperty] private bool _protectAllowModify = false;

    [ObservableProperty] private string _unlockPdfPath = string.Empty;
    [ObservableProperty] private string _unlockPassword = string.Empty;

    // --- FASE 5: FIRMAR / CENSURAR / COMPARAR ---
    [ObservableProperty] private int _secToolsSubTabIndex = 0; // 0=Firmar, 1=Censurar, 2=Comparar
    public bool IsSignSubTab => SecToolsSubTabIndex == 0;
    public bool IsRedactSubTab => SecToolsSubTabIndex == 1;
    public bool IsCompareSubTab => SecToolsSubTabIndex == 2;

    // Firmar
    [ObservableProperty] private string _signPdfPath = string.Empty;
    [ObservableProperty] private string _signImagePath = string.Empty;
    [ObservableProperty] private int _signPageNumber = 1;
    [ObservableProperty] private double _signXPercent = 60;
    [ObservableProperty] private double _signYPercent = 82;
    [ObservableProperty] private bool _signUseDigitalCert = false;
    [ObservableProperty] private string _signCertPfxPath = string.Empty;
    [ObservableProperty] private string _signCertPassword = string.Empty;
    [ObservableProperty] private string _signReason = "Firmado localmente con Recast";
    [ObservableProperty] private string _signLocation = "Local";
    [ObservableProperty] private string _signVerifySummary = string.Empty;

    // Censurar
    [ObservableProperty] private string _redactPdfPath = string.Empty;
    [ObservableProperty] private string _redactSearchTerms = string.Empty;
    [ObservableProperty] private bool _redactCaseSensitive = false;
    [ObservableProperty] private bool _redactAllowTextOnlyFallback = false;
    [ObservableProperty] private bool _redactUseManualBox = false;
    [ObservableProperty] private int _redactManualPage = 1;
    [ObservableProperty] private double _redactManualX = 10;
    [ObservableProperty] private double _redactManualY = 10;
    [ObservableProperty] private double _redactManualW = 35;
    [ObservableProperty] private double _redactManualH = 8;

    // Comparar
    [ObservableProperty] private string _comparePdfAPath = string.Empty;
    [ObservableProperty] private string _comparePdfBPath = string.Empty;
    [ObservableProperty] private string _compareSummary = string.Empty;
    [ObservableProperty] private int _compareVisualPage = 1;
    [ObservableProperty] private Bitmap? _compareImageA;
    [ObservableProperty] private Bitmap? _compareImageB;
    [ObservableProperty] private Bitmap? _compareImageDiff;
    [ObservableProperty] private string _compareVisualStatus = string.Empty;
    public bool HasCompareResult => _lastCompareResult is { Success: true };
    public bool HasVisualCompareImages => CompareImageA is not null || CompareImageB is not null;
    public ObservableCollection<PdfDiffLineViewModel> CompareDiffLines { get; } = [];

    public PdfSuiteViewModel(
        EngineDiscoveryService discovery,
        OutputPathResolver outputResolver,
        Func<OutputRoutingOptions> getRouting,
        Func<string?> getBatchFolder,
        Action<string> appendLog,
        Action<string> openFileLocation)
    {
        _discovery = discovery;
        _outputResolver = outputResolver;
        _organizeService = new PdfOrganizeService(outputResolver);
        _optimizeService = new PdfOptimizeService(discovery, outputResolver);
        _convertToService = new PdfConvertToService(discovery, outputResolver);
        _convertFromService = new PdfConvertFromService(discovery, outputResolver);
        _editService = new PdfEditService();
        _protectionService = new PdfProtectionService(discovery);
        _redactionService = new PdfRedactionService(discovery);
        _signatureService = new PdfSignatureService();
        _compareService = new PdfCompareService(discovery);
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

        _allPdfTools.Add(new PdfToolItemViewModel("Editar", "Rotar, Numerar y Marca de agua", "Rotación, numeración, marca de agua y recorte 100 % nativo.", "native", "edit_pdf_tools", "IconEdit"));
        _allPdfTools.Add(new PdfToolItemViewModel("Editar", "Editor y Formularios", "Rellenado/aplanado AcroForm y anotaciones de texto, imagen y formas.", "native", "edit_pdf_forms", "IconEdit"));

        _allPdfTools.Add(new PdfToolItemViewModel("Seguridad", "Proteger y Desbloquear", "Cifrado AES-256 real con permisos o desbloqueo seguro (QPDF).", "qpdf", "sec_protect_unlock", "IconShield"));
        _allPdfTools.Add(new PdfToolItemViewModel("Seguridad", "Firmar, Censurar y Comparar", "Firma visual + PKCS#7 (.p12), censura permanente real y diff.", "native", "sec_sign_redact_compare", "IconShield"));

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
        OnPropertyChanged(nameof(IsEditPdfToolsVisible));
        OnPropertyChanged(nameof(IsEditPdfFormsVisible));
        OnPropertyChanged(nameof(IsSecProtectUnlockVisible));
        OnPropertyChanged(nameof(IsSecSignRedactCompareVisible));
    }

    partial void OnEditToolsSubTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsEditRotateTab));
        OnPropertyChanged(nameof(IsEditPageNumTab));
        OnPropertyChanged(nameof(IsEditWatermarkTab));
        OnPropertyChanged(nameof(IsEditCropTab));
    }

    partial void OnWmModeIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsWmTextMode));
        OnPropertyChanged(nameof(IsWmImageMode));
    }

    partial void OnEditFormsSubTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsFormsSubTab));
        OnPropertyChanged(nameof(IsEditorSubTab));
    }

    partial void OnSecProtectSubTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsProtectSubTab));
        OnPropertyChanged(nameof(IsUnlockSubTab));
    }

    partial void OnSecToolsSubTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsSignSubTab));
        OnPropertyChanged(nameof(IsRedactSubTab));
        OnPropertyChanged(nameof(IsCompareSubTab));
    }

    partial void OnCompareImageAChanged(Bitmap? value) => OnPropertyChanged(nameof(HasVisualCompareImages));
    partial void OnCompareImageBChanged(Bitmap? value) => OnPropertyChanged(nameof(HasVisualCompareImages));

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
        CancelRunningOperations();
        ReleaseThumbnailsAndCleanupCache();
        ActiveToolId = null;
        ActiveToolTitle = "Suite PDF";
        StatusMessage = string.Empty;
    }

    public void RegisterTempSignatureFile(string path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            _tempSignaturePaths.Add(path);
        }
    }

    private void CancelRunningOperations()
    {
        try
        {
            _operationCts.Cancel();
            _operationCts.Dispose();
        }
        catch { }

        _operationCts = new CancellationTokenSource();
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

    // --- FASE 5 COMMANDS: EDITAR ---
    [RelayCommand]
    private async Task ExecuteEditToolsAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(EditToolsPdfPath)) return;
        IsBusy = true;
        try
        {
            var suffix = EditToolsSubTabIndex switch
            {
                0 => "_rotado",
                1 => "_numerado",
                2 => "_marca",
                _ => "_recortado"
            };
            var outPath = ResolvePdfOutputPath(EditToolsPdfPath, suffix, ".pdf");
            var range = string.IsNullOrWhiteSpace(EditPageRangeSpec) ? null : EditPageRangeSpec.Trim();

            PdfOperationResult res = EditToolsSubTabIndex switch
            {
                0 => await _editService.RotateAsync(
                    EditToolsPdfPath,
                    outPath,
                    EditRotateAngleIndex switch { 0 => 90, 1 => 180, _ => 270 },
                    range),
                1 => await _editService.AddPageNumbersAsync(
                    EditToolsPdfPath,
                    outPath,
                    new PdfPageNumberOptions(
                        (PdfPageNumberPosition)Math.Clamp(PageNumPositionIndex, 0, 5),
                        (PdfPageNumberFormat)Math.Clamp(PageNumFormatIndex, 0, 2),
                        Math.Max(1, PageNumStartNumber),
                        range,
                        PageNumFontSize,
                        "#333333",
                        PageNumOpacity)),
                2 => await _editService.AddWatermarkAsync(
                    EditToolsPdfPath,
                    outPath,
                    new PdfWatermarkOptions(
                        IsImageMode: IsWmImageMode,
                        Text: WmText,
                        ImagePath: WmImagePath,
                        AngleDegrees: WmAngle,
                        Opacity: WmOpacity,
                        ScaleOrFontSize: WmSize,
                        ColorHex: "#808080",
                        Position: (PdfWatermarkPosition)Math.Clamp(WmPositionIndex, 0, 5),
                        Layer: (PdfWatermarkLayer)Math.Clamp(WmLayerIndex, 0, 1),
                        PageRangeSpec: range)),
                _ => await _editService.CropAsync(
                    EditToolsPdfPath,
                    outPath,
                    new PdfCropOptions(
                        CropTop, CropBottom, CropLeft, CropRight,
                        CropUnitIndex == 0 ? PdfCropUnit.Millimeters : PdfCropUnit.Points,
                        range))
            };

            ApplyResult(res);
        }
        finally { IsBusy = false; }
    }

    public void LoadFormsFromPdf(string path)
    {
        FormsEditorPdfPath = path;
        FormFields.Clear();
        try
        {
            var fields = _editService.ReadFormFields(path);
            foreach (var f in fields)
            {
                FormFields.Add(new PdfFormFieldEntryViewModel(f));
            }

            StatusMessage = fields.Count > 0
                ? $"Detectados {fields.Count} campo(s) de formulario en {Path.GetFileName(path)}."
                : "Este PDF no tiene campos de formulario AcroForm (puedes usar la pestaña Editor para añadir texto o formas).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"No se pudieron leer los campos: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ExecuteFillFormsAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(FormsEditorPdfPath)) return;
        IsBusy = true;
        try
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var f in FormFields)
            {
                values[f.Name] = f.IsCheckBox ? (f.IsChecked ? "true" : "false") : f.Value;
            }

            var outPath = ResolvePdfOutputPath(FormsEditorPdfPath, FlattenFormOnSave ? "_form_aplanado" : "_form", ".pdf");
            var res = await _editService.FillFormFieldsAsync(FormsEditorPdfPath, outPath, values, FlattenFormOnSave);
            ApplyResult(res);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void AddEditorAnnotation()
    {
        var kind = (PdfEditorAnnotationKind)Math.Clamp(EditorKindIndex, 0, 4);
        var model = new PdfEditorAnnotation(
            kind,
            Math.Max(1, EditorPageNumber),
            EditorXPercent,
            EditorYPercent,
            EditorWPercent,
            EditorHPercent,
            EditorText,
            EditorImagePath,
            kind == PdfEditorAnnotationKind.Highlight ? "#FBBF24" : "#E09F3E",
            EditorOpacity,
            EditorFontSize);
        PendingAnnotations.Add(new PdfEditorAnnotationEntryViewModel(model));
        StatusMessage = $"Anotación añadida ({PendingAnnotations.Count} en lista).";
    }

    [RelayCommand]
    private void RemoveEditorAnnotation(PdfEditorAnnotationEntryViewModel? item)
    {
        if (item is not null) PendingAnnotations.Remove(item);
    }

    [RelayCommand]
    private void ClearEditorAnnotations() => PendingAnnotations.Clear();

    [RelayCommand]
    private async Task ExecuteApplyEditorAnnotationsAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(FormsEditorPdfPath) || PendingAnnotations.Count == 0) return;
        IsBusy = true;
        try
        {
            var outPath = ResolvePdfOutputPath(FormsEditorPdfPath, "_editado", ".pdf");
            var models = PendingAnnotations.Select(a => a.Model).ToList();
            var res = await _editService.ApplyEditorAnnotationsAsync(FormsEditorPdfPath, outPath, models);
            ApplyResult(res);
        }
        finally { IsBusy = false; }
    }

    // --- FASE 5 COMMANDS: SEGURIDAD (PROTEGER / DESBLOQUEAR) ---
    [RelayCommand]
    private async Task ExecuteProtectPdfAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(ProtectPdfPath)) return;
        IsBusy = true;
        try
        {
            var outPath = ResolvePdfOutputPath(ProtectPdfPath, "_protegido", ".pdf");
            var opts = new PdfProtectionOptions(
                ProtectUserPassword,
                ProtectOwnerPassword,
                ProtectAllowPrint,
                ProtectAllowCopy,
                ProtectAllowModify);
            var res = await _protectionService.ProtectAsync(ProtectPdfPath, outPath, opts);
            ApplyResult(res);
            // Limpiar contraseñas en memoria tras aplicar
            ProtectUserPassword = string.Empty;
            ProtectOwnerPassword = string.Empty;
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ExecuteUnlockPdfAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(UnlockPdfPath)) return;
        IsBusy = true;
        try
        {
            var outPath = ResolvePdfOutputPath(UnlockPdfPath, "_desbloqueado", ".pdf");
            var res = await _protectionService.UnlockAsync(UnlockPdfPath, outPath, UnlockPassword);
            ApplyResult(res);
            UnlockPassword = string.Empty;
        }
        finally { IsBusy = false; }
    }

    // --- FASE 5 COMMANDS: FIRMAR / CENSURAR / COMPARAR ---
    [RelayCommand]
    private async Task ExecuteSignPdfAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(SignPdfPath)) return;
        IsBusy = true;
        try
        {
            var outPath = ResolvePdfOutputPath(SignPdfPath, "_firmado", ".pdf");
            PdfVisualSignatureOptions? visual = !string.IsNullOrWhiteSpace(SignImagePath) && File.Exists(SignImagePath)
                ? new PdfVisualSignatureOptions(SignImagePath, Math.Max(1, SignPageNumber), SignXPercent, SignYPercent)
                : null;

            PdfOperationResult res;
            if (SignUseDigitalCert)
            {
                var digOpts = new PdfDigitalSignatureOptions(
                    SignCertPfxPath,
                    SignCertPassword,
                    SignReason,
                    SignLocation,
                    visual);
                res = await _signatureService.SignDigitallyAsync(SignPdfPath, outPath, digOpts);
                SignCertPassword = string.Empty;
            }
            else
            {
                if (visual is null)
                {
                    StatusMessage = "Dibuja una firma en el lienzo o importa un PNG antes de firmar.";
                    return;
                }

                res = await _signatureService.ApplyVisualSignatureAsync(SignPdfPath, outPath, visual);
            }

            ApplyResult(res);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void VerifySelectedPdfSignature()
    {
        var target = !string.IsNullOrWhiteSpace(LastOutputPath) && File.Exists(LastOutputPath)
            ? LastOutputPath
            : SignPdfPath;
        if (string.IsNullOrWhiteSpace(target) || !File.Exists(target))
        {
            SignVerifySummary = "Selecciona o genera un PDF para verificar su firma digital.";
            return;
        }

        var v = PdfSignatureService.VerifyDigitalSignature(target);
        SignVerifySummary = v.IsValid
            ? $"✓ Firma válida — Firmante: {v.SignerSubject}" + (string.IsNullOrWhiteSpace(v.Reason) ? string.Empty : $" · Motivo: {v.Reason}")
            : $"✗ {v.Message}";
        StatusMessage = SignVerifySummary;
    }

    [RelayCommand]
    private async Task ExecuteRedactPdfAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(RedactPdfPath)) return;
        IsBusy = true;
        try
        {
            var terms = RedactSearchTerms
                .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();

            var manualRects = new List<PdfRedactionRect>();
            if (RedactUseManualBox)
            {
                manualRects.Add(new PdfRedactionRect(
                    Math.Max(1, RedactManualPage),
                    RedactManualX,
                    RedactManualY,
                    RedactManualW,
                    RedactManualH));
            }

            var outPath = ResolvePdfOutputPath(RedactPdfPath, "_censurado", ".pdf");
            var report = await _redactionService.RedactAsync(
                RedactPdfPath,
                outPath,
                new PdfRedactionOptions(terms, manualRects, RedactCaseSensitive, AllowTextOnlyFallback: RedactAllowTextOnlyFallback),
                _operationCts.Token);

            ApplyResult(report.Operation);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ExecuteCompareTextAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(ComparePdfAPath) || string.IsNullOrWhiteSpace(ComparePdfBPath)) return;
        IsBusy = true;
        try
        {
            var res = await _compareService.CompareTextAsync(ComparePdfAPath, ComparePdfBPath);
            _lastCompareResult = res;
            OnPropertyChanged(nameof(HasCompareResult));
            CompareSummary = res.Summary;
            StatusMessage = res.Summary;

            CompareDiffLines.Clear();
            foreach (var page in res.PageDiffs)
            {
                foreach (var line in page.Lines)
                {
                    if (line.Kind != PdfDiffLineKind.Unchanged)
                    {
                        CompareDiffLines.Add(new PdfDiffLineViewModel(line));
                    }
                }
            }

            _appendLog($"[Comparador PDF] {res.Summary}");
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ExportCompareReportAsync(string? format)
    {
        if (_lastCompareResult is not { Success: true }) return;
        var ext = string.Equals(format, "txt", StringComparison.OrdinalIgnoreCase) ? ".txt" : ".md";
        var outPath = ResolvePdfOutputPath(ComparePdfAPath, "_diff", ext);
        var res = await _compareService.ExportDiffReportAsync(_lastCompareResult, outPath);
        ApplyResult(res);
    }

    [RelayCommand]
    private async Task ExecuteVisualComparePageAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(ComparePdfAPath) || string.IsNullOrWhiteSpace(ComparePdfBPath)) return;
        IsBusy = true;
        try
        {
            ReleaseVisualCompareBitmaps();
            _compareTempDir ??= Path.Combine(Path.GetTempPath(), $"recast-cmp-{Guid.NewGuid():N}");
            var vis = await _compareService.RenderVisualDiffPageAsync(
                ComparePdfAPath, ComparePdfBPath, Math.Max(1, CompareVisualPage), _compareTempDir);

            CompareVisualStatus = vis.Message;
            StatusMessage = vis.Message;
            if (vis.Success)
            {
                if (vis.ImageAPath is not null && File.Exists(vis.ImageAPath))
                {
                    using var fs = File.OpenRead(vis.ImageAPath);
                    CompareImageA = new Bitmap(fs);
                }

                if (vis.ImageBPath is not null && File.Exists(vis.ImageBPath))
                {
                    using var fs = File.OpenRead(vis.ImageBPath);
                    CompareImageB = new Bitmap(fs);
                }

                if (vis.OverlayDiffPath is not null && File.Exists(vis.OverlayDiffPath))
                {
                    using var fs = File.OpenRead(vis.OverlayDiffPath);
                    CompareImageDiff = new Bitmap(fs);
                }
            }
        }
        finally { IsBusy = false; }
    }

    private string ResolvePdfOutputPath(string inputPdf, string suffix, string targetExtension)
    {
        var dir = Path.GetDirectoryName(inputPdf) ?? Environment.CurrentDirectory;
        var baseName = Path.GetFileNameWithoutExtension(inputPdf);
        var virtualInput = Path.Combine(dir, baseName + suffix + Path.GetExtension(inputPdf));
        var resolved = _outputResolver.ResolveOutputPath(virtualInput, targetExtension, _getRouting(), _getBatchFolder());
        return resolved.DisplayPath;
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

    private void ReleaseVisualCompareBitmaps()
    {
        CompareImageA?.Dispose();
        CompareImageA = null;
        CompareImageB?.Dispose();
        CompareImageB = null;
        CompareImageDiff?.Dispose();
        CompareImageDiff = null;
    }

    private void ReleaseThumbnailsAndCleanupCache()
    {
        foreach (var page in OrganizePages)
        {
            page.Dispose();
        }

        OrganizePages.Clear();
        ReleaseVisualCompareBitmaps();

        if (!string.IsNullOrWhiteSpace(_lastThumbCacheDir) && Directory.Exists(_lastThumbCacheDir))
        {
            try { Directory.Delete(_lastThumbCacheDir, recursive: true); } catch { }
            _lastThumbCacheDir = null;
        }

        if (!string.IsNullOrWhiteSpace(_compareTempDir) && Directory.Exists(_compareTempDir))
        {
            try { Directory.Delete(_compareTempDir, recursive: true); } catch { }
            _compareTempDir = null;
        }

        foreach (var sigPath in _tempSignaturePaths)
        {
            try { if (File.Exists(sigPath)) File.Delete(sigPath); } catch { }
        }

        _tempSignaturePaths.Clear();
    }

    public void Dispose()
    {
        try { _operationCts.Cancel(); } catch { }
        try { _operationCts.Dispose(); } catch { }
        ReleaseThumbnailsAndCleanupCache();
    }
}
