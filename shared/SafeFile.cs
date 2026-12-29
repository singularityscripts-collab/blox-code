namespace BloxCode.Core;

/// <summary>
/// Reading and writing the small files Blox Code keeps (settings, state, history, tools, notes). An
/// antivirus or another Blox Code may have one open for a moment, and the power may go off halfway.
/// </summary>
public static class SafeFile
{
    private static readonly TimeSpan Between = TimeSpan.FromMilliseconds(100);

    /// <summary>The whole text, trying again for about a second when another program holds the file.</summary>
    /// <exception cref="IOException">It is there and couldn't be read: not the same as empty.</exception>
    public static string ReadText(string path, int attempts = 10)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                // Shared in every way, so that whoever reads never keeps the other from saving.
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (Exception ex) when (IsHeld(ex) && attempt < attempts)
            {
                Thread.Sleep(Between);
            }
        }
    }

    /// <summary>
    /// Writes a sibling file and swaps it in: whatever happens, there is a whole file, the old one or
    /// the new. It is on the disk before the swap; otherwise a power cut can leave a file full of zeros.
    /// </summary>
    public static void WriteText(string path, string text, int attempts = 10)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = $"{path}.{Environment.ProcessId}.tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
                stream.Flush(flushToDisk: true);
            }
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(temp, path, overwrite: true);
                    return;
                }
                catch (Exception ex) when (IsHeld(ex) && attempt < attempts)
                {
                    Thread.Sleep(Between);
                }
            }
        }
        catch
        {
            try { File.Delete(temp); } catch { }
            throw;
        }
    }

    /// <summary>Windows says "access denied" too when the file to replace is open somewhere.</summary>
    private static bool IsHeld(Exception ex) => ex is IOException and not (FileNotFoundException or DirectoryNotFoundException) or UnauthorizedAccessException;
}
