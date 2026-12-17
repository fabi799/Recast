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
    public string InstallButtonLabel => Definition.SupportsDirectPortableDownload ? "Descargar" : "Instalar";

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
            EngineSource.PortableBin => "bin/ local",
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
    private readonly PortableEngineDownloader _downloader;
    private readonly Action<string> _appendLog;
    private IReadOnlyList<EngineStatus> _lastStatuses = [];

    public ObservableCollection<EngineItemViewModel> Engines { get; } = [];

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private bool _isInstallingPack;

    [ObservableProperty]
    private double _packInstallProgress;

    [ObservableProperty]
    private string _packInstallStatus = string.Empty;

    [ObservableProperty]
    private string _summaryText = "Escaneando motores locales…";

    [ObservableProperty]
    private string _portableBinPath;

    public event EventHandler? ScanCompleted;

    public EnginesViewModel(EngineDiscoveryService discovery, Action<string> appendLog)
    {
        _discovery = discovery;
        _downloader = new PortableEngineDownloader(discovery);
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

    public bool HasMissingEssentialEngines =>
        Engines.Any(e => e.Definition.Pack == EnginePack.Essential && !e.IsInstalled);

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
            _lastStatuses = results;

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
        if (item is null || item.IsInstalling || IsInstallingPack) return;

        item.IsInstalling = true;
        _appendLog($"[Motores] Instalando {item.DisplayName} (descarga portable directa / respaldo winget)…");

        try
        {
            var result = await _downloader.InstallBestMethodAsync(
                item.Definition,
                PortableBinPath,
                onProgress: (pct, msg) => Dispatcher.UIThread.Post(() =>
                {
                    PackInstallProgress = pct;
                    PackInstallStatus = msg;
                }),
                onLogLine: line => Dispatcher.UIThread.Post(() => _appendLog($"  {line}")));

            _appendLog($"[Motores] {result.Message}");
            Dispatcher.UIThread.Post(() =>
            {
                PackInstallStatus = result.Message;
                PackInstallProgress = result.Success ? 100 : 0;
            });
            await ScanAsync();
            if (!result.Success)
            {
                Dispatcher.UIThread.Post(() => SummaryText = result.Message);
            }
        }
        finally
        {
            item.IsInstalling = false;
        }
    }

    public async Task InstallPackAsync(EnginePack pack)
    {
        if (IsInstallingPack) return;
        IsInstallingPack = true;
        PackInstallProgress = 0;
        PackInstallStatus = pack == EnginePack.Full
            ? "Preparando Pack Completo…"
            : "Preparando Pack Esencial rápido…";

        try
        {
            if (_lastStatuses.Count == 0)
            {
                await ScanAsync();
            }

            await _downloader.InstallPackAsync(
                pack,
                _lastStatuses,
                PortableBinPath,
                onProgress: (pct, msg) => Dispatcher.UIThread.Post(() =>
                {
                    PackInstallProgress = pct;
                    PackInstallStatus = msg;
                }),
                onLogLine: line => Dispatcher.UIThread.Post(() => _appendLog($"  {line}")));

            await ScanAsync();
        }
        finally
        {
            IsInstallingPack = false;
        }
    }
}
