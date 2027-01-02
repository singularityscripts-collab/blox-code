using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace BloxCode.Core;

/// <summary>The settings from Roblox's own menu that Blox Code can change before a game starts.</summary>
public sealed record RobloxGameSettings(
    double MouseSensitivity,   // camera sensitivity, 0.1–4
    double Volume,             // 0–1
    int Quality,               // 0 = automatic, 1–10 = the manual graphics level
    bool Fullscreen,
    bool PerformanceStats,
    bool ReducedMotion,
    bool InvertCamera);

/// <summary>
/// Roblox's GlobalBasicSettings_13.xml, the file behind its in-game settings menu, like Fishstrap's
/// "Global Basic Settings" editor. Roblox rewrites it when it closes, so changes are only made while
/// no Roblox window is open; only the text of those settings changes (the rest of the file stays
/// byte for byte), and a copy of the original is kept once.
/// The frame rate limit lives here too and Roblox follows it (measured with FrameMeter: 30 gives 30.0).
/// </summary>
public static class RobloxSettingsFile
{
    /// <summary>For tests, in a throwaway folder only: a copy of the file to work on instead of Roblox's own.</summary>
    private static readonly string? TestCopy = Paths.IsXdg && Environment.GetEnvironmentVariable("BLOXCODE_ROBLOX_SETTINGS") is { Length: > 0 } copy ? copy : null;

    public static string DefaultPath => TestCopy ?? Path.Combine(Paths.LocalAppData, "Roblox", "GlobalBasicSettings_13.xml");

    /// <summary>The frame rate limit: -1 is Roblox's default, otherwise one of its menu's values. Null when it isn't known.</summary>
    public static int? ReadFrameCap(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            return File.Exists(path) && Properties(XDocument.Parse(SafeFile.ReadText(path))).TryGetValue("FramerateCap", out var e)
                && int.TryParse(e.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int cap) ? cap : null;
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            Logger.Warn("RobloxSettingsFile::ReadFrameCap", ex.Message);
            return null;
        }
    }

    /// <summary>Only values Roblox's own menu offers. False when there is no such setting in the file, or it can't be written.</summary>
    public static bool WriteFrameCap(int cap, string? path = null) =>
        OptimizePlan.FrameCaps.Contains(cap) && ReadFrameCap(path) is not null && PutFrameCap(cap, path);

    /// <summary>Puts back a limit that was read from the file before, whoever chose it: not only the menu's values.</summary>
    internal static bool PutFrameCap(int cap, string? path = null) =>
        Change(path, set => set("FramerateCap", cap.ToString(CultureInfo.InvariantCulture)), $"FPS limit {cap}");

    public static RobloxGameSettings? Read(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path))
            return null;
        try
        {
            var doc = XDocument.Parse(SafeFile.ReadText(path), LoadOptions.PreserveWhitespace);
            var props = Properties(doc);
            double Float(string name, double fallback) => props.TryGetValue(name, out var e) && double.TryParse(e.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;
            bool Bool(string name) => props.TryGetValue(name, out var e) && e.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
            int quality = props.TryGetValue("SavedQualityLevel", out var q) && int.TryParse(q.Value, out int level) ? Math.Clamp(level, 0, 10) : 0;
            return new RobloxGameSettings(Float("MouseSensitivity", 1), Float("MasterVolume", 1), quality,
                Bool("Fullscreen"), Bool("PerformanceStatsVisible"), Bool("ReducedMotion"), Bool("CameraYInverted"));
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            Logger.Warn("RobloxSettingsFile::Read", ex.Message);
            return null;
        }
    }

    /// <summary>Writes the values into the file; false (logged) if it isn't there or can't be written.</summary>
    public static bool Write(RobloxGameSettings settings, string? path = null) => Change(path, set =>
    {
        string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        string B(bool v) => v ? "true" : "false";

        set("MouseSensitivity", F(Math.Clamp(settings.MouseSensitivity, 0.1, 4)));
        set("MasterVolume", F(Math.Clamp(settings.Volume, 0, 1)));
        int quality = Math.Clamp(settings.Quality, 0, 10);
        set("SavedQualityLevel", quality.ToString(CultureInfo.InvariantCulture));
        // The manual level also shows in GraphicsQualityLevel (1–21 scale); automatic leaves it to Roblox.
        if (quality > 0)
            set("GraphicsQualityLevel", (quality * 2 + 1).ToString(CultureInfo.InvariantCulture));
        set("Fullscreen", B(settings.Fullscreen));
        set("PerformanceStatsVisible", B(settings.PerformanceStats));
        set("ReducedMotion", B(settings.ReducedMotion));
        set("CameraYInverted", B(settings.InvertCamera));
    }, settings.ToString());

    private static bool Change(string? path, Action<Action<string, string>> change, string what)
    {
        // A run in a throwaway folder must not reach the real Roblox.
        if (path is null && Paths.IsXdg && TestCopy is null)
            return false;
        path ??= DefaultPath;
        if (!File.Exists(path))
            return false;
        try
        {
            // Only the text inside each setting's tag changes; every other byte stays as Roblox wrote it.
            string text = SafeFile.ReadText(path);
            string backup = path + ".bloxcode-backup";
            if (!File.Exists(backup))
                File.Copy(path, backup);
            void Set(string name, string value) =>
                text = System.Text.RegularExpressions.Regex.Replace(text,
                    "(<(\\w+) name=\"" + name + "\">)[^<]*(</\\2>)", m => m.Groups[1].Value + value + m.Groups[3].Value);
            change(Set);

            XDocument.Parse(text);   // still well-formed before it replaces the original
            // Some make it read only, so that Roblox keeps their FPS: it stays so after the change.
            bool locked = new FileInfo(path).IsReadOnly;
            try
            {
                SafeFile.AllowChanges(path);
                SafeFile.WriteText(path, text);
            }
            finally
            {
                if (locked)
                    File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
            }
            Logger.Info("RobloxSettingsFile::Write", $"Saved Roblox's settings: {what}");
            return true;
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            Logger.Warn("RobloxSettingsFile::Write", ex.Message);
            return false;
        }
    }

    /// <summary>The UserGameSettings item's properties by name.</summary>
    private static Dictionary<string, XElement> Properties(XDocument doc)
    {
        var item = doc.Root?.Elements("Item").FirstOrDefault(i => (string?)i.Attribute("class") == "UserGameSettings")
                   ?? throw new XmlException("No UserGameSettings in Roblox's settings file");
        var result = new Dictionary<string, XElement>();
        foreach (var prop in item.Element("Properties")?.Elements() ?? Enumerable.Empty<XElement>())
            if ((string?)prop.Attribute("name") is { } name)
                result.TryAdd(name, prop);
        return result;
    }
}
