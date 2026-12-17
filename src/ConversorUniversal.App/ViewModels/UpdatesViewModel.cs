using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConversorUniversal.Core.Settings;
using ConversorUniversal.Core.Updates;

namespace ConversorUniversal.App.ViewModels;

public sealed partial class UpdatesViewModel : ViewModelBase
{
    private readonly GitSelfUpdateService _updateService;
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly Action<string> _appendLog;
    private readonly Func<bool> _hasActiveJobs;
    private readonly Action _requestAppShutdown;
    private UpdateCheckResult? _lastCheck;

    public string CurrentVersion => AppVersionInfo.CurrentTag;

    [ObservableProperty]
    private string _repositoryUrl = string.Empty;

    [ObservableProperty]
    private string _branch = "main";

    [ObservableProperty]
    private string _localRepoPath = string.Empty;

    [ObservableProperty]
    private bool _useSemanticTags = true;

    [ObservableProperty]
    private bool _checkOnStartup = false;

    [ObservableProperty]
    private int _selectedModeIndex = 1; // 0 = GitLocalBuild, 1 = GitHubRelease

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = "Pulsa «Buscar» para comprobar si hay una nueva versión en GitHub Releases.";

    [ObservableProperty]
    private string _latestVersionDisplay = AppVersionInfo.CurrentTag;

    [ObservableProperty]
    private bool _canApplyUpdate;

    [ObservableProperty]
    private string _lastCommandDisplay = "—";

    [ObservableProperty]
    private string _technicalOutput = string.Empty;

    public ObservableCollection<string> ChangelogLines { get; } = [];
    public ObservableCollection<LocalBackupEntry> LocalBackups { get; } = [];

    public UpdatesViewModel(
        GitSelfUpdateService updateService,
        AppSettings settings,
        Action saveSettings,
        Action<string> appendLog,
        Func<bool> hasActiveJobs,
        Action requestAppShutdown)
    {
        _updateService = updateService;
        _settings = settings;
        _saveSettings = saveSettings;
        _appendLog = appendLog;
        _hasActiveJobs = hasActiveJobs;
        _requestAppShutdown = requestAppShutdown;

        LoadFromSettings();
        RefreshBackups();
    }

    private void LoadFromSettings()
    {
        var cfg = _settings.GitUpdate;
        RepositoryUrl = cfg.RepositoryUrl;
        Branch = string.IsNullOrWhiteSpace(cfg.Branch) ? "main" : cfg.Branch;
        LocalRepoPath = string.IsNullOrWhiteSpace(cfg.LocalRepoPath)
            ? GitSelfUpdateService.DetectLocalRepositoryRoot(AppContext.BaseDirectory)
              ?? GitSelfUpdateService.DetectLocalRepositoryRoot(Environment.CurrentDirectory)
              ?? string.Empty
            : cfg.LocalRepoPath;
        UseSemanticTags = cfg.UseSemanticTags;
        CheckOnStartup = cfg.CheckOnStartup;

        // Migración automática para usuarios instalados/portables desde v1.0.0/v1.0.1 sin repo .git local
        if (cfg.Mode == GitUpdateMode.GitLocalBuild &&
            string.IsNullOrWhiteSpace(cfg.LocalRepoPath) &&
            string.IsNullOrWhiteSpace(LocalRepoPath))
        {
            cfg.Mode = GitUpdateMode.GitHubRelease;
            SelectedModeIndex = 1;
            _saveSettings();
        }
        else
        {
            SelectedModeIndex = cfg.Mode == GitUpdateMode.GitHubRelease ? 1 : 0;
        }
    }

    private void SyncToSettings()
    {
        _settings.GitUpdate.RepositoryUrl = RepositoryUrl.Trim();
        _settings.GitUpdate.Branch = string.IsNullOrWhiteSpace(Branch) ? "main" : Branch.Trim();
        _settings.GitUpdate.LocalRepoPath = LocalRepoPath.Trim();
        _settings.GitUpdate.UseSemanticTags = UseSemanticTags;
        _settings.GitUpdate.CheckOnStartup = CheckOnStartup;
        _settings.GitUpdate.Mode = SelectedModeIndex == 1 ? GitUpdateMode.GitHubRelease : GitUpdateMode.GitLocalBuild;
        _saveSettings();
    }

