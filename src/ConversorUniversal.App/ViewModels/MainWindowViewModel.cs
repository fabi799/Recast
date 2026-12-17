using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConversorUniversal.App.Themes;
using ConversorUniversal.Core.Converters;
using ConversorUniversal.Core.Detection;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Queue;
using ConversorUniversal.Core.Settings;
using ConversorUniversal.Core.Themes;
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

public sealed partial class ThemeOptionViewModel : ViewModelBase
{
    public AppThemeDefinition Definition { get; }
    public string Id => Definition.Id;
    public string DisplayName => Definition.DisplayName;
    public string Inspiration => Definition.Inspiration;
    public string ModeLabel => Definition.ModeLabel;
    public string BgCanvas => Definition.BgCanvas;
    public string BgSurface => Definition.BgSurface;
    public string Accent => Definition.Accent;

    [ObservableProperty]
    private bool _isSelected;

    public ThemeOptionViewModel(AppThemeDefinition definition, bool isSelected)
    {
        Definition = definition;
        _isSelected = isSelected;
    }
}

public sealed partial class MainWindowViewModel : ViewModelBase, IDisposable
{
    private readonly AppRuntimeEnvironment _runtimeEnv;
    private readonly JsonSettingsStore _settingsStore;
    private readonly AppSettings _settings;
    private readonly OutputPathResolver _outputResolver;
    private readonly WatchFolderService _watchFolderService;
    private readonly EngineDiscoveryService _engineDiscovery;
    private readonly GitSelfUpdateService _gitSelfUpdateService;
    private readonly FormatDetector _formatDetector;
    private readonly UniversalConversionRouter _conversionRouter;
    private readonly ConversionQueueManager _queueManager;
    private readonly List<PdfToolItemViewModel> _allPdfTools = [];

    public string AppVersion => AppVersionInfo.CurrentTag;
    public string ExecutionModeBadge => _runtimeEnv.IsPortable ? "Portable" : "Instalado";

    [ObservableProperty]
    private string _selectedThemeId = ThemeCatalog.DefaultThemeId;

    [ObservableProperty]
    private string _selectedThemeName = "Estudio Grafito";

    [ObservableProperty]
    private bool _showOnboarding;

    // Navegación
    [ObservableProperty]
    private string _activeSection = "Convertidor";

    public bool IsConverterSection => ActiveSection == "Convertidor";
    public bool IsPdfSection => ActiveSection == "SuitePdf";
    public bool IsNotesSection => ActiveSection == "Apuntes";
    public bool IsWorkflowsSection => ActiveSection == "Flujos";
    public bool IsEnginesSection => ActiveSection == "Motores";
    public bool IsUpdatesSection => ActiveSection == "Actualizaciones";

    // Estado de lote y cola concurrente
    public bool HasFiles => LoadedFiles.Count > 0;
    public bool HasNoFiles => LoadedFiles.Count == 0;
    public bool CanStartConversion => HasFiles && !IsConverting && LoadedFiles.Any(f => f.HasCompatibleTargets);

    [ObservableProperty]
    private bool _isConverting;

    [ObservableProperty]
    private bool _isQueuePaused;

    public string PauseResumeLabel => IsQueuePaused ? "Reanudar" : "Pausar";

    [ObservableProperty]
    private double _globalProgressPercent;

    [ObservableProperty]
    private string _enginesBadgeText = "0/11";

    // Opciones de conversión (compactas en Flyout)
    [ObservableProperty]
    private bool _videoRemuxCopy;

    [ObservableProperty]
    private int _imageQuality = 90;

    [ObservableProperty]
    private int _audioBitrateKbps = 192;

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
    private int _selectedOutputModeIndex;

    [ObservableProperty]
    private int _selectedSubfolderModeIndex;

    [ObservableProperty]
    private int _selectedCollisionPolicyIndex;

    [ObservableProperty]
    private string? _selectedBatchTargetExtension;

    public string OutputModeBadge => SelectedOutputModeIndex switch
    {
        1 => "Junto al original",
        2 => "Carpeta del lote",
        _ => "Carpeta fija"
    };

    // Registro técnico plegado por defecto
    [ObservableProperty]
    private bool _isLogDrawerExpanded = false;

    [ObservableProperty]
    private string _statusBarMessage = "Recast listo · 100 % local · Verificador de compatibilidad activo";

