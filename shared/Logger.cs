using System.Text;

namespace BloxCode.Core;

public static class Logger
{
    private static readonly object Sync = new();
    private static StreamWriter? _writer;

    public static string? FilePath { get; private set; }

    public static void Initialize()
    {
        try
        {
            Directory.CreateDirectory(Paths.Logs);
            FilePath = Path.Combine(Paths.Logs, $"BloxCode_{DateTime.Now:yyyyMMdd'T'HHmmss}_{Environment.ProcessId}.log");
            _writer = new StreamWriter(FilePath, append: false, Encoding.UTF8) { AutoFlush = true };
            Prune();
        }
        catch
        {
            // Logging must never take the app down.
        }
    }

    public static void Info(string ident, string message) => Write("INFO", ident, message);
    public static void Warn(string ident, string message) => Write("WARN", ident, message);
    public static void Error(string ident, Exception ex) => Write("ERROR", ident, ex.ToString());

    /// <summary>What may stand between a name and its value, in a link or in JSON (also JSON inside JSON, or inside a link).</summary>
    internal const string Between = @"(?:\\*""|%22)?\s*(?:=|:|%3D|%3A)\s*(?:\\*""|%22)?";

    /// <summary>
    /// A roblox-player: link carries a one-time login ticket (gameinfo:…); whoever reads a log someone
    /// shared for support could sign in with it, so it never reaches the file. Nor does the code of a
    /// private server, which would let them in (plain, URL-encoded inside placelauncherurl, or in JSON).
    /// </summary>
    public static string Mask(string message)
    {
        if (message.Contains("gameinfo:", StringComparison.OrdinalIgnoreCase))
            message = System.Text.RegularExpressions.Regex.Replace(message, @"(?i)(gameinfo:)[^+\s""']+", "$1***");
        if (message.Contains("code", StringComparison.OrdinalIgnoreCase))
            message = System.Text.RegularExpressions.Regex.Replace(message, $@"(?i)((?:linkCode|accessCode){Between}|(?:[?&]|%3F|%26)code(?:=|%3D))[^&%+\s""'\\]+", "$1***");
        return message;
    }

    private static void Write(string level, string ident, string message)
    {
        string line = $"{DateTime.Now:HH:mm:ss.fff} [{level}] [{ident}] {Mask(message)}";
        System.Diagnostics.Debug.WriteLine(line);
        lock (Sync)
        {
            try { _writer?.WriteLine(line); } catch { }
        }
    }

    private static void Prune()
    {
        var threshold = DateTime.Now.AddDays(-7);
        foreach (var file in Directory.EnumerateFiles(Paths.Logs, "*.log"))
        {
            try
            {
                if (File.GetLastWriteTime(file) < threshold)
                    File.Delete(file);
            }
            catch { }
        }
    }
}
