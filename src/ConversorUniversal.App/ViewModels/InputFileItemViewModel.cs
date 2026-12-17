using CommunityToolkit.Mvvm.ComponentModel;
using ConversorUniversal.Core.Detection;
using ConversorUniversal.Core.Queue;

namespace ConversorUniversal.App.ViewModels;

public sealed partial class InputFileItemViewModel : ViewModelBase
{
    private readonly Action<InputFileItemViewModel>? _onTargetChanged;

    public Guid JobId { get; } = Guid.NewGuid();
    public string FullPath { get; }
    public string FileName { get; }
    public DetectedFileInfo DetectedInfo { get; }
    public string ExtensionBadge => DetectedInfo.DisplayLabel;
    public string CategoryLabel => FormatCompatibilityRegistry.GetShortCategoryName(DetectedInfo.Category);
    public bool HasExtensionMismatch => DetectedInfo.ExtensionMismatch;
    public string FormatTooltip => DetectedInfo.ExtensionMismatch
        ? $"Firma real detectada: {DetectedInfo.DisplayLabel} ({DetectedInfo.MimeType}) — no coincide con la extensión del archivo."
        : $"Formato detectado: {DetectedInfo.DisplayLabel} ({DetectedInfo.MimeType})";

    public string FileSizeDisplay { get; }
    public IReadOnlyList<string> CompatibleExtensions { get; }
    public bool HasCompatibleTargets => CompatibleExtensions.Count > 0;

    [ObservableProperty]
    private string _targetExtension;

    [ObservableProperty]
    private string _resolvedOutputPreview = string.Empty;

    [ObservableProperty]
    private string _routingBadge = "Listo";

    [ObservableProperty]
    private JobStatus _jobStatus = JobStatus.Pending;

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _statusMessage = "Listo";

    [ObservableProperty]
    private string? _outputFilePath;

    [ObservableProperty]
    private string _executedCommand = string.Empty;

    [ObservableProperty]
    private string _technicalLog = string.Empty;

    public bool IsCompletedWithOutput => JobStatus == JobStatus.Completed && !string.IsNullOrWhiteSpace(OutputFilePath);
    public bool HasLogAvailable => !string.IsNullOrWhiteSpace(ExecutedCommand) || !string.IsNullOrWhiteSpace(TechnicalLog);

    public string StatusLedColor => JobStatus switch
    {
        JobStatus.Completed => "#4ADE80",
        JobStatus.Running => "#E09F3E",
        JobStatus.Failed => "#F87171",
        JobStatus.Skipped or JobStatus.Paused => "#FBBF24",
        JobStatus.Cancelled => "#A8A69E",
        _ => HasCompatibleTargets ? "#52524C" : "#F87171"
    };

    public InputFileItemViewModel(
        string fullPath,
        DetectedFileInfo detectedInfo,
        IReadOnlyList<FormatTargetOption> compatibleTargets,
        string defaultTargetExtension,
        Action<InputFileItemViewModel>? onTargetChanged = null)
    {
        FullPath = fullPath;
        FileName = Path.GetFileName(fullPath);
        DetectedInfo = detectedInfo;
        _onTargetChanged = onTargetChanged;

        CompatibleExtensions = compatibleTargets
            .Where(t => t.IsSupportedNow)
            .Select(t => t.Extension)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        _targetExtension = CompatibleExtensions.Contains(defaultTargetExtension, StringComparer.OrdinalIgnoreCase)
            ? defaultTargetExtension
            : CompatibleExtensions.FirstOrDefault() ?? string.Empty;

        if (!HasCompatibleTargets)
        {
            _statusMessage = detectedInfo.Category is MediaCategory.Document or MediaCategory.Ebook or MediaCategory.Pdf
                ? "Disponible en Fases 3–4"
                : "Sin destino compatible";
        }

        long bytes = 0;
        try
        {
            if (File.Exists(fullPath))
            {
                bytes = new FileInfo(fullPath).Length;
            }
        }
        catch
        {
            // Ignore transient IO errors.
        }

        FileSizeDisplay = FormatBytes(bytes);
    }

    public bool SupportsTarget(string extension)
    {
        return CompatibleExtensions.Any(e => e.Equals(extension, StringComparison.OrdinalIgnoreCase));
    }

    partial void OnTargetExtensionChanged(string value)
    {
        _onTargetChanged?.Invoke(this);
    }

    partial void OnJobStatusChanged(JobStatus value)
    {
        OnPropertyChanged(nameof(StatusLedColor));
        OnPropertyChanged(nameof(IsCompletedWithOutput));
    }

    partial void OnOutputFilePathChanged(string? value)
    {
        OnPropertyChanged(nameof(IsCompletedWithOutput));
    }

    partial void OnExecutedCommandChanged(string value)
    {
        OnPropertyChanged(nameof(HasLogAvailable));
    }

    partial void OnTechnicalLogChanged(string value)
    {
        OnPropertyChanged(nameof(HasLogAvailable));
    }

    public void ApplyJobUpdate(ConversionJobRecord record)
    {
        JobStatus = record.Status;
        ProgressPercent = record.ProgressPercent;
        StatusMessage = record.Status == JobStatus.Running
            ? $"{record.ProgressPercent:0} %"
            : record.Message;
        OutputFilePath = record.OutputPath;
        ExecutedCommand = record.ExecutedCommand;
        TechnicalLog = record.TechnicalLog;
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double value = bytes;
        var idx = 0;
        while (value >= 1024 && idx < units.Length - 1)
        {
            value /= 1024;
            idx++;
        }

        return idx == 0 ? $"{bytes} B" : $"{value:0.0} {units[idx]}";
    }
}