    public ObservableCollection<InputFileItemViewModel> LoadedFiles { get; } = [];
    public ObservableCollection<string> BatchAvailableTargets { get; } = [];
    public ObservableCollection<string> ActivityLogs { get; } = [];
    public ObservableCollection<PdfCategoryFilterViewModel> PdfCategories { get; } = [];
    public ObservableCollection<PdfToolItemViewModel> FilteredPdfTools { get; } = [];
    public ObservableCollection<ThemeOptionViewModel> AvailableThemes { get; } = [];

    public EnginesViewModel EnginesVm { get; }
    public UpdatesViewModel UpdatesVm { get; }
    public PdfSuiteViewModel PdfSuiteVm { get; }
    public NotesToMarkdownViewModel NotesVm { get; }
    public WorkflowsViewModel WorkflowsVm { get; }

    public event EventHandler<string>? RequestOpenFileLocation;

    public MainWindowViewModel()
    {
        _runtimeEnv = AppRuntimeEnvironment.CreateDefault();
        _settingsStore = new JsonSettingsStore(runtimeEnv: _runtimeEnv);
        _settings = _settingsStore.Load();
        _outputResolver = new OutputPathResolver();
        _watchFolderService = new WatchFolderService();
        _engineDiscovery = new EngineDiscoveryService(runtimeEnv: _runtimeEnv);
        _gitSelfUpdateService = new GitSelfUpdateService(runtimeEnv: _runtimeEnv);
        _formatDetector = new FormatDetector();
        _conversionRouter = new UniversalConversionRouter(_formatDetector, _outputResolver, _engineDiscovery);
        _queueManager = new ConversionQueueManager(_conversionRouter, _settings.MaxConcurrency);

        _queueManager.JobUpdated += OnQueueJobUpdated;
        _queueManager.QueueStateChanged += OnQueueStateChanged;

        EnginesVm = new EnginesViewModel(_engineDiscovery, AppendLog);
        PdfSuiteVm = new PdfSuiteViewModel(
            _engineDiscovery,
            _outputResolver,
            getRouting: BuildCurrentRoutingOptions,
            getBatchFolder: () => BatchCustomOutputFolder,
            appendLog: AppendLog,
            openFileLocation: path => RequestOpenFileLocation?.Invoke(this, path));

        NotesVm = new NotesToMarkdownViewModel(
            _engineDiscovery,
            _outputResolver,
            getRouting: BuildCurrentRoutingOptions,
            getBatchFolder: () => BatchCustomOutputFolder,
            getDefaultInputFolder: () => DefaultInputFolder,
            installEngineById: async engineId =>
            {
                var item = EnginesVm.Engines.FirstOrDefault(e => e.Id.Equals(engineId, StringComparison.OrdinalIgnoreCase));
                if (item is not null)
                {
                    await EnginesVm.InstallEngineCommand.ExecuteAsync(item);
                }
            },
            appendLog: AppendLog,
            openFileLocation: path => RequestOpenFileLocation?.Invoke(this, path));

        WorkflowsVm = new WorkflowsViewModel(
            _runtimeEnv,
            _engineDiscovery,
            _outputResolver,
            _formatDetector,
            _conversionRouter,
            _settings,
            SaveSettings,
            getRouting: BuildCurrentRoutingOptions,
            getBatchFolder: () => BatchCustomOutputFolder,
            getDefaultInputFolder: () => DefaultInputFolder,
            installEngineById: async engineId =>
            {
                var item = EnginesVm.Engines.FirstOrDefault(e => e.Id.Equals(engineId, StringComparison.OrdinalIgnoreCase));
                if (item is not null)
                {
                    await EnginesVm.InstallEngineCommand.ExecuteAsync(item);
                }
            },
            appendLog: AppendLog,
            openFileLocation: path => RequestOpenFileLocation?.Invoke(this, path));

        EnginesVm.ScanCompleted += (_, _) =>
        {
            RefreshEngineBadges();
            PdfSuiteVm.RefreshEngineReadiness(EnginesVm.IsEngineInstalled);
            _ = WorkflowsVm.ValidateCurrentAsync();
            if (!_settings.OnboardingCompleted && EnginesVm.HasMissingEssentialEngines)
            {
                ShowOnboarding = true;
            }
        };

        UpdatesVm = new UpdatesViewModel(
            _gitSelfUpdateService,
            _settings,
            SaveSettings,
            AppendLog,
            hasActiveJobs: () => _queueManager.HasActiveJobs,
            requestAppShutdown: RequestShutdown);

        LoadedFiles.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasFiles));
            OnPropertyChanged(nameof(HasNoFiles));
            OnPropertyChanged(nameof(CanStartConversion));
            RefreshBatchAvailableTargets();
        };

        LoadSettingsIntoProperties();
        PopulateThemes();
        PopulatePdfCatalog();

        _watchFolderService.FileDetected += OnWatchFolderFileDetected;
        _watchFolderService.WatcherError += (_, err) => Dispatcher.UIThread.Post(() => AppendLog($"[Watch Folder] {err}"));

        if (WatchFolderEnabled && !string.IsNullOrWhiteSpace(DefaultInputFolder))
        {
            _watchFolderService.Start(DefaultInputFolder);
        }

        AppendLog($"[Sistema] Recast {AppVersion} iniciado (Modo {ExecutionModeBadge} · Detección por firma + Verificador + Cola concurrente).");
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

    private void PopulateThemes()
    {
        var active = ThemeCatalog.GetById(_settings.ThemeId);
        SelectedThemeId = active.Id;
        SelectedThemeName = active.DisplayName;

        AvailableThemes.Clear();
        foreach (var theme in ThemeCatalog.All)
        {
            AvailableThemes.Add(new ThemeOptionViewModel(theme, theme.Id == active.Id));
        }
    }

    [RelayCommand]
    private void SelectTheme(ThemeOptionViewModel? option)
    {
        if (option is null) return;

        ThemeManager.ApplyTheme(option.Id);
        SelectedThemeId = option.Id;
        SelectedThemeName = option.DisplayName;
        _settings.ThemeId = option.Id;
        SaveSettings();

        foreach (var item in AvailableThemes)
        {
            item.IsSelected = ReferenceEquals(item, option);
        }

        StatusBarMessage = $"Tema aplicado: {option.DisplayName} ({option.ModeLabel})";
        AppendLog($"[Tema] Cambiado a '{option.DisplayName}' ({option.Inspiration}).");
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

    private void RefreshBatchAvailableTargets()
    {
        var union = LoadedFiles
            .SelectMany(f => f.CompatibleExtensions)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        BatchAvailableTargets.Clear();
        foreach (var ext in union)
        {
            BatchAvailableTargets.Add(ext);
        }

        if (SelectedBatchTargetExtension is not null && !union.Contains(SelectedBatchTargetExtension, StringComparer.OrdinalIgnoreCase))
        {
            SelectedBatchTargetExtension = null;
        }
    }

    partial void OnSelectedBatchTargetExtensionChanged(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;

        var updated = 0;
        var skippedIncompatible = 0;
        foreach (var item in LoadedFiles)
        {
            if (item.SupportsTarget(value))
            {
                item.TargetExtension = value;
                updated++;
            }
            else
            {
                skippedIncompatible++;
            }
        }

        if (updated > 0)
        {
            StatusBarMessage = skippedIncompatible > 0
                ? $"Aplicado {value.ToUpperInvariant()} a {updated} archivo(s) compatibles ({skippedIncompatible} omitidos por incompatibilidad)."
                : $"Aplicado {value.ToUpperInvariant()} a {updated} archivo(s).";
        }
    }

    partial void OnIsConvertingChanged(bool value) => OnPropertyChanged(nameof(CanStartConversion));
    partial void OnIsQueuePausedChanged(bool value) => OnPropertyChanged(nameof(PauseResumeLabel));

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
        OnPropertyChanged(nameof(IsNotesSection));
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

    [RelayCommand]
    private void SelectSection(string section) => ActiveSection = section;

    [RelayCommand]
    private void OpenOnboarding() => ShowOnboarding = true;

    [RelayCommand]
    private void DismissOnboarding()
    {
        ShowOnboarding = false;
        _settings.OnboardingCompleted = true;
        SaveSettings();
        StatusBarMessage = "Recast listo · Puedes instalar motores bajo demanda desde la pestaña Motores.";
    }

    [RelayCommand]
    private async Task InstallEssentialPackAsync()
    {
        await EnginesVm.InstallPackAsync(EnginePack.Essential);
        _settings.OnboardingCompleted = true;
        SaveSettings();
        ShowOnboarding = false;
    }

    [RelayCommand]
    private async Task InstallFullPackAsync()
    {
        await EnginesVm.InstallPackAsync(EnginePack.Full);
        _settings.OnboardingCompleted = true;
        SaveSettings();
        ShowOnboarding = false;
    }

    [RelayCommand]
    private void ToggleLogDrawer() => IsLogDrawerExpanded = !IsLogDrawerExpanded;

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
        if (IsConverting) return;
        LoadedFiles.Clear();
        GlobalProgressPercent = 0;
        StatusBarMessage = "Lista vaciada.";
    }

    [RelayCommand]
    private void RemoveFile(InputFileItemViewModel? item)
    {
        if (item is not null && !IsConverting)
        {
            LoadedFiles.Remove(item);
        }
    }

    [RelayCommand]
    private async Task StartConversionAsync()
    {
        if (!CanStartConversion) return;

        var candidates = LoadedFiles.Where(f => f.HasCompatibleTargets && !string.IsNullOrWhiteSpace(f.TargetExtension)).ToList();
        if (candidates.Count == 0)
        {
            StatusBarMessage = "No hay archivos con formato de destino compatible seleccionado.";
            return;
        }

        IsConverting = true;
        IsQueuePaused = false;
        GlobalProgressPercent = 0;

        var routing = new OutputRoutingOptions(
            DefaultOutputFolder,
            (OutputDestinationMode)Math.Clamp(SelectedOutputModeIndex, 0, 2),
            (SubfolderMode)Math.Clamp(SelectedSubfolderModeIndex, 0, 2),
            (CollisionPolicy)Math.Clamp(SelectedCollisionPolicyIndex, 0, 2));

        var convOpts = new ConversionOptions(
            VideoRemuxCopy: VideoRemuxCopy,
            ImageQuality: Math.Clamp(ImageQuality, 10, 100),
            AudioBitrateKbps: Math.Clamp(AudioBitrateKbps, 64, 512));

        var requests = candidates.Select(item => new ConversionJobRequest(
            item.JobId,
            item.FullPath,
            item.DetectedInfo,
            item.TargetExtension,
            convOpts)).ToList();

        AppendLog($"[Cola] Iniciando conversión de {requests.Count} archivo(s) (concurrencia: {_settings.MaxConcurrency})...");
        StatusBarMessage = $"Convirtiendo {requests.Count} archivo(s)…";

        try
        {
            var results = await _queueManager.RunBatchAsync(requests, routing, BatchCustomOutputFolder);
            var ok = results.Count(r => r.Status == JobStatus.Completed);
            var skipped = results.Count(r => r.Status == JobStatus.Skipped);
            var failed = results.Count(r => r.Status == JobStatus.Failed);
            var cancelled = results.Count(r => r.Status == JobStatus.Cancelled);

            StatusBarMessage = $"Finalizado: {ok} convertidos" +
                               (skipped > 0 ? $", {skipped} omitidos" : "") +
                               (failed > 0 ? $", {failed} con error" : "") +
                               (cancelled > 0 ? $", {cancelled} cancelados" : "") + ".";
            AppendLog($"[Cola] {StatusBarMessage}");
            RecalculateAllOutputPreviews();
        }
        finally
        {
            IsConverting = false;
            IsQueuePaused = false;
        }
    }

    [RelayCommand]
    private void PauseResumeQueue()
    {
        if (!IsConverting) return;
        if (_queueManager.IsPaused)
        {
            _queueManager.Resume();
            IsQueuePaused = false;
            StatusBarMessage = "Cola reanudada.";
            AppendLog("[Cola] Reanudada.");
        }
        else
        {
            _queueManager.Pause();
            IsQueuePaused = true;
            StatusBarMessage = "Cola en pausa.";
            AppendLog("[Cola] Pausada.");
        }
    }

    [RelayCommand]
    private void CancelAll()
    {
        if (!IsConverting) return;
        _queueManager.CancelAll();
        StatusBarMessage = "Cancelando trabajos activos…";
        AppendLog("[Cola] Cancelación solicitada por el usuario.");
    }

    [RelayCommand]
    private void OpenItemOutputFolder(InputFileItemViewModel? item)
    {
        if (item is null) return;
        var target = !string.IsNullOrWhiteSpace(item.OutputFilePath) ? item.OutputFilePath : item.ResolvedOutputPreview;
        if (!string.IsNullOrWhiteSpace(target))
        {
            RequestOpenFileLocation?.Invoke(this, target);
        }
    }

    [RelayCommand]
    private void InspectItemLog(InputFileItemViewModel? item)
    {
        if (item is null) return;
        IsLogDrawerExpanded = true;
        AppendLog($"--- Detalle de {item.FileName} ({item.ExtensionBadge} → {item.TargetExtension}) ---");
        if (!string.IsNullOrWhiteSpace(item.ExecutedCommand))
        {
            AppendLog($"$ {item.ExecutedCommand}");
        }

        if (!string.IsNullOrWhiteSpace(item.TechnicalLog))
        {
            AppendLog(item.TechnicalLog);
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
            StatusBarMessage = $"{LoadedFiles.Count} archivo(s) listos · formatos verificados por firma.";
            AppendLog($"[Entrada] Añadidos {added} archivo(s) con verificación de compatibilidad.");
        }
    }

    private bool TryAddSingleFile(string filePath)
    {
        if (LoadedFiles.Any(f => WindowsPathHelper.AreSamePath(f.FullPath, filePath)))
        {
            return false;
        }

        var detected = _formatDetector.Detect(filePath);
        var compatible = FormatCompatibilityRegistry.GetCompatibleTargets(detected);
        var defaultTarget = FormatCompatibilityRegistry.GetDefaultTarget(detected);

        var item = new InputFileItemViewModel(
            filePath,
            detected,
            compatible,
            defaultTarget,
            onTargetChanged: RecalculateSingleOutputPreview);

        LoadedFiles.Add(item);

        if (detected.ExtensionMismatch)
        {
            AppendLog($"[Detección] '{Path.GetFileName(filePath)}' tiene firma real {detected.DisplayLabel} ({detected.MimeType}).");
        }

        return true;
    }

    private void OnWatchFolderFileDetected(object? sender, string fullPath)
    {
        if (!string.IsNullOrWhiteSpace(_settings.WatchFolderWorkflowId))
        {
            var wfId = _settings.WatchFolderWorkflowId;
            _ = WorkflowsVm.RunWorkflowOnFilesAsync(wfId, [fullPath]);
            return;
        }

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

    private void OnQueueJobUpdated(object? sender, ConversionJobRecord record)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var item = LoadedFiles.FirstOrDefault(f => f.JobId == record.Id);
            item?.ApplyJobUpdate(record);

            if (record.Status is JobStatus.Completed or JobStatus.Failed)
            {
                var tag = record.Status == JobStatus.Completed ? "OK" : "ERROR";
                AppendLog($"[{tag}] {Path.GetFileName(record.SourcePath)} → {record.TargetExtension}: {record.Message}");
            }
        });
    }

    private void OnQueueStateChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            GlobalProgressPercent = _queueManager.GlobalProgressPercent;
        });
    }

    public void RecalculateAllOutputPreviews()
    {
        foreach (var item in LoadedFiles)
        {
            RecalculateSingleOutputPreview(item);
        }
    }

    private OutputRoutingOptions BuildCurrentRoutingOptions() => new(
        DefaultOutputFolder,
        (OutputDestinationMode)Math.Clamp(SelectedOutputModeIndex, 0, 2),
        (SubfolderMode)Math.Clamp(SelectedSubfolderModeIndex, 0, 2),
        (CollisionPolicy)Math.Clamp(SelectedCollisionPolicyIndex, 0, 2));

    private void RecalculateSingleOutputPreview(InputFileItemViewModel item)
    {
        if (string.IsNullOrWhiteSpace(item.TargetExtension))
        {
            item.ResolvedOutputPreview = "Sin formato destino compatible";
            return;
        }

        var routing = new OutputRoutingOptions(
            DefaultOutputFolder,
            (OutputDestinationMode)Math.Clamp(SelectedOutputModeIndex, 0, 2),
            (SubfolderMode)Math.Clamp(SelectedSubfolderModeIndex, 0, 2),
            (CollisionPolicy)Math.Clamp(SelectedCollisionPolicyIndex, 0, 2));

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
        _queueManager.Dispose();
        PdfSuiteVm.Dispose();
        NotesVm.Dispose();
        WorkflowsVm.Dispose();
        ProcessRunner.KillAllActiveProcesses();
    }
}
