using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Settings;
using ConversorUniversal.Core.Updates;

namespace ConversorUniversal.App.ViewModels;

public sealed record PdfToolBlueprint(
    string Category,
    string Name,
    string Description,
    string RequiredEngineId,
    string TargetPhase);

public sealed partial class MainWindowViewModel : ViewModelBase, IDisposable
{
    private readonly JsonSettingsStore _settingsStore;
    private readonly AppSettings _settings;
    private readonly OutputPathResolver _outputResolver;
    private readonly WatchFolderService _watchFolderService;
    private readonly EngineDiscoveryService _engineDiscovery;
    private readonly GitSelfUpdateService _gitSelfUpdateService;

    public string AppVersion => "v0.2.0";

    // Navegación
    [ObservableProperty]
    private string _activeSection = "Convertidor";

    public bool IsConverterSection => ActiveSection == "Convertidor";
    public bool IsPdfSection => ActiveSection == "SuitePdf";
    public bool IsWorkflowsSection => ActiveSection == "Flujos";
    public bool IsEnginesSection => ActiveSection == "Motores";
    public bool IsUpdatesSection => ActiveSection == "Actualizaciones";

    // Barra superior persistente de Rutas I/O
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

    // Inspector y Log técnico plegable
    [ObservableProperty]
    private bool _isLogDrawerExpanded = true;

    [ObservableProperty]
    private string _statusBarMessage = "Estudio Grafito listo · 100 % local · Política anticolisión segura activa.";

    public ObservableCollection<InputFileItemViewModel> LoadedFiles { get; } = [];
    public ObservableCollection<string> ActivityLogs { get; } = [];
    public ObservableCollection<PdfToolBlueprint> PdfTools { get; } = [];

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
        UpdatesVm = new UpdatesViewModel(
            _gitSelfUpdateService,
            _settings,
            SaveSettings,
            AppendLog,
            hasActiveJobs: () => false,
            requestAppShutdown: RequestShutdown);

        LoadSettingsIntoProperties();
        PopulatePdfCatalog();

        _watchFolderService.FileDetected += OnWatchFolderFileDetected;
        _watchFolderService.WatcherError += (_, err) => Dispatcher.UIThread.Post(() => AppendLog($"[Watch Folder] {err}"));

        if (WatchFolderEnabled && !string.IsNullOrWhiteSpace(DefaultInputFolder))
        {
            _watchFolderService.Start(DefaultInputFolder);
        }

        AppendLog($"[Sistema] Conversor Universal {AppVersion} iniciado (Estudio Grafito · .NET 10 + Avalonia 11).");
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
        PdfTools.Add(new PdfToolBlueprint("Organizar", "Unir PDF", "Combinar varios PDF reordenándolos antes de fusionar.", "qpdf", "Fase 3"));
        PdfTools.Add(new PdfToolBlueprint("Organizar", "Dividir PDF", "Separar por rangos, cada N páginas o páginas sueltas.", "qpdf", "Fase 3"));
        PdfTools.Add(new PdfToolBlueprint("Organizar", "Organizador visual", "Cuadrícula de miniaturas drag & drop para reordenar, rotar o borrar.", "poppler", "Fase 3"));
        PdfTools.Add(new PdfToolBlueprint("Organizar", "Escaneo / Fotos a PDF", "Recorte, enderezado y mejora de contraste a PDF.", "magick", "Fase 3"));

        PdfTools.Add(new PdfToolBlueprint("Optimizar", "Comprimir PDF", "3 niveles: compresión extrema, equilibrada y alta calidad.", "ghostscript", "Fase 3"));
        PdfTools.Add(new PdfToolBlueprint("Optimizar", "Reparar PDF", "Reconstrucción de tablas XREF y recuperación de PDFs dañados.", "qpdf", "Fase 3"));
        PdfTools.Add(new PdfToolBlueprint("Optimizar", "OCR PDF Local", "Reconocimiento óptico de texto multilingüe 100 % offline.", "tesseract", "Fase 3"));

        PdfTools.Add(new PdfToolBlueprint("Convertir a PDF", "Imágenes a PDF", "JPG, PNG, WEBP, TIFF, HEIC con tamaño de página y márgenes.", "magick", "Fase 4"));
        PdfTools.Add(new PdfToolBlueprint("Convertir a PDF", "Office y HTML a PDF", "DOCX/ODT, PPTX/ODP, XLSX/ODS y HTML a PDF.", "libreoffice", "Fase 4"));

        PdfTools.Add(new PdfToolBlueprint("Convertir desde PDF", "PDF a JPG/PNG", "Renderizado con DPI configurable o extracción de imágenes incrustadas.", "poppler", "Fase 4"));
        PdfTools.Add(new PdfToolBlueprint("Convertir desde PDF", "PDF a Word / PPT / Excel", "Conversión a DOCX, PPTX y extracción de tablas a XLSX.", "libreoffice", "Fase 4"));
        PdfTools.Add(new PdfToolBlueprint("Convertir desde PDF", "PDF a PDF/A y Markdown", "Archivado PDF/A y exportación limpia a .md.", "ghostscript", "Fase 4"));

        PdfTools.Add(new PdfToolBlueprint("Editar", "Rotar, Numerar y Marca de agua", "Rotación por página, numeración, marca de agua texto/imagen y recorte.", "qpdf", "Fase 5"));
        PdfTools.Add(new PdfToolBlueprint("Editar", "Editor básico y Formularios", "Añadir texto, formas, anotaciones y rellenar campos interactivos.", "poppler", "Fase 5"));

        PdfTools.Add(new PdfToolBlueprint("Seguridad", "Proteger y Desbloquear", "Cifrado AES-256 con permisos y eliminación de contraseña conocida.", "qpdf", "Fase 5"));
        PdfTools.Add(new PdfToolBlueprint("Seguridad", "Firmar, Censurar y Comparar", "Firma visual + certificado .p12/.pfx, censura permanente real y diff.", "qpdf", "Fase 5"));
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
        }
        else
        {
            _watchFolderService.Stop();
            AppendLog("[Watch Folder] Desactivado.");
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
            StatusBarMessage = $"La carpeta de entrada no existe todavía: {DefaultInputFolder}";
            AppendLog($"[Entrada] Carpeta inexistente: {DefaultInputFolder}");
            return;
        }

        var files = Directory.EnumerateFiles(DefaultInputFolder, "*", SearchOption.TopDirectoryOnly).ToList();
        AddPaths(files);
        StatusBarMessage = $"Cargados {files.Count} archivo(s) desde la carpeta de entrada.";
    }

    [RelayCommand]
    private void ClearLoadedFiles()
    {
        LoadedFiles.Clear();
        StatusBarMessage = "Lista de archivos vaciada.";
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
            StatusBarMessage = $"{added} archivo(s) añadidos ({LoadedFiles.Count} en lista).";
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
                AppendLog($"[Watch Folder] Nuevo archivo detectado: {Path.GetFileName(fullPath)}");
                StatusBarMessage = $"Watch Folder detectó: {Path.GetFileName(fullPath)}";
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
                ? "Omitir (existe)"
                : resolved.ProtectedOriginal
                    ? "Original protegido"
                    : resolved.WasRenamed
                        ? "Renombrado seguro"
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
            // Keep UI responsive even if disk is temporarily busy.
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
