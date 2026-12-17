using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.NotesToMarkdown;
using ConversorUniversal.Core.Paths;

namespace ConversorUniversal.App.ViewModels;

public sealed class NotesFileItemViewModel
{
    public string FullPath { get; }
    public string FileName => Path.GetFileName(FullPath);
    public string ExtensionBadge => Path.GetExtension(FullPath).TrimStart('.').ToUpperInvariant();

    public NotesFileItemViewModel(string fullPath)
    {
        FullPath = fullPath;
    }
}

public sealed partial class NotesToMarkdownViewModel : ViewModelBase, IDisposable
{
    private readonly EngineDiscoveryService _discovery;
    private readonly INotesToMarkdownService _service;
    private readonly LocalVisionClient _visionClient;
    private readonly Func<OutputRoutingOptions> _getRouting;
    private readonly Func<string?> _getBatchFolder;
    private readonly Func<string> _getDefaultInputFolder;
    private readonly Func<string, Task> _installEngineById;
    private readonly Action<string> _appendLog;
    private readonly Action<string> _openFileLocation;

    private CancellationTokenSource? _cts;
    private string? _lastOutputPath;

    public ObservableCollection<NotesFileItemViewModel> Files { get; } = [];
    public ObservableCollection<string> Warnings { get; } = [];
    public ObservableCollection<string> MissingEngines { get; } = [];
    public ObservableCollection<string> DiscoveredVisionModels { get; } = [];

    public IReadOnlyList<string> OcrLanguagePresets { get; } =
        ["spa", "cat", "spa+cat", "eng", "spa+eng", "cat+eng", "fra", "deu", "por", "ita"];

    public IReadOnlyList<string> TokenChunkPresets { get; } =
        ["Sin dividir", "4 000 tokens", "8 000 tokens", "16 000 tokens", "32 000 tokens"];

    public IReadOnlyList<string> VisionImageDimensionPresets { get; } =
        ["1024 px", "1600 px (Recomendado)", "2048 px"];

    // Modo PDF: 0 = AutoHybrid, 1 = NativeTextOnly, 2 = ForceOcrAllPages
    [ObservableProperty] private int _selectedPdfStrategyIndex = 0;

    // Idioma OCR + PSM (0 = Auto 3, 1 = Bloque uniforme 6)
    [ObservableProperty] private string _selectedOcrLanguage = "spa";
    [ObservableProperty] private string _customOcrLanguage = string.Empty;
    [ObservableProperty] private int _selectedOcrPsmIndex = 0;

    // Preprocesado y limpieza IA
    [ObservableProperty] private bool _enhanceNotePhotos = true;
    [ObservableProperty] private bool _cleanOcrNoise = true;
    [ObservableProperty] private bool _removeRepeatedHeadersAndFooters = true;
    [ObservableProperty] private bool _fixHyphenatedLineBreaks = true;
    [ObservableProperty] private bool _reflowBrokenParagraphs = true;
    [ObservableProperty] private bool _includePageMarkers = true;
    [ObservableProperty] private bool _includeYamlFrontmatter = true;

    // Salida y chunking
    // 0 = Un .md por archivo, 1 = Unificar en 1 .md
    [ObservableProperty] private int _selectedOutputModeIndex = 0;
    [ObservableProperty] private string _combinedTitle = string.Empty;
    [ObservableProperty] private int _selectedTokenChunkIndex = 0;

    public bool IsCombinedOutputMode => SelectedOutputModeIndex == 1;

    // Visión Local (localhost — desactivado por defecto, cero tráfico automático)
    [ObservableProperty] private bool _localVisionEnabled = false;
    [ObservableProperty] private string _localVisionBaseUrl = "http://127.0.0.1:1234/v1";
    [ObservableProperty] private string _localVisionModel = string.Empty;
    [ObservableProperty] private string _localVisionApiKey = string.Empty;
    [ObservableProperty] private int _selectedVisionDimIndex = 1; // 1600 px
    [ObservableProperty] private int _localVisionMaxTokens = 2048;
    [ObservableProperty] private int _localVisionTimeoutSeconds = 180;
    [ObservableProperty] private bool _fallbackToTesseractOnVisionError = false;
    [ObservableProperty] private bool _isProbingVision;
    [ObservableProperty] private string _localVisionStatusMessage = "Desactivado por defecto · solo conexiones localhost (127.0.0.1 / ::1).";

