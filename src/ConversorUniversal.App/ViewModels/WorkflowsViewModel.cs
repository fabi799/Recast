using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConversorUniversal.Core.Converters;
using ConversorUniversal.Core.Detection;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Settings;
using ConversorUniversal.Core.Workflows;

namespace ConversorUniversal.App.ViewModels;

public sealed partial class WorkflowListItemViewModel : ViewModelBase
{
    public WorkflowDefinition Model { get; }
    public string Id => Model.Id;
    public string Name => Model.Name;
    public string Description => Model.Description;
    public bool IsBuiltInTemplate => Model.IsBuiltInTemplate;
    public string BadgeLabel => IsBuiltInTemplate ? "Plantilla" : $"{Model.Steps.Count} paso(s)";

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isWatchAssigned;

    public WorkflowListItemViewModel(WorkflowDefinition model, bool isWatchAssigned)
    {
        Model = model;
        _isWatchAssigned = isWatchAssigned;
    }
}

public sealed partial class WorkflowStepItemViewModel : ViewModelBase
{
    public string Id { get; }
    public WorkflowStepKind Kind { get; }
    public string DisplayName { get; }
    public string Category { get; }
    public string ParameterHint { get; }
    public bool RequiresRuntimePassword { get; }

    [ObservableProperty] private int _stepNumber;
    [ObservableProperty] private string _primaryParamLabel = string.Empty;
    [ObservableProperty] private string _primaryParamKey = string.Empty;
    [ObservableProperty] private string _primaryParamValue = string.Empty;
    [ObservableProperty] private bool _hasPrimaryParam;

    private readonly Dictionary<string, string> _extraParams;

    public WorkflowStepItemViewModel(WorkflowStepDefinition model, int stepNumber)
    {
        Id = model.Id;
        Kind = model.Kind;
        _stepNumber = stepNumber;
        var meta = WorkflowStepCatalog.Get(model.Kind);
        DisplayName = meta.DisplayName;
        Category = meta.Category;
        ParameterHint = meta.ParameterHint;
        RequiresRuntimePassword = meta.RequiresRuntimePassword;

        _extraParams = new Dictionary<string, string>(model.Parameters, StringComparer.OrdinalIgnoreCase);

        (PrimaryParamKey, PrimaryParamLabel) = model.Kind switch
        {
            WorkflowStepKind.UniversalConvert => ("targetExt", "Extensión destino:"),
            WorkflowStepKind.PdfCompress => ("level", "Nivel (Extreme / Balanced / HighQuality):"),
            WorkflowStepKind.PdfOcr => ("language", "Idioma OCR (spa / eng / spa+eng):"),
            WorkflowStepKind.PdfRotate => ("angle", "Ángulo (90 / 180 / 270):"),
            WorkflowStepKind.PdfPageNumbers => ("format", "Formato (NumberOnly / NumberSlashTotal / PageOfTotal):"),
            WorkflowStepKind.PdfWatermark => ("text", "Texto marca de agua:"),
            WorkflowStepKind.PdfRedact => ("terms", "Términos a censurar (separados por comas):"),
            WorkflowStepKind.PdfToImages => ("format", "Formato (Png / Jpg):"),
            WorkflowStepKind.ImagesToPdf => ("pageSize", "Tamaño (A4 / Letter / FitToImage):"),
            _ => (string.Empty, string.Empty)
        };

        HasPrimaryParam = !string.IsNullOrEmpty(PrimaryParamKey);
        if (HasPrimaryParam)
        {
            PrimaryParamValue = model.GetParam(PrimaryParamKey);
        }
    }

    public WorkflowStepDefinition ToDefinition()
    {
        var dict = new Dictionary<string, string>(_extraParams, StringComparer.OrdinalIgnoreCase);
        if (HasPrimaryParam)
        {
            dict[PrimaryParamKey] = PrimaryParamValue ?? string.Empty;
        }

        return new WorkflowStepDefinition
        {
            Id = Id,
            Kind = Kind,
            Parameters = dict
        };
    }
}