    [RelayCommand]
    private void AutoDetectRepo()
    {
        var detected = GitSelfUpdateService.DetectLocalRepositoryRoot(AppContext.BaseDirectory)
                       ?? GitSelfUpdateService.DetectLocalRepositoryRoot(Environment.CurrentDirectory);

        if (!string.IsNullOrWhiteSpace(detected))
        {
            LocalRepoPath = detected;
            SyncToSettings();
            StatusMessage = $"Repositorio Git local detectado en: {detected}";
            _appendLog($"[Git Update] Repositorio detectado: {detected}");
        }
        else
        {
            StatusMessage = "No se encontró ninguna carpeta .git en los directorios superiores.";
        }
    }

    [RelayCommand]
    private void SaveConfig()
    {
        SyncToSettings();
        StatusMessage = "Configuración de actualización desde Git guardada localmente.";
        _appendLog("[Git Update] Configuración guardada.");
    }

    [RelayCommand]
    public async Task CheckUpdatesAsync()
    {
        if (IsBusy) return;
        SyncToSettings();

        IsBusy = true;
        CanApplyUpdate = false;
        StatusMessage = "Consultando repositorio Git…";
        ChangelogLines.Clear();
        _appendLog("[Git Update] Buscando actualizaciones…");

        try
        {
            var result = await _updateService.CheckForUpdatesAsync(CurrentVersion, _settings.GitUpdate);
            _lastCheck = result;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                StatusMessage = result.StatusMessage;
                LatestVersionDisplay = result.LatestVersion;
                LastCommandDisplay = string.IsNullOrWhiteSpace(result.ExecutedCommand) ? "—" : result.ExecutedCommand;
                TechnicalOutput = result.TechnicalLog;
                CanApplyUpdate = result.Success && result.IsUpdateAvailable;

                if (!string.IsNullOrWhiteSpace(result.ResolvedRemoteUrl) && string.IsNullOrWhiteSpace(RepositoryUrl))
                {
                    RepositoryUrl = result.ResolvedRemoteUrl;
                }

                foreach (var line in result.Changelog)
                {
                    ChangelogLines.Add(line);
                }

                _appendLog($"[Git Update] {result.StatusMessage}");
            });
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ApplyUpdateAsync()
    {
        if (IsBusy || _lastCheck is null || !_lastCheck.IsUpdateAvailable) return;
        SyncToSettings();

        IsBusy = true;
        StatusMessage = "Preparando staging, compilación/descarga y backup de seguridad…";
        _appendLog("[Git Update] Iniciando actualización atómica…");

        try
        {
            var applyResult = await _updateService.ApplyUpdateAsync(
                currentVersion: CurrentVersion,
                check: _lastCheck,
                settings: _settings.GitUpdate,
                hasActiveQueueJobs: _hasActiveJobs(),
                appDirectory: AppContext.BaseDirectory,
                onLogLine: line => Dispatcher.UIThread.Post(() =>
                {
                    TechnicalOutput = string.IsNullOrEmpty(TechnicalOutput) ? line : TechnicalOutput + Environment.NewLine + line;
                    _appendLog($"[Git Update] {line}");
                }));

            StatusMessage = applyResult.Message;
            TechnicalOutput = applyResult.TechnicalLog;

            if (applyResult.Success && applyResult.RelaunchInitiated)
            {
                _requestAppShutdown();
            }
        }
        finally
        {
            IsBusy = false;
            RefreshBackups();
        }
    }

    [RelayCommand]
    private void RefreshBackups()
    {
        LocalBackups.Clear();
        foreach (var backup in _updateService.ListAvailableBackups())
        {
            LocalBackups.Add(backup);
        }
    }

    [RelayCommand]
    private void RollbackBackup(LocalBackupEntry? entry)
    {
        if (entry is null || IsBusy) return;
        var result = _updateService.LaunchRollback(entry, AppContext.BaseDirectory);
        StatusMessage = result.Message;
        _appendLog($"[Git Update] {result.Message}");
        if (result.Success && result.RelaunchInitiated)
        {
            _requestAppShutdown();
        }
    }
}
