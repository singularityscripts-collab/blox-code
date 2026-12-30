using Avalonia.Controls;
using Avalonia.Platform.Storage;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>
/// Choosing files with the desktop's own window. It may answer with a document that has no path here
/// (a portal does that); whoever asked always gets a path, through a copy when there has to be one.
/// </summary>
public static class Files
{
    /// <summary>Asks for a file and hands its path and name over. Nothing happens when none is chosen.</summary>
    public static async Task OpenAsync(Window window, string title, string kind, string[] patterns, Func<string, string, Task> use)
    {
        if (!window.StorageProvider.CanOpen)
        {
            await NoPickerAsync(window);
            return;
        }
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = new[] { new FilePickerFileType(kind) { Patterns = patterns } } });
        if (files.Count == 0)
            return;
        using var file = files[0];
        if (file.TryGetLocalPath() is { } path)
        {
            await use(path, file.Name);
            return;
        }
        await WithCopyAsync(async copy =>
        {
            await using (var source = await file.OpenReadAsync())
            await using (var output = File.Create(copy))
                await source.CopyToAsync(output);
            await use(copy, file.Name);
        });
    }

    /// <summary>Asks where to save, and writes there.</summary>
    /// <returns>The file's name, or null when nothing was saved.</returns>
    public static async Task<string?> SaveAsync(Window window, string title, string suggested, string kind, Func<string, Task> write)
    {
        if (!window.StorageProvider.CanSave)
        {
            await NoPickerAsync(window);
            return null;
        }
        string extension = Path.GetExtension(suggested);
        using var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title, SuggestedFileName = suggested, DefaultExtension = extension.TrimStart('.'), ShowOverwritePrompt = true,
            FileTypeChoices = new[] { new FilePickerFileType(kind) { Patterns = new[] { "*" + extension } } },
        });
        if (file is null)
            return null;
        if (file.TryGetLocalPath() is { } path)
            await write(path);
        else
            await WithCopyAsync(async copy =>
            {
                await write(copy);
                await using var source = File.OpenRead(copy);
                await using var output = await file.OpenWriteAsync();
                await source.CopyToAsync(output);
            });
        return file.Name;
    }

    private static async Task WithCopyAsync(Func<string, Task> use)
    {
        Directory.CreateDirectory(Paths.Cache);
        string copy = Path.Combine(Paths.Cache, $"picked-{Guid.NewGuid():N}");
        try
        {
            await use(copy);
        }
        finally
        {
            try { File.Delete(copy); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static Task NoPickerAsync(Window window) => MessageDialog.ShowAsync(window, L.T("No file picker here"),
        L.T("This desktop has no window for choosing files. Installing xdg-desktop-portal usually brings one."));
}
