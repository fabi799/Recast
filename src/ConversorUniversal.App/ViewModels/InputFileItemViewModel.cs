using CommunityToolkit.Mvvm.ComponentModel;

namespace ConversorUniversal.App.ViewModels;

public sealed partial class InputFileItemViewModel : ViewModelBase
{
    public string FullPath { get; }
    public string FileName { get; }
    public string ExtensionBadge { get; }
    public string FileSizeDisplay { get; }

    [ObservableProperty]
    private string _targetExtension;

    [ObservableProperty]
    private string _resolvedOutputPreview = string.Empty;

    [ObservableProperty]
    private string _routingBadge = "Listo";

    public InputFileItemViewModel(string fullPath, string defaultTargetExtension)
    {
        FullPath = fullPath;
        FileName = Path.GetFileName(fullPath);
        var ext = Path.GetExtension(fullPath).TrimStart('.');
        ExtensionBadge = string.IsNullOrWhiteSpace(ext) ? "BIN" : ext.ToUpperInvariant();
        _targetExtension = defaultTargetExtension;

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
            // Ignore IO errors on transient files.
        }

        FileSizeDisplay = FormatBytes(bytes);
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