public sealed class WorkflowStepOptionItem
{
    public WorkflowStepKind Kind { get; }
    public string Label { get; }

    public WorkflowStepOptionItem(WorkflowStepMetadata meta)
    {
        Kind = meta.Kind;
        Label = $"[{meta.Category}] {meta.DisplayName}";
    }
}

public sealed partial class WorkflowsViewModel : ViewModelBase, IDisposable
{
    private readonly WorkflowStore _store;
    private readonly WorkflowEngine _engine;
    private readonly EngineDiscoveryService _discovery;
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly Func<OutputRoutingOptions> _getRouting;
    private readonly Func<string?> _getBatchFolder;
    private readonly Func<string> _getDefaultInputFolder;
    private readonly Func<string, Task> _installEngineById;
    private readonly Action<string> _appendLog;
    private readonly Action<string> _openFileLocation;
    private CancellationTokenSource _runCts = new();

    public ObservableCollection<WorkflowListItemViewModel> Workflows { get; } = [];
    public ObservableCollection<WorkflowStepItemViewModel> EditableSteps { get; } = [];
    public ObservableCollection<PdfFileEntryViewModel> InputFiles { get; } = [];
    public ObservableCollection<string> MissingEngines { get; } = [];
    public IReadOnlyList<WorkflowStepOptionItem> AvailableStepOptions { get; } =
        WorkflowStepCatalog.All.Select(m => new WorkflowStepOptionItem(m)).ToList();

    [ObservableProperty] private WorkflowListItemViewModel? _selectedWorkflow;
    [ObservableProperty] private string _editingName = string.Empty;
    [ObservableProperty] private string _editingDescription = string.Empty;
    [ObservableProperty] private bool _isEditingTemplate;
    [ObservableProperty] private int _selectedNewStepIndex;

    [ObservableProperty] private bool _isValidationOk = true;
    [ObservableProperty] private string _validationMessage = "Flujo listo para ejecutar.";
    [ObservableProperty] private bool _hasMissingEngines;
    [ObservableProperty] private bool _requiresRuntimePassword;

    // Secretos efímeros SOLO en memoria (jamás serializados en JSON)
    [ObservableProperty] private string _runtimeUserPassword = string.Empty;
    [ObservableProperty] private string _runtimeOwnerPassword = string.Empty;
    [ObservableProperty] private string _runtimeUnlockPassword = string.Empty;

    [ObservableProperty] private bool _isAssignedToWatchFolder;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _progressLabel = string.Empty;
    [ObservableProperty] private string _statusMessage = "Selecciona una plantilla o crea tu propio flujo encadenado.";
    [ObservableProperty] private string? _lastOutputPath;

    public bool HasLastOutput => !string.IsNullOrWhiteSpace(LastOutputPath);
    public bool CanDeleteSelected => SelectedWorkflow is not null && !SelectedWorkflow.IsBuiltInTemplate;

    public WorkflowsViewModel(
        AppRuntimeEnvironment runtimeEnv,
        EngineDiscoveryService discovery,
        OutputPathResolver outputResolver,
        FormatDetector formatDetector,
        UniversalConversionRouter conversionRouter,
        AppSettings settings,
        Action saveSettings,
        Func<OutputRoutingOptions> getRouting,
        Func<string?> getBatchFolder,
        Func<string> getDefaultInputFolder,
        Func<string, Task> installEngineById,
        Action<string> appendLog,
        Action<string> openFileLocation)
    {
        _discovery = discovery;
        _store = new WorkflowStore(runtimeEnv: runtimeEnv);
        _engine = new WorkflowEngine(discovery, outputResolver, formatDetector, conversionRouter);
        _settings = settings;
        _saveSettings = saveSettings;
        _getRouting = getRouting;
        _getBatchFolder = getBatchFolder;
        _getDefaultInputFolder = getDefaultInputFolder;
        _installEngineById = installEngineById;
        _appendLog = appendLog;
        _openFileLocation = openFileLocation;

        ReloadWorkflows();
    }

