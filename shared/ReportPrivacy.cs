using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BloxCode.Core;

/// <summary>What stays out of the report a person sends to whoever helps: who they are, what they play and the programs they use.</summary>
public static class ReportPrivacy
{
    /// <summary>The settings without what says which games are played or which programs are used.</summary>
    public static string SettingsText()
    {
        var options = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
        var json = JsonSerializer.SerializeToNode(Store.Settings, options)!.AsObject();
        json[nameof(Settings.PinnedGames)] = Store.Settings.PinnedGames.Count;
        json[nameof(Settings.GameProfiles)] = Store.Settings.GameProfiles.Count;
        json[nameof(Settings.Integrations)] = Store.Settings.Integrations.Count;
        json[nameof(Settings.CustomIcon)] = Store.Settings.CustomIcon is not null;
        if (json[nameof(Settings.Optimizer)] is System.Text.Json.Nodes.JsonObject optimizer)
            optimizer[nameof(OptimizerSettings.BackgroundApps)] = Store.Settings.Optimizer.BackgroundApps.Count;
        return json.ToJsonString(options);
    }

    /// <summary>
    /// Takes the user name out of folder paths (also as JSON writes them, with \\), and place IDs,
    /// server IDs and addresses out of the lines that say which game was joined.
    /// </summary>
    public static string Mask(string text)
    {
        text = Logger.Mask(text);
        text = Regex.Replace(text, @"(?i)(\\{1,2}Users\\{1,2})[^\\/:*?""<>|\r\n]+", "$1***");
        text = Regex.Replace(text, @"(/home/)[^/\s:""']+", "$1***");
        // In a link, and as JSON writes it: placeId=1, "placeId":1, "placeId" : "1".
        text = Regex.Replace(text, $@"(?i)((?:placeId|universeId|userId|browserTrackerId){Logger.Between}|\bplace )\d+", "$1***");
        text = Regex.Replace(text, @"(?i)\b[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\b", "***");
        return Regex.Replace(text, @"\b(?:\d{1,3}\.){3}\d{1,3}\b(?!\.\d)", "***");
    }
}
