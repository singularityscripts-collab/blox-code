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
                catch (Exception ex) when (IsHeld(ex) && attempt < attempts && !new FileInfo(path).IsReadOnly)   // Waiting won't change that.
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

    /// <summary>
    /// Copies over whatever is there. "Read only" stays behind: a mod from a zip or a pen drive often
    /// has it, and the copy couldn't be changed or taken out again.
    /// </summary>
    public static void Copy(string source, string target)
    {
        AllowChanges(target);
        File.Copy(source, target, overwrite: true);
        AllowChanges(target);
    }

    public static void Delete(string path)
    {
        AllowChanges(path);
        File.Delete(path);
    }

    /// <summary>The folder and all in it, read-only files included: one is enough to leave it half deleted.</summary>
    public static void DeleteFolder(string folder)
    {
        // A junction inside is removed as such, never walked through.
        var all = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var item in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", all))
            if (item.Attributes.HasFlag(FileAttributes.ReadOnly))
                item.Attributes &= ~FileAttributes.ReadOnly;
        Directory.Delete(folder, recursive: true);
    }

    /// <summary>Takes "read only" off a file, if it is there and has it.</summary>
    public static void AllowChanges(string path)
    {
        var file = new FileInfo(path);
        if (file.Exists && file.IsReadOnly)
            file.IsReadOnly = false;
    }

    /// <summary>What went wrong with a file, in words for the person at the screen: the system's own are in English and about paths.</summary>
    public static string Explain(Exception ex) => ex switch
    {
        // ERROR_DISK_FULL and ERROR_HANDLE_DISK_FULL; on Linux the number is errno: ENOSPC and EDQUOT.
        IOException when (OperatingSystem.IsWindows() ? ex.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027) : ex.HResult is 28 or 122)
            => L.T("There is no room left on the disk."),
        // ERROR_SHARING_VIOLATION and ERROR_LOCK_VIOLATION.
        IOException when OperatingSystem.IsWindows() && ex.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021)
            => L.T("Another program is holding the file."),
        UnauthorizedAccessException => L.T("The file, or the folder it is in, can't be changed. It may be read-only."),
        _ => ex.Message,
    };

    /// <summary>Windows says "access denied" too when the file to replace is open somewhere.</summary>
    private static bool IsHeld(Exception ex) => ex is IOException and not (FileNotFoundException or DirectoryNotFoundException) or UnauthorizedAccessException;
}