    partial void OnLastOutputPathChanged(string? value) => OnPropertyChanged(nameof(HasLastOutput));
    partial void OnSelectedWorkflowChanged(WorkflowListItemViewModel? value) => OnPropertyChanged(nameof(CanDeleteSelected));

    public void ReloadWorkflows(string? selectId = null)
    {
        Workflows.Clear();
        var watchId = _settings.WatchFolderWorkflowId;

        foreach (var userWf in _store.LoadUserWorkflows())
        {
            Workflows.Add(new WorkflowListItemViewModel(userWf, string.Equals(userWf.Id, watchId, StringComparison.OrdinalIgnoreCase)));
        }

        foreach (var tpl in WorkflowStore.GetBuiltInTemplates())
        {
            Workflows.Add(new WorkflowListItemViewModel(tpl, string.Equals(tpl.Id, watchId, StringComparison.OrdinalIgnoreCase)));
        }

        var toSelect = !string.IsNullOrWhiteSpace(selectId)
            ? Workflows.FirstOrDefault(w => w.Id.Equals(selectId, StringComparison.OrdinalIgnoreCase))
            : Workflows.FirstOrDefault();

        if (toSelect is not null)
        {
            SelectWorkflow(toSelect);
        }
    }

    [RelayCommand]
    private void SelectWorkflow(WorkflowListItemViewModel? item)
    {
        if (item is null) return;
        foreach (var wf in Workflows) wf.IsSelected = ReferenceEquals(wf, item);
        SelectedWorkflow = item;

        EditingName = item.Name;
        EditingDescription = item.Description;
        IsEditingTemplate = item.IsBuiltInTemplate;
        IsAssignedToWatchFolder = string.Equals(_settings.WatchFolderWorkflowId, item.Id, StringComparison.OrdinalIgnoreCase);

        EditableSteps.Clear();
        for (var i = 0; i < item.Model.Steps.Count; i++)
        {
            EditableSteps.Add(new WorkflowStepItemViewModel(item.Model.Steps[i], i + 1));
        }

        _ = ValidateCurrentAsync();
    }

    [RelayCommand]
    private void NewWorkflow()
    {
        var fresh = new WorkflowDefinition
        {
            Id = "wf-" + Guid.NewGuid().ToString("N")[..10],
            Name = "Mi flujo personalizado",
            Description = "Receta personalizada encadenada.",
            IsBuiltInTemplate = false,
            Steps = [WorkflowStepCatalog.CreateDefaultStep(WorkflowStepKind.PdfPageNumbers)]
        };

        _store.Save(fresh);
        ReloadWorkflows(fresh.Id);
        StatusMessage = "Nuevo flujo creado. Añade pasos y pulsa «Guardar flujo».";
    }

    [RelayCommand]
    private void CloneSelected()
    {
        var current = BuildCurrentDefinition();
        current.Id = "wf-" + Guid.NewGuid().ToString("N")[..10];
        current.Name = current.Name + " (copia)";
        current.IsBuiltInTemplate = false;
        _store.Save(current);
        ReloadWorkflows(current.Id);
        StatusMessage = $"Flujo clonado como «{current.Name}».";
    }

    [RelayCommand]
    private async Task SaveWorkflowAsync()
    {
        var def = BuildCurrentDefinition();
        var validation = await WorkflowValidator.ValidateAsync(def, _discovery).ConfigureAwait(false);
        if (!validation.IsValid)
        {
            Dispatcher.UIThread.Post(() =>
            {
                ApplyValidationToUi(validation);
                StatusMessage = "Corrige los errores de compatibilidad antes de guardar.";
            });
            return;
        }

        if (def.IsBuiltInTemplate)
        {
            def.Id = "wf-" + Guid.NewGuid().ToString("N")[..10];
            def.IsBuiltInTemplate = false;
        }

        var path = _store.Save(def);
        Dispatcher.UIThread.Post(() =>
        {
            ReloadWorkflows(def.Id);
            StatusMessage = $"Flujo guardado en {Path.GetFileName(path)} (sin contraseñas).";
            _appendLog($"[Flujos] Guardado '{def.Name}' ({def.Steps.Count} pasos).");
        });
    }