    // Estado de ejecución y previsualización
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _statusMessage = "Añade apuntes (PDF, fotos o DOCX/PPTX) y pulsa «Convertir a Markdown».";
    [ObservableProperty] private string _previewMarkdown = string.Empty;
    [ObservableProperty] private string _metricsSummary = "~0 palabras · ~0 tokens";
    [ObservableProperty] private bool _hasLastOutput;
    [ObservableProperty] private bool _hasWarnings;
    [ObservableProperty] private bool _hasMissingOcrLanguages;
    [ObservableProperty] private string _missingOcrLanguagesText = string.Empty;
    [ObservableProperty] private string _missingOcrLanguagesBanner = string.Empty;
    [ObservableProperty] private string _copyButtonLabel = "Copiar Markdown";

    public bool HasFiles => Files.Count > 0;
    public bool CanRun => HasFiles && !IsBusy;
    public bool HasPreview => !string.IsNullOrWhiteSpace(PreviewMarkdown);
    public bool CanClear => (HasFiles || HasPreview || HasLastOutput || HasWarnings) && !IsBusy;
    public bool HasMissingEngines => MissingEngines.Count > 0;

    public NotesToMarkdownViewModel(
        EngineDiscoveryService discovery,
        OutputPathResolver outputResolver,
        Func<OutputRoutingOptions> getRouting,
        Func<string?> getBatchFolder,
        Func<string> getDefaultInputFolder,
        Func<string, Task> installEngineById,
        Action<string> appendLog,
        Action<string> openFileLocation,
        INotesToMarkdownService? service = null,
        LocalVisionClient? visionClient = null)
    {
        _discovery = discovery;
        _visionClient = visionClient ?? new LocalVisionClient();
        _service = service ?? new NotesToMarkdownService(discovery, outputResolver, visionClient: _visionClient);
        _getRouting = getRouting;
        _getBatchFolder = getBatchFolder;
        _getDefaultInputFolder = getDefaultInputFolder;
        _installEngineById = installEngineById;
        _appendLog = appendLog;
        _openFileLocation = openFileLocation;

        Files.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasFiles));
            OnPropertyChanged(nameof(CanRun));
            OnPropertyChanged(nameof(CanClear));
        };
        MissingEngines.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasMissingEngines));

        RefreshOcrLanguageStatus();
    }

    partial void OnSelectedOutputModeIndexChanged(int value) => OnPropertyChanged(nameof(IsCombinedOutputMode));
    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanRun));
        OnPropertyChanged(nameof(CanClear));
    }

    partial void OnPreviewMarkdownChanged(string value)
    {
        OnPropertyChanged(nameof(HasPreview));
        OnPropertyChanged(nameof(CanClear));
    }

    partial void OnHasLastOutputChanged(bool value) => OnPropertyChanged(nameof(CanClear));
    partial void OnHasWarningsChanged(bool value) => OnPropertyChanged(nameof(CanClear));
    partial void OnSelectedOcrLanguageChanged(string value) => RefreshOcrLanguageStatus();
    partial void OnCustomOcrLanguageChanged(string value) => RefreshOcrLanguageStatus();

    /// <summary>
    /// Fast local-disk-only check (zero network calls) for missing .traineddata files
    /// whenever the user picks a language or combo like "cat" or "spa+cat".
    /// </summary>
    public void RefreshOcrLanguageStatus()
    {
        var effectiveLang = ResolveEffectiveOcrLanguage();
        var tessdataDir = TessdataHelper.ResolveTessdataDirectory(_discovery.PortableBinDirectory, null, effectiveLang);
        var missing = TessdataHelper.FindMissingLanguages(effectiveLang, tessdataDir);

        if (missing.Count > 0)
        {
            var files = string.Join(", ", missing.Select(m => $"{m}.traineddata"));
            HasMissingOcrLanguages = true;
            MissingOcrLanguagesText = string.Join("+", missing);
            MissingOcrLanguagesBanner = missing.Count == 1
                ? $"Falta {files} para '{effectiveLang}'."
                : $"Faltan {files} para '{effectiveLang}'.";
        }
        else
        {
            HasMissingOcrLanguages = false;
            MissingOcrLanguagesText = string.Empty;
            MissingOcrLanguagesBanner = string.Empty;
        }
    }

    public void AddPaths(IEnumerable<string> paths)
    {
        var expanded = new List<string>();
        foreach (var raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;

            if (Directory.Exists(raw))
            {
                expanded.AddRange(Directory.EnumerateFiles(raw, "*", SearchOption.TopDirectoryOnly)
                    .Where(NotesToMarkdownService.IsSupportedInputPath));
            }
            else if (File.Exists(raw) && NotesToMarkdownService.IsSupportedInputPath(raw))
            {
                expanded.Add(raw);
            }
        }

        if (expanded.Count == 0)
        {
            StatusMessage = "No se encontraron archivos compatibles (.pdf, imágenes o .docx/.pptx/.odt/.odp).";
            return;
        }

        var existing = new HashSet<string>(Files.Select(f => f.FullPath), StringComparer.OrdinalIgnoreCase);
        var toAdd = expanded.Where(p => existing.Add(p)).ToList();
        if (toAdd.Count == 0) return;

        // Sort newly merged list naturally by filename (pag2.jpg before pag10.jpg)
        var allSorted = Files.Select(f => f.FullPath)
            .Concat(toAdd)
            .OrderBy(p => Path.GetFileName(p), NaturalStringComparer.Instance)
            .ThenBy(p => p, NaturalStringComparer.Instance)
            .ToList();

        Files.Clear();
        foreach (var p in allSorted)
        {
            Files.Add(new NotesFileItemViewModel(p));
        }

        StatusMessage = $"{Files.Count} archivo(s) listos (orden natural aplicado).";
        _appendLog($"[Apuntes IA] Añadido(s) {toAdd.Count} archivo(s). Total en lote: {Files.Count}.");
    }

    [RelayCommand]
    private void LoadFromDefaultInputFolder()
    {
        var dir = _getDefaultInputFolder();
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            StatusMessage = "La carpeta de entrada configurada no existe todavía.";
            return;
        }

        AddPaths([dir]);
    }

    [RelayCommand]
    private void MoveFileUp(NotesFileItemViewModel? item)
    {
        if (item is null) return;
        var idx = Files.IndexOf(item);
        if (idx > 0) Files.Move(idx, idx - 1);
    }

    [RelayCommand]
    private void MoveFileDown(NotesFileItemViewModel? item)
    {
        if (item is null) return;
        var idx = Files.IndexOf(item);
        if (idx >= 0 && idx < Files.Count - 1) Files.Move(idx, idx + 1);
    }

    [RelayCommand]
    private void RemoveFile(NotesFileItemViewModel? item)
    {
        if (item is null) return;
        Files.Remove(item);
    }

    [RelayCommand]
    private void ClearFiles()
    {
        Files.Clear();
        PreviewMarkdown = string.Empty;
        MetricsSummary = "~0 palabras · ~0 tokens";
        _lastOutputPath = null;
        HasLastOutput = false;
        Warnings.Clear();
        MissingEngines.Clear();
        HasWarnings = false;
        ProgressPercent = 0;
        CopyButtonLabel = "Copiar Markdown";
        StatusMessage = "Añade apuntes (PDF, fotos o DOCX/PPTX) y pulsa «Convertir a Markdown».";
        RefreshOcrLanguageStatus();
    }

    [RelayCommand]
    private async Task ProbeLocalVisionModelsAsync()
    {
        if (IsProbingVision) return;
        IsProbingVision = true;
        LocalVisionStatusMessage = "Comprobando servidor local…";

        try
        {
            var models = await _visionClient.ListModelsAsync(LocalVisionBaseUrl, LocalVisionApiKey).ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                DiscoveredVisionModels.Clear();
                foreach (var m in models)
                {
                    DiscoveredVisionModels.Add(m);
                }

                if (models.Count > 0 && string.IsNullOrWhiteSpace(LocalVisionModel))
                {
                    LocalVisionModel = models[0];
                }

                LocalVisionStatusMessage = models.Count > 0
                    ? $"Conectado en localhost · {models.Count} modelo(s) detectado(s)."
                    : "Conectado en localhost, pero el servidor no devolvió modelos en /models.";
                _appendLog($"[Visión Local] {LocalVisionStatusMessage}");
            });
        }
        catch (Exception ex)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                LocalVisionStatusMessage = ex.Message;
                _appendLog($"[Visión Local] {ex.Message}");
            });
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() => IsProbingVision = false);
        }
    }

    [RelayCommand]
    private async Task DownloadMissingOcrLanguagesAsync()
    {
        if (IsBusy) return;
        var langSpec = ResolveEffectiveOcrLanguage();
        IsBusy = true;
        ProgressPercent = 0;
        StatusMessage = $"Descargando modelo(s) OCR '{langSpec}' en bin/tessdata/…";

        try
        {
            var res = await TessdataHelper.DownloadTrainedDataAsync(
                langSpec,
                _discovery.PortableBinDirectory,
                (pct, msg) => Dispatcher.UIThread.Post(() =>
                {
                    ProgressPercent = pct;
                    StatusMessage = msg;
                })).ConfigureAwait(false);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                StatusMessage = res.Message;
                RefreshOcrLanguageStatus();
                _appendLog($"[Apuntes IA] {res.Message}");
            });
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() => IsBusy = false);
        }
    }

    [RelayCommand]
    private async Task InstallMissingEngineAsync(string? engineId)
    {
        if (string.IsNullOrWhiteSpace(engineId)) return;
        await _installEngineById(engineId);
    }

    [RelayCommand]
    private async Task RunConversionAsync()
    {
        if (IsBusy || Files.Count == 0) return;

        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        IsBusy = true;
        ProgressPercent = 0;
        HasLastOutput = false;
        _lastOutputPath = null;
        Warnings.Clear();
        MissingEngines.Clear();
        HasWarnings = false;
        HasMissingOcrLanguages = false;
        MissingOcrLanguagesText = string.Empty;
        StatusMessage = "Iniciando conversión local a Markdown…";

        var inputPaths = Files.Select(f => f.FullPath).ToList();
        var options = BuildOptions();
        var routing = _getRouting();
        var batchFolder = _getBatchFolder();

        var progress = new Progress<NotesConversionProgress>(p =>
        {
            ProgressPercent = p.Percent;
            StatusMessage = p.StatusMessage;
        });

        try
        {
            var result = await _service.ConvertBatchAsync(
                inputPaths, options, routing, batchFolder, progress, _cts.Token).ConfigureAwait(false);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                PreviewMarkdown = result.PreviewMarkdown;
                ProgressPercent = result.Success ? 100 : ProgressPercent;
                StatusMessage = result.Message;

                var visionPart = result.VisionPages > 0 ? $" · {result.VisionPages} pág. Visión" : string.Empty;
                MetricsSummary = $"~{result.WordCount:N0} palabras · ~{result.EstimatedTokens:N0} tokens · {result.NativePages} nativas · {result.OcrPages} OCR{visionPart}";

                Warnings.Clear();
                foreach (var w in result.Warnings) Warnings.Add(w);
                HasWarnings = Warnings.Count > 0;

                MissingEngines.Clear();
                foreach (var eng in result.MissingEngines) MissingEngines.Add(eng);

                if (result.MissingOcrLanguages.Count > 0)
                {
                    var files = string.Join(", ", result.MissingOcrLanguages.Select(m => $"{m}.traineddata"));
                    HasMissingOcrLanguages = true;
                    MissingOcrLanguagesText = string.Join("+", result.MissingOcrLanguages);
                    MissingOcrLanguagesBanner = result.MissingOcrLanguages.Count == 1
                        ? $"Falta {files} para '{ResolveEffectiveOcrLanguage()}'."
                        : $"Faltan {files} para '{ResolveEffectiveOcrLanguage()}'.";
                }
                else
                {
                    RefreshOcrLanguageStatus();
                }

                if (result.OutputPaths.Count > 0)
                {
                    _lastOutputPath = result.OutputPaths[0];
                    HasLastOutput = true;
                }

                _appendLog($"[Apuntes IA] {result.Message}");
            });
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() => IsBusy = false);
        }
    }

    [RelayCommand]
    private void CancelConversion()
    {
        _cts?.Cancel();
        StatusMessage = "Cancelando conversión…";
    }

    [RelayCommand]
    private void OpenLastOutput()
    {
        if (!string.IsNullOrWhiteSpace(_lastOutputPath))
        {
            _openFileLocation(_lastOutputPath);
        }
    }

    public async Task NotifyCopiedFeedbackAsync()
    {
        CopyButtonLabel = "¡Copiado!";
        await Task.Delay(1800);
        CopyButtonLabel = "Copiar Markdown";
    }

    private string ResolveEffectiveOcrLanguage()
    {
        if (!string.IsNullOrWhiteSpace(CustomOcrLanguage))
        {
            return CustomOcrLanguage.Trim();
        }

        return string.IsNullOrWhiteSpace(SelectedOcrLanguage) ? "spa" : SelectedOcrLanguage.Trim();
    }

    private NotesToMarkdownOptions BuildOptions()
    {
        var maxTokens = SelectedTokenChunkIndex switch
        {
            1 => 4000,
            2 => 8000,
            3 => 16000,
            4 => 32000,
            _ => 0
        };

        var visionDim = SelectedVisionDimIndex switch
        {
            0 => 1024,
            2 => 2048,
            _ => 1600
        };

        LocalVisionOptions? visionOpts = LocalVisionEnabled
            ? new LocalVisionOptions(
                Enabled: true,
                BaseUrl: LocalVisionBaseUrl.Trim(),
                Model: LocalVisionModel.Trim(),
                ApiKey: string.IsNullOrWhiteSpace(LocalVisionApiKey) ? null : LocalVisionApiKey,
                MaxImageDimension: visionDim,
                MaxTokens: Math.Clamp(LocalVisionMaxTokens, 256, 16384),
                PageTimeoutSeconds: Math.Clamp(LocalVisionTimeoutSeconds, 15, 600),
                FallbackToTesseractOnVisionError: FallbackToTesseractOnVisionError)
            : null;

        return new NotesToMarkdownOptions(
            OutputMode: SelectedOutputModeIndex == 1 ? NotesOutputMode.CombinedSingleMarkdown : NotesOutputMode.OneMarkdownPerFile,
            CombinedTitle: string.IsNullOrWhiteSpace(CombinedTitle) ? null : CombinedTitle.Trim(),
            PdfStrategy: (PdfExtractionStrategy)Math.Clamp(SelectedPdfStrategyIndex, 0, 2),
            OcrLanguage: ResolveEffectiveOcrLanguage(),
            OcrPsm: SelectedOcrPsmIndex == 1 ? 6 : 3,
            PdfRenderDpi: 300,
            EnhanceNotePhotos: EnhanceNotePhotos,
            RemoveRepeatedHeadersAndFooters: RemoveRepeatedHeadersAndFooters,
            FixHyphenatedLineBreaks: FixHyphenatedLineBreaks,
            ReflowBrokenParagraphs: ReflowBrokenParagraphs,
            IncludePageMarkers: IncludePageMarkers,
            IncludeYamlFrontmatter: IncludeYamlFrontmatter,
            MaxTokensPerChunk: maxTokens,
            LocalVision: visionOpts,
            CleanOcrNoise: CleanOcrNoise);
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
    }
}
