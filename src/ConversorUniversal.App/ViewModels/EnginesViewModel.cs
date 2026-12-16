using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConversorUniversal.Core.Engines;

namespace ConversorUniversal.App.ViewModels;

public sealed partial class EngineItemViewModel : ViewModelBase
{
    public EngineDefinition Definition { get; }
    public string Id => Definition.Id;
    public string DisplayName => Definition.DisplayName;
    public string CategoriesUnlocked => Definition.CategoriesUnlocked;
    public string WingetId => Definition.WingetId;
    public bool IsOptional => Definition.IsOptional;

    [ObservableProperty]
    private bool _isInstalled;

    [ObservableProperty]
    private string _sourceLabel = "Faltante";

    [ObservableProperty]
    private string _resolvedPathDisplay = "—";

    [ObservableProperty]
    private string _versionDisplay = "No detectado";

    [ObservableProperty]
    private bool _isInstalling;

    public string StatusLedColor => IsInstalled ? "#4ADE80" : (IsOptional ? "#FBBF24" : "#F87171");

    public EngineItemViewModel(EngineDefinition definition)
    {
        Definition = definition;
    }

    public void ApplyStatus(EngineStatus status)
    {
        IsInstalled = status.IsInstalled;
        VersionDisplay = status.DetectedVersion;
        ResolvedPathDisplay = status.ResolvedPath ?? "—";
        SourceLabel = status.Source switch
        {
            EngineSource.PortableBin => "bin/ portable",
            EngineSource.SystemPath => "PATH sistema",
            EngineSource.StandardWindowsPath => "Ruta Windows",
            _ => "No instalado"
        };
        OnPropertyChanged(nameof(StatusLedColor));
    }
}

public sealed partial class EnginesViewModel : ViewModelBase
{
    private readonly EngineDiscoveryService _discovery;
    private readonly Action<string> _appendLog;

    public ObservableCollection<EngineItemViewModel> Engines { get; } = [];

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private string _summaryText = "Escaneando motores locales…";

    [ObservableProperty]
    private string _portableBinPath;

    public event EventHandler? ScanCompleted;

    public EnginesViewModel(EngineDiscoveryService discovery, Action<string> appendLog)
    {
        _discovery = discovery;
        _appendLog = appendLog;
        _portableBinPath = _discovery.PortableBinDirectory;

        foreach (var def in EngineCatalog.All)
        {
            Engines.Add(new EngineItemViewModel(def));
        }
    }

    public bool IsEngineInstalled(string engineId)
    {
        var item = Engines.FirstOrDefault(e => e.Id.Equals(engineId, StringComparison.OrdinalIgnoreCase));
        return item?.IsInstalled ?? false;
    }

    [RelayCommand]
    public async Task ScanAsync()
    {
        if (IsScanning) return;
        IsScanning = true;
        SummaryText = "Buscando binarios en bin/, PATH y rutas estándar de Windows…";
        _appendLog($"[Motores] Escaneando binarios locales (bin/: {PortableBinPath})");

        try
        {
            var results = await _discovery.ScanAllAsync();
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                foreach (var status in results)
                {
                    var vm = Engines.FirstOrDefault(e => e.Id == status.Definition.Id);
                    vm?.ApplyStatus(status);
                }

                var installedCount = results.Count(r => r.IsInstalled);
                SummaryText = $"{installedCount} de {results.Count} motores detectados localmente.";
                _appendLog($"[Motores] Detección completada: {installedCount}/{results.Count} disponibles.");
                ScanCompleted?.Invoke(this, EventArgs.Empty);
            });
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    private async Task InstallEngineAsync(EngineItemViewModel? item)
    {
        if (item is null || item.IsInstalling) return;

        item.IsInstalling = true;
        _appendLog($"[winget] Instalando {item.DisplayName} ({item.WingetId})…");

        try
        {
            var result = await _discovery.InstallWithWingetAsync(
                item.Definition,
                line => Dispatcher.UIThread.Post(() => _appendLog($"  {line}")));

            _appendLog($"$ {result.CommandLineDisplay}");
            _appendLog(result.IsSuccess
                ? $"[winget] {item.DisplayName} instalado correctamente. Reescaneando…"
                : $"[winget] Finalizado con código {result.ExitCode}. Revisa el log técnico.");

            await ScanAsync();
        }
        finally
        {
            item.IsInstalling = false;
        }
    }
}
