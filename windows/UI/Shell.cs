using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>
/// Opening folders/links and touching the clipboard both fail in ordinary situations (no default
/// browser, another app holding the clipboard). These helpers turn that into a message, not a crash.
/// </summary>
public static class Shell
{
    public static void Open(string target, Window? owner = null)
    {
        try
        {
            if (!target.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !target.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) && !File.Exists(target))
                Directory.CreateDirectory(target);
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            // Of an address, only the site: the rest may hold a code for one use. The message repeats it whole, so only its number.
            Logger.Warn("Shell::Open", $"{(Uri.TryCreate(target, UriKind.Absolute, out var uri) && !uri.IsFile ? $"{uri.Scheme}://{uri.Host}" : target)}: {ex.GetType().Name} {(ex as System.ComponentModel.Win32Exception)?.NativeErrorCode ?? ex.HResult}");
            MessageDialog.Show(owner, L.T("Couldn't open that"), $"{target}\n\n{ex.Message}");
        }
    }

    /// <summary>Asks where to save the report for whoever is helping, writes it and shows it in its folder.</summary>
    public static async Task SaveReportAsync(Window? owner)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = L.T("Save a report"),
            FileName = Diagnostics.SuggestedName,
            InitialDirectory = Paths.Desktop,
            Filter = "Zip (*.zip)|*.zip",
        };
        if (dialog.ShowDialog(owner) != true)
            return;
        try
        {
            await Diagnostics.WriteAsync(dialog.FileName);
            string explorer = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            Process.Start(new ProcessStartInfo(explorer, $"/select,\"{dialog.FileName}\""))?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Logger.Error("Shell::SaveReport", ex);
            MessageDialog.Show(owner, L.T("Couldn't save the report"), SafeFile.Explain(ex));
        }
    }

    /// <summary>Copies text, retrying briefly while another app has the clipboard open.</summary>
    public static bool TryCopy(string text)
    {
        for (int attempt = 1; attempt <= 5; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, copy: true);
                return true;
            }
            catch (COMException ex) when (attempt < 5)
            {
                Logger.Warn("Shell::TryCopy", $"Clipboard busy (attempt {attempt}): {ex.Message}");
                Thread.Sleep(60);
            }
            catch (COMException ex)
            {
                Logger.Warn("Shell::TryCopy", $"Clipboard unavailable: {ex.Message}");
            }
        }
        return false;
    }
}
