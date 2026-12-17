using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Settings;
using ConversorUniversal.Core.Updates;

namespace ConversorUniversal.App.ViewModels;

public sealed partial class PdfToolItemViewModel : ViewModelBase
{
    public string Category { get; }
    public string Name { get; }
    public string Description { get; }
    public string RequiredEngineId { get; }
    public string TargetPhase { get; }
    public StreamGeometry? IconGeometry { get; }

    [ObservableProperty]
    private bool _isEngineReady;

    public string EngineLedColor => IsEngineReady ? "#4ADE80" : "#52524C";
    public string EngineStatusTooltip => IsEngineReady
        ? $"Motor '{RequiredEngineId}' listo localmente."
        : $"Requiere instalar '{RequiredEngineId}' en la pestaña Motores.";

    public PdfToolItemViewModel(
        string category,
        string name,
        string description,
        string requiredEngineId,
        string targetPhase,
        string iconResourceKey)
    {
        Category = category;
        Name = name;
        Description = description;
        RequiredEngineId = requiredEngineId;
        TargetPhase = targetPhase;

        if (Application.Current is not null &&
            Application.Current.TryFindResource(iconResourceKey, out var res) &&
            res is StreamGeometry geom)
        {
            IconGeometry = geom;
        }
    }

    partial void OnIsEngineReadyChanged(bool value)
    {
        OnPropertyChanged(nameof(EngineLedColor));
        OnPropertyChanged(nameof(EngineStatusTooltip));
    }
}

public sealed partial class PdfCategoryFilterViewModel : ViewModelBase
{
    public string Name { get; }

    [ObservableProperty]
    private bool _isSelected;

    public PdfCategoryFilterViewModel(string name, bool isSelected = false)
    {
        Name = name;
        _isSelected = isSelected;
    }
}

public sealed partial class MainWindowViewModel : ViewModelBase, IDisposable
{
    private readonly JsonSettingsStore _settingsStore;
    private readonly AppSettings _settings;
    private readonly OutputPathResolver _outputResolver;
    private readonly WatchFolderService _watchFolderService;
    private readonly EngineDiscoveryService _engineDiscovery;
    private readonly GitSelfUpdateService _gitSelfUpdateService;
    private readonly List<PdfToolItemViewModel> _allPdfTools = [];

    public string AppVersion => "v0.2.0";

    // Navegación
    [ObservableProperty]
    private string _activeSection = "Convertidor";

    public bool IsConverterSection => ActiveSection == "Convertidor";
    public bool IsPdfSection => ActiveSection == "SuitePdf";
    public bool IsWorkflowsSection => ActiveSection == "Flujos";
    public bool IsEnginesSection => ActiveSection == "Motores";
    public bool IsUpdatesSection => ActiveSection == "Actualizaciones";

    // Estado de lote
    public bool HasFiles => LoadedFiles.Count > 0;
    public bool HasNoFiles => LoadedFiles.Count == 0;

    [ObservableProperty]
    private string _enginesBadgeText = "0/11";

    // Barra superior slim de Rutas I/O
    [ObservableProperty]
    private string _defaultInputFolder = string.Empty;

    [ObservableProperty]
    private bool _watchFolderEnabled;

    public string WatchLedColor => WatchFolderEnabled ? "#4ADE80" : "#52524C";

    [ObservableProperty]
    private string _defaultOutputFolder = string.Empty;

    [ObservableProperty]
    private string _batchCustomOutputFolder = string.Empty;

    [ObservableProperty]
    private int _selectedOutputModeIndex; // 0 = FixedFolder, 1 = SameAsOriginal, 2 = BatchCustom

    [ObservableProperty]
    private int _selectedSubfolderModeIndex; // 0 = None, 1 = ByFormat, 2 = ByDate

    [ObservableProperty]
    private int _selectedCollisionPolicyIndex; // 0 = RenameSequential, 1 = Skip, 2 = Overwrite

    [ObservableProperty]
    private string _defaultTargetExtension = ".pdf";

    public string OutputModeBadge => SelectedOutputModeIndex switch
    {
        1 => "Junto al original",
        2 => "Carpeta del lote",
        _ => "Carpeta fija"
    };

    // Registro técnico plegado por defecto para no saturar la pantalla
    [ObservableProperty]
    private bool _isLogDrawerExpanded = false;

    [ObservableProperty]
    private string _statusBarMessage = "Recast listo · 100 % local · Originales protegidos";

    public ObservableCollection<InputFileItemViewModel> LoadedFiles { get; } = [];
    public ObservableCollection<string> ActivityLogs { get; } = [];
    public ObservableCollection<PdfCategoryFilterViewModel> PdfCategories { get; } = [];
    public ObservableCollection<PdfToolItemViewModel> FilteredPdfTools { get; } = [];

