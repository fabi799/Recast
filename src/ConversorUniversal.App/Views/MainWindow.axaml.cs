using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ConversorUniversal.App.ViewModels;

namespace ConversorUniversal.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (Vm is not null)
        {
            Vm.RequestOpenFileLocation -= OnRequestOpenFileLocation;
            Vm.RequestOpenFileLocation += OnRequestOpenFileLocation;
        }
    }

    private static void OnRequestOpenFileLocation(object? sender, string path)
    {
        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{path}\"",
                    UseShellExecute = true
                });
                return;
            }

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                OpenFolderInExplorer(dir);
            }
        }
        catch
        {
            // Ignore shell launch errors.
        }
    }

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    private static void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (Vm is null) return;

        var items = e.DataTransfer.TryGetFiles();
        if (items is null) return;

        var paths = items
            .Select(item => item.TryGetLocalPath())
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Cast<string>()
            .ToList();

        if (paths.Count > 0)
        {
            if (Vm.IsNotesSection)
            {
                Vm.NotesVm.AddPaths(paths);
            }
            else
            {
                Vm.AddPaths(paths);
            }
        }
    }

    private async void OnBrowseInputFolderClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        try
        {
            var folder = await PickFolderAsync("Seleccionar carpeta de entrada predeterminada", Vm.DefaultInputFolder);
            if (!string.IsNullOrWhiteSpace(folder))
            {
                Vm.DefaultInputFolder = folder;
            }
        }
        catch (Exception ex)
        {
            Vm.AppendLog($"[Entrada] No se pudo abrir el selector de carpeta: {ex.Message}");
        }
    }

    private async void OnBrowseOutputFolderClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        try
        {
            var folder = await PickFolderAsync("Seleccionar carpeta de salida predeterminada", Vm.DefaultOutputFolder);
            if (!string.IsNullOrWhiteSpace(folder))
            {
                Vm.DefaultOutputFolder = folder;
            }
        }
        catch (Exception ex)
        {
            Vm.AppendLog($"[Salida] No se pudo abrir el selector de carpeta: {ex.Message}");
        }
    }

    private async void OnAddFilesClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;

        IStorageFolder? startFolder = null;
        if (!string.IsNullOrWhiteSpace(Vm.DefaultInputFolder) && Directory.Exists(Vm.DefaultInputFolder))
        {
            startFolder = await StorageProvider.TryGetFolderFromPathAsync(Vm.DefaultInputFolder);
        }

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Añadir archivos al lote",
            AllowMultiple = true,
            SuggestedStartLocation = startFolder
        });

        var paths = files
            .Select(f => f.TryGetLocalPath())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Cast<string>()
            .ToList();

        if (paths.Count > 0)
        {
            Vm.AddPaths(paths);
        }
    }

    private void OnOpenOutputFolderClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null || string.IsNullOrWhiteSpace(Vm.DefaultOutputFolder)) return;
        OpenFolderInExplorer(Vm.DefaultOutputFolder);
    }

    private void OnOpenPortableBinClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        OpenFolderInExplorer(Vm.EnginesVm.PortableBinPath);
    }

    private async Task<string?> PickFolderAsync(string title, string? initialPath)
    {
        IStorageFolder? startFolder = null;
        var candidateDir = ResolveNearestExistingDirectory(initialPath);
        if (!string.IsNullOrWhiteSpace(candidateDir))
        {
            try
            {
                startFolder = await StorageProvider.TryGetFolderFromPathAsync(candidateDir);
            }
            catch
            {
                startFolder = null;
            }
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = startFolder
        });

        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    private static string? ResolveNearestExistingDirectory(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            try
            {
                var current = path.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                while (!string.IsNullOrWhiteSpace(current))
                {
                    if (Directory.Exists(current))
                    {
                        return current;
                    }

                    var parent = Path.GetDirectoryName(current);
                    if (string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }

                    current = parent;
                }
            }
            catch
            {
                // Ignorar rutas con caracteres inválidos o unidades inaccesibles.
            }
        }

        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return !string.IsNullOrWhiteSpace(docs) && Directory.Exists(docs) ? docs : null;
    }

    private static void OpenFolderInExplorer(string folderPath)
    {
        try
        {
            Directory.CreateDirectory(folderPath);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{folderPath}\"",
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell launch errors.
        }
    }
}