    [RelayCommand]
    private void DeleteSelected()
    {
        if (SelectedWorkflow is null || SelectedWorkflow.IsBuiltInTemplate) return;
        var id = SelectedWorkflow.Id;
        var name = SelectedWorkflow.Name;
        if (_store.Delete(id))
        {
            if (string.Equals(_settings.WatchFolderWorkflowId, id, StringComparison.OrdinalIgnoreCase))
            {
                _settings.WatchFolderWorkflowId = null;
                _saveSettings();
            }

            ReloadWorkflows();
            StatusMessage = $"Flujo «{name}» eliminado.";
        }
    }

    public void ImportWorkflowFromJson(string jsonPath)
    {
        try
        {
            var imported = _store.ImportFromFile(jsonPath);
            _store.Save(imported);
            ReloadWorkflows(imported.Id);
            StatusMessage = $"Flujo «{imported.Name}» importado correctamente.";
            _appendLog($"[Flujos] Importado desde '{jsonPath}'.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error al importar flujo JSON: {ex.Message}";
        }
    }

    public void ExportCurrentWorkflowToJson(string destinationJsonPath)
    {
        try
        {
            var def = BuildCurrentDefinition();
            _store.ExportToFile(def, destinationJsonPath);
            StatusMessage = $"Flujo exportado a {Path.GetFileName(destinationJsonPath)} (sin secretos).";
            _appendLog($"[Flujos] Exportado '{def.Name}' a '{destinationJsonPath}'.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error al exportar flujo JSON: {ex.Message}";
        }
    }

    [RelayCommand]
    private void AddStep()
    {
        var idx = Math.Clamp(SelectedNewStepIndex, 0, AvailableStepOptions.Count - 1);
        var kind = AvailableStepOptions[idx].Kind;
        var step = WorkflowStepCatalog.CreateDefaultStep(kind);
        EditableSteps.Add(new WorkflowStepItemViewModel(step, EditableSteps.Count + 1));
        _ = ValidateCurrentAsync();
    }

    [RelayCommand]
    private void MoveStepUp(WorkflowStepItemViewModel? step)
    {
        if (step is null) return;
        var idx = EditableSteps.IndexOf(step);
        if (idx > 0)
        {
            EditableSteps.Move(idx, idx - 1);
            RenumberSteps();
            _ = ValidateCurrentAsync();
        }
    }

    [RelayCommand]
    private void MoveStepDown(WorkflowStepItemViewModel? step)
    {
        if (step is null) return;
        var idx = EditableSteps.IndexOf(step);
        if (idx >= 0 && idx < EditableSteps.Count - 1)
        {
            EditableSteps.Move(idx, idx + 1);
            RenumberSteps();
            _ = ValidateCurrentAsync();
        }
    }

    [RelayCommand]
    private void RemoveStep(WorkflowStepItemViewModel? step)
    {
        if (step is null) return;
        EditableSteps.Remove(step);
        RenumberSteps();
        _ = ValidateCurrentAsync();
    }

    [RelayCommand]
    private Task ValidateNowAsync() => ValidateCurrentAsync();

    public async Task ValidateCurrentAsync()
    {
        var def = BuildCurrentDefinition();
        var sampleInputs = InputFiles.Select(f => f.FullPath).ToList();
        var res = await WorkflowValidator.ValidateAsync(def, _discovery, sampleInputs).ConfigureAwait(false);
        Dispatcher.UIThread.Post(() => ApplyValidationToUi(res));
    }

    [RelayCommand]
    private async Task InstallMissingEngineAsync(string? engineId)
    {
        if (string.IsNullOrWhiteSpace(engineId)) return;
        StatusMessage = $"Instalando motor '{engineId}'...";
        await _installEngineById(engineId).ConfigureAwait(false);
        await ValidateCurrentAsync().ConfigureAwait(false);
    }

    public void AddInputFiles(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            if (Directory.Exists(path))
            {
                foreach (var nested in Directory.EnumerateFiles(path, "*", SearchOption.TopDirectoryOnly))
                {
                    AddSingleInputFile(nested);
                }
            }
            else if (File.Exists(path))
            {
                AddSingleInputFile(path);
            }
        }

        _ = ValidateCurrentAsync();
    }

    private void AddSingleInputFile(string path)
    {
        if (InputFiles.Any(f => WindowsPathHelper.AreSamePath(f.FullPath, path))) return;
        var ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        InputFiles.Add(new PdfFileEntryViewModel(path, string.IsNullOrEmpty(ext) ? "ARCHIVO" : ext));
    }

    [RelayCommand]
    private void RemoveInputFile(PdfFileEntryViewModel? item)
    {
        if (item is not null) InputFiles.Remove(item);
        _ = ValidateCurrentAsync();
    }

    [RelayCommand]
    private void ClearInputFiles()
    {
        InputFiles.Clear();
        _ = ValidateCurrentAsync();
    }

    [RelayCommand]
    private void LoadFromDefaultInputFolder()
    {
        var folder = _getDefaultInputFolder();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            StatusMessage = "La carpeta de entrada predeterminada no existe todavía.";
            return;
        }

        var files = Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly).ToList();
        AddInputFiles(files);
        StatusMessage = $"Cargados {files.Count} archivo(s) desde la carpeta de entrada.";
    }

    [RelayCommand]
    private void ToggleWatchFolderAssignment()
    {
        if (SelectedWorkflow is null) return;

        if (IsAssignedToWatchFolder)
        {
            if (RequiresRuntimePassword)
            {
                IsAssignedToWatchFolder = false;
                StatusMessage = "Los flujos que requieren contraseña en tiempo de ejecución no pueden ejecutarse automáticamente en Watch Folder.";
                return;
            }

            _settings.WatchFolderWorkflowId = SelectedWorkflow.Id;
            StatusMessage = $"Flujo «{SelectedWorkflow.Name}» asignado al Watch Folder.";
            _appendLog($"[Watch Folder] Flujo automático asignado: '{SelectedWorkflow.Name}'.");
        }
        else if (string.Equals(_settings.WatchFolderWorkflowId, SelectedWorkflow.Id, StringComparison.OrdinalIgnoreCase))
        {
            _settings.WatchFolderWorkflowId = null;
            StatusMessage = "Watch Folder devuelto al Convertidor Universal estándar.";
            _appendLog("[Watch Folder] Flujo automático desactivado.");
        }

        foreach (var wf in Workflows)
        {
            wf.IsWatchAssigned = string.Equals(_settings.WatchFolderWorkflowId, wf.Id, StringComparison.OrdinalIgnoreCase);
        }

        _saveSettings();
    }

    [RelayCommand]
    private async Task ExecuteWorkflowAsync()
    {
        if (IsRunning) return;
        if (InputFiles.Count == 0)
        {
            StatusMessage = "Añade al menos un archivo de entrada antes de ejecutar el flujo.";
            return;
        }

        IsRunning = true;
        ProgressPercent = 0;
        ProgressLabel = "Iniciando flujo...";
        LastOutputPath = null;

        _runCts.Dispose();
        _runCts = new CancellationTokenSource();

        try
        {
            var def = BuildCurrentDefinition();
            var inputs = InputFiles.Select(f => f.FullPath).ToList();
            var secrets = new WorkflowRuntimeSecrets(
                RuntimeUserPassword,
                RuntimeOwnerPassword,
                RuntimeUnlockPassword);

            var res = await _engine.ExecuteAsync(
                def,
                inputs,
                _getRouting(),
                _getBatchFolder(),
                secrets,
                onProgress: p => Dispatcher.UIThread.Post(() =>
                {
                    ProgressPercent = p.Percent;
                    ProgressLabel = p.StepLabel;
                }),
                onLogLine: line => _appendLog($"[Flujo] {line}"),
                ct: _runCts.Token).ConfigureAwait(false);

            Dispatcher.UIThread.Post(() =>
            {
                StatusMessage = res.Message;
                LastOutputPath = res.OutputPaths.FirstOrDefault();
                ProgressLabel = res.Success ? "Completado" : (res.Cancelled ? "Cancelado" : "Con error");
                // Limpiar contraseñas efímeras de memoria inmediatamente tras ejecutar
                RuntimeUserPassword = string.Empty;
                RuntimeOwnerPassword = string.Empty;
                RuntimeUnlockPassword = string.Empty;
            });
        }
        finally
        {
            Dispatcher.UIThread.Post(() => IsRunning = false);
        }
    }

    [RelayCommand]
    private void CancelWorkflow()
    {
        try { _runCts.Cancel(); } catch { }
        StatusMessage = "Cancelando flujo en curso...";
    }

    [RelayCommand]
    private void OpenLastOutput()
    {
        if (!string.IsNullOrWhiteSpace(LastOutputPath))
        {
            _openFileLocation(LastOutputPath);
        }
    }

    public async Task RunWorkflowOnFilesAsync(string workflowId, IReadOnlyList<string> files)
    {
        var wfItem = Workflows.FirstOrDefault(w => w.Id.Equals(workflowId, StringComparison.OrdinalIgnoreCase));
        if (wfItem is null)
        {
            _appendLog($"[Watch Folder] Flujo asignado '{workflowId}' no encontrado.");
            return;
        }

        var def = wfItem.Model;
        if (def.Steps.Any(s => WorkflowStepCatalog.Get(s.Kind).RequiresRuntimePassword))
        {
            _appendLog($"[Watch Folder] Omitido '{def.Name}': requiere contraseña interactiva.");
            return;
        }

        _appendLog($"[Watch Folder] Ejecutando flujo '{def.Name}' sobre {Path.GetFileName(files[0])}...");
        var res = await _engine.ExecuteAsync(
            def,
            files,
            _getRouting(),
            _getBatchFolder(),
            onLogLine: line => _appendLog($"[Watch/Flujo] {line}"),
            ct: _runCts.Token).ConfigureAwait(false);

        Dispatcher.UIThread.Post(() =>
        {
            StatusMessage = res.Message;
            if (res.OutputPaths.Count > 0) LastOutputPath = res.OutputPaths[0];
        });
    }

    private WorkflowDefinition BuildCurrentDefinition()
    {
        return new WorkflowDefinition
        {
            Id = SelectedWorkflow?.Id ?? ("wf-" + Guid.NewGuid().ToString("N")[..10]),
            Name = string.IsNullOrWhiteSpace(EditingName) ? "Flujo sin nombre" : EditingName.Trim(),
            Description = EditingDescription?.Trim() ?? string.Empty,
            IsBuiltInTemplate = SelectedWorkflow?.IsBuiltInTemplate ?? false,
            Steps = EditableSteps.Select(s => s.ToDefinition()).ToList()
        };
    }

    private void RenumberSteps()
    {
        for (var i = 0; i < EditableSteps.Count; i++)
        {
            EditableSteps[i].StepNumber = i + 1;
        }
    }

    private void ApplyValidationToUi(WorkflowValidationResult res)
    {
        IsValidationOk = res.IsValid && res.MissingEngineIds.Count == 0;
        RequiresRuntimePassword = res.RequiresRuntimePassword;

        MissingEngines.Clear();
        foreach (var eng in res.MissingEngineIds) MissingEngines.Add(eng);
        HasMissingEngines = MissingEngines.Count > 0;

        if (!res.IsValid)
        {
            ValidationMessage = "⚠ " + string.Join(" ", res.Errors);
        }
        else if (res.MissingEngineIds.Count > 0)
        {
            ValidationMessage = $"Motores faltantes: {string.Join(", ", res.MissingEngineIds)}. Instálalos en 1 clic.";
        }
        else if (res.Warnings.Count > 0)
        {
            ValidationMessage = "ℹ " + string.Join(" ", res.Warnings);
        }
        else
        {
            ValidationMessage = "✓ Cadena validada y lista para ejecutar localmente.";
        }
    }

    public void Dispose()
    {
        try { _runCts.Cancel(); } catch { }
        try { _runCts.Dispose(); } catch { }
    }
}