    public IReadOnlyList<string> QuickTargetExtensions { get; } =
    [
        ".pdf", ".mp4", ".mkv", ".mp3", ".flac", ".png", ".webp", ".avif", ".docx", ".md", ".json", ".yaml", ".csv", ".zip", ".7z"
    ];

    public EnginesViewModel EnginesVm { get; }
    public UpdatesViewModel UpdatesVm { get; }

    public MainWindowViewModel()
    {
        _settingsStore = new JsonSettingsStore();
        _settings = _settingsStore.Load();
        _outputResolver = new OutputPathResolver();
        _watchFolderService = new WatchFolderService();
        _engineDiscovery = new EngineDiscoveryService();
        _gitSelfUpdateService = new GitSelfUpdateService();

        EnginesVm = new EnginesViewModel(_engineDiscovery, AppendLog);
        EnginesVm.ScanCompleted += (_, _) => RefreshEngineBadges();

        UpdatesVm = new UpdatesViewModel(
            _gitSelfUpdateService,
            _settings,
            SaveSettings,
            AppendLog,
            hasActiveJobs: () => false,
            requestAppShutdown: RequestShutdown);

        LoadedFiles.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasFiles));
            OnPropertyChanged(nameof(HasNoFiles));
        };

        LoadSettingsIntoProperties();
        PopulatePdfCatalog();

        _watchFolderService.FileDetected += OnWatchFolderFileDetected;
        _watchFolderService.WatcherError += (_, err) => Dispatcher.UIThread.Post(() => AppendLog($"[Watch Folder] {err}"));

        if (WatchFolderEnabled && !string.IsNullOrWhiteSpace(DefaultInputFolder))
        {
            _watchFolderService.Start(DefaultInputFolder);
        }

        AppendLog($"[Sistema] Recast {AppVersion} iniciado (Estudio Grafito · .NET 10 + Avalonia 11).");
        _ = EnginesVm.ScanAsync();

        if (_settings.GitUpdate.CheckOnStartup)
        {
            _ = UpdatesVm.CheckUpdatesAsync();
        }
    }

    private void LoadSettingsIntoProperties()
    {
        DefaultInputFolder = _settings.DefaultInputFolder;
        WatchFolderEnabled = _settings.WatchFolderEnabled;
        DefaultOutputFolder = _settings.DefaultOutputFolder;
        SelectedOutputModeIndex = (int)_settings.OutputMode;
        SelectedSubfolderModeIndex = (int)_settings.SubfolderStrategy;
        SelectedCollisionPolicyIndex = (int)_settings.CollisionPolicy;
    }

    private void PopulatePdfCatalog()
    {
        string[] cats = ["Todas", "Organizar", "Optimizar", "A PDF", "Desde PDF", "Editar", "Seguridad"];
        foreach (var cat in cats)
        {
            PdfCategories.Add(new PdfCategoryFilterViewModel(cat, cat == "Todas"));
        }

        _allPdfTools.Add(new PdfToolItemViewModel("Organizar", "Unir PDF", "Combina varios PDF en el orden que elijas.", "qpdf", "Fase 3", "IconMerge"));
        _allPdfTools.Add(new PdfToolItemViewModel("Organizar", "Dividir PDF", "Separa por rangos, cada N páginas o páginas sueltas.", "qpdf", "Fase 3", "IconMerge"));
        _allPdfTools.Add(new PdfToolItemViewModel("Organizar", "Organizador visual", "Miniaturas drag & drop para reordenar, rotar o borrar.", "poppler", "Fase 3", "IconPdf"));
        _allPdfTools.Add(new PdfToolItemViewModel("Organizar", "Escaneo a PDF", "Recorte, enderezado y contraste desde fotos.", "magick", "Fase 3", "IconImage"));

        _allPdfTools.Add(new PdfToolItemViewModel("Optimizar", "Comprimir PDF", "3 niveles: extrema, equilibrada y alta calidad.", "ghostscript", "Fase 3", "IconCompress"));
        _allPdfTools.Add(new PdfToolItemViewModel("Optimizar", "Reparar PDF", "Reconstruye tablas XREF y recupera archivos dañados.", "qpdf", "Fase 3", "IconEngine"));
        _allPdfTools.Add(new PdfToolItemViewModel("Optimizar", "OCR PDF Local", "Convierte escaneos en texto buscable sin nube.", "tesseract", "Fase 3", "IconPdf"));

        _allPdfTools.Add(new PdfToolItemViewModel("A PDF", "Imágenes a PDF", "JPG, PNG, WEBP, TIFF, HEIC con márgenes y formato.", "magick", "Fase 4", "IconImage"));
        _allPdfTools.Add(new PdfToolItemViewModel("A PDF", "Office y HTML a PDF", "Word, PowerPoint, Excel y HTML a PDF local.", "libreoffice", "Fase 4", "IconPdf"));

        _allPdfTools.Add(new PdfToolItemViewModel("Desde PDF", "PDF a JPG / PNG", "Renderizado con DPI configurable o extraer imágenes.", "poppler", "Fase 4", "IconImage"));
        _allPdfTools.Add(new PdfToolItemViewModel("Desde PDF", "PDF a Word / PPT / Excel", "Exporta a DOCX, PPTX o extrae tablas a XLSX.", "libreoffice", "Fase 4", "IconConvert"));
        _allPdfTools.Add(new PdfToolItemViewModel("Desde PDF", "PDF/A y Markdown", "Archivado PDF/A o exportación limpia a .md.", "ghostscript", "Fase 4", "IconPdf"));

        _allPdfTools.Add(new PdfToolItemViewModel("Editar", "Rotar, Numerar y Marca de agua", "Rotación, numeración, marca de agua y recorte.", "qpdf", "Fase 5", "IconEdit"));
        _allPdfTools.Add(new PdfToolItemViewModel("Editar", "Editor y Formularios", "Anotaciones, texto, formas y rellenado de campos.", "poppler", "Fase 5", "IconEdit"));

        _allPdfTools.Add(new PdfToolItemViewModel("Seguridad", "Proteger y Desbloquear", "Cifrado AES-256 con permisos o quitar contraseña.", "qpdf", "Fase 5", "IconShield"));
        _allPdfTools.Add(new PdfToolItemViewModel("Seguridad", "Firmar, Censurar y Comparar", "Firma visual/.p12, censura real permanente y diff.", "qpdf", "Fase 5", "IconShield"));

        ApplyPdfFilter("Todas");
    }

    private void RefreshEngineBadges()
    {
        var installed = EnginesVm.Engines.Count(e => e.IsInstalled);
        EnginesBadgeText = $"{installed}/{EnginesVm.Engines.Count}";

        foreach (var tool in _allPdfTools)
        {
            tool.IsEngineReady = EnginesVm.IsEngineInstalled(tool.RequiredEngineId);
        }
    }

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

    partial void OnActiveSectionChanged(string value)
    {
        OnPropertyChanged(nameof(IsConverterSection));
        OnPropertyChanged(nameof(IsPdfSection));
        OnPropertyChanged(nameof(IsWorkflowsSection));
        OnPropertyChanged(nameof(IsEnginesSection));
        OnPropertyChanged(nameof(IsUpdatesSection));
    }

    partial void OnDefaultInputFolderChanged(string value)
    {
        _settings.DefaultInputFolder = value;
        SaveSettings();
        if (WatchFolderEnabled)
        {
            _watchFolderService.Start(value);
        }
    }

    partial void OnWatchFolderEnabledChanged(bool value)
    {
        _settings.WatchFolderEnabled = value;
        SaveSettings();
        OnPropertyChanged(nameof(WatchLedColor));

        if (value)
        {
            var started = _watchFolderService.Start(DefaultInputFolder);
            AppendLog(started
                ? $"[Watch Folder] Vigilando activamente: {DefaultInputFolder}"
                : $"[Watch Folder] No se pudo activar sobre: {DefaultInputFolder}");
            StatusBarMessage = started ? "Watch Folder activo" : "No se pudo activar Watch Folder";
        }
        else
        {
            _watchFolderService.Stop();
            AppendLog("[Watch Folder] Desactivado.");
            StatusBarMessage = "Watch Folder desactivado";
        }
    }

    partial void OnDefaultOutputFolderChanged(string value)
    {
        _settings.DefaultOutputFolder = value;
        SaveSettings();
        RecalculateAllOutputPreviews();
    }

    partial void OnBatchCustomOutputFolderChanged(string value) => RecalculateAllOutputPreviews();

    partial void OnSelectedOutputModeIndexChanged(int value)
    {
        _settings.OutputMode = (OutputDestinationMode)Math.Clamp(value, 0, 2);
        OnPropertyChanged(nameof(OutputModeBadge));
        SaveSettings();
        RecalculateAllOutputPreviews();
    }

    partial void OnSelectedSubfolderModeIndexChanged(int value)
    {
        _settings.SubfolderStrategy = (SubfolderMode)Math.Clamp(value, 0, 2);
        SaveSettings();
        RecalculateAllOutputPreviews();
    }

    partial void OnSelectedCollisionPolicyIndexChanged(int value)
    {
        _settings.CollisionPolicy = (CollisionPolicy)Math.Clamp(value, 0, 2);
        SaveSettings();
        RecalculateAllOutputPreviews();
    }

    partial void OnDefaultTargetExtensionChanged(string value)
    {
        foreach (var item in LoadedFiles)
        {
            item.TargetExtension = value;
        }

        RecalculateAllOutputPreviews();
    }

    [RelayCommand]
    private void SelectSection(string section)
    {
        ActiveSection = section;
    }

    [RelayCommand]
    private void ToggleLogDrawer()
    {
        IsLogDrawerExpanded = !IsLogDrawerExpanded;
    }

    [RelayCommand]
    public void LoadAllFromInputFolder()
    {
        if (string.IsNullOrWhiteSpace(DefaultInputFolder) || !Directory.Exists(DefaultInputFolder))
        {
            StatusBarMessage = "La carpeta de entrada configurada no existe todavía.";
            AppendLog($"[Entrada] Carpeta inexistente: {DefaultInputFolder}");
            return;
        }

        var files = Directory.EnumerateFiles(DefaultInputFolder, "*", SearchOption.TopDirectoryOnly).ToList();
        AddPaths(files);
        StatusBarMessage = files.Count > 0
            ? $"Cargados {files.Count} archivo(s) desde Entrada."
            : "La carpeta de entrada está vacía.";
    }

    [RelayCommand]
    private void ClearLoadedFiles()
    {
        LoadedFiles.Clear();
        StatusBarMessage = "Lista vaciada.";
    }

    [RelayCommand]
    private void RemoveFile(InputFileItemViewModel? item)
    {
        if (item is not null)
        {
            LoadedFiles.Remove(item);
        }
    }

    public void AddPaths(IEnumerable<string> paths)
    {
        var added = 0;
        foreach (var rawPath in paths)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) continue;

            if (Directory.Exists(rawPath))
            {
                try
                {
                    foreach (var nested in Directory.EnumerateFiles(rawPath, "*", SearchOption.AllDirectories))
                    {
                        if (TryAddSingleFile(nested)) added++;
                    }
                }
                catch (Exception ex)
                {
                    AppendLog($"[Entrada] Error leyendo carpeta '{rawPath}': {ex.Message}");
                }
            }
            else if (File.Exists(rawPath))
            {
                if (TryAddSingleFile(rawPath)) added++;
            }
        }

        if (added > 0)
        {
            RecalculateAllOutputPreviews();
            StatusBarMessage = $"{LoadedFiles.Count} archivo(s) listos en el lote.";
            AppendLog($"[Entrada] Añadidos {added} archivo(s) al lote.");
        }
    }

    private bool TryAddSingleFile(string filePath)
    {
        if (LoadedFiles.Any(f => WindowsPathHelper.AreSamePath(f.FullPath, filePath)))
        {
            return false;
        }

        LoadedFiles.Add(new InputFileItemViewModel(filePath, DefaultTargetExtension));
        return true;
    }

    private void OnWatchFolderFileDetected(object? sender, string fullPath)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (TryAddSingleFile(fullPath))
            {
                RecalculateAllOutputPreviews();
                AppendLog($"[Watch Folder] Detectado: {Path.GetFileName(fullPath)}");
                StatusBarMessage = $"Watch Folder añadió: {Path.GetFileName(fullPath)}";
            }
        });
    }

    public void RecalculateAllOutputPreviews()
    {
        var routing = new OutputRoutingOptions(
            DefaultOutputFolder,
            (OutputDestinationMode)Math.Clamp(SelectedOutputModeIndex, 0, 2),
            (SubfolderMode)Math.Clamp(SelectedSubfolderModeIndex, 0, 2),
            (CollisionPolicy)Math.Clamp(SelectedCollisionPolicyIndex, 0, 2));

        foreach (var item in LoadedFiles)
        {
            var resolved = _outputResolver.ResolveOutputPath(
                item.FullPath,
                item.TargetExtension,
                routing,
                BatchCustomOutputFolder);

            item.ResolvedOutputPreview = resolved.DisplayPath;
            item.RoutingBadge = resolved.Skipped
                ? "Omitir"
                : resolved.ProtectedOriginal
                    ? "Protegido"
                    : resolved.WasRenamed
                        ? "Renombrado"
                        : "Listo";
        }
    }

    public void AppendLog(string line)
    {
        var timestamped = $"[{DateTime.Now:HH:mm:ss}] {line}";
        if (Dispatcher.UIThread.CheckAccess())
        {
            ActivityLogs.Add(timestamped);
        }
        else
        {
            Dispatcher.UIThread.Post(() => ActivityLogs.Add(timestamped));
        }
    }

    private void SaveSettings()
    {
        try
        {
            _settingsStore.Save(_settings);
        }
        catch
        {
            // Keep UI responsive.
        }
    }

    private static void RequestShutdown()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.Shutdown();
            }
        });
    }

    public void Dispose()
    {
        _watchFolderService.Dispose();
    }
}
