using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ConversorUniversal.App.ViewModels;

namespace ConversorUniversal.App.Views;

public partial class NotesToMarkdownView : UserControl
{
    public NotesToMarkdownView()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private NotesToMarkdownViewModel? Vm => DataContext as NotesToMarkdownViewModel;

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
            .Select(i => i.TryGetLocalPath())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Cast<string>()
            .ToList();

        if (paths.Count > 0)
        {
            Vm.AddPaths(paths);
            e.Handled = true;
        }
    }

    private async void OnAddFilesClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;

        try
        {
            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Seleccionar apuntes (PDF, imágenes o documentos)",
                AllowMultiple = true,
                FileTypeFilter =
                [
                    new FilePickerFileType("Apuntes compatibles")
                    {
                        Patterns = ["*.pdf", "*.jpg", "*.jpeg", "*.png", "*.webp", "*.heic", "*.heif", "*.bmp", "*.tif", "*.tiff", "*.docx", "*.odt", "*.pptx", "*.odp"]
                    },
                    FilePickerFileTypes.All
                ]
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
        catch
        {
            // Ignore picker cancellation/errors safely.
        }
    }

    private async void OnCopyMarkdownClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null || string.IsNullOrWhiteSpace(Vm.PreviewMarkdown)) return;
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) return;

        try
        {
            await clipboard.SetTextAsync(Vm.PreviewMarkdown);
            await Vm.NotifyCopiedFeedbackAsync();
        }
        catch
        {
            // Ignore clipboard access errors safely.
        }
    }
}
