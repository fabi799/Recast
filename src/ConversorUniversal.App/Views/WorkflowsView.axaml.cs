using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ConversorUniversal.App.ViewModels;

namespace ConversorUniversal.App.Views;

public partial class WorkflowsView : UserControl
{
    public WorkflowsView()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private WorkflowsViewModel? Vm => DataContext as WorkflowsViewModel;

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (Vm is null) return;
        var files = e.DataTransfer.TryGetFiles();
        if (files is null) return;

        var paths = files
            .Select(f => f.TryGetLocalPath())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Cast<string>()
            .ToList();

        if (paths.Count > 0)
        {
            Vm.AddInputFiles(paths);
        }
    }

    private async void OnPickWorkflowInputFilesClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Seleccionar archivos para el flujo",
            AllowMultiple = true
        });

        var paths = files
            .Select(f => f.TryGetLocalPath())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Cast<string>()
            .ToList();

        if (paths.Count > 0)
        {
            Vm.AddInputFiles(paths);
        }
    }

    private async void OnImportWorkflowClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Importar receta de flujo (.json)",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Receta JSON") { Patterns = ["*.json"] }]
        });

        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
        {
            Vm.ImportWorkflowFromJson(path);
        }
    }

    private async void OnExportWorkflowClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Exportar receta de flujo (.json)",
            SuggestedFileName = "mi-flujo-recast.json",
            DefaultExtension = "json",
            FileTypeChoices = [new FilePickerFileType("Receta JSON") { Patterns = ["*.json"] }]
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
        {
            Vm.ExportCurrentWorkflowToJson(path);
        }
    }
}
