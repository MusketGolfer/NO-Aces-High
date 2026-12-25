using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NOAcesHigh;

/// <summary>
/// Whole looks kept by squadron: BepInEx/config/NOAcesHigh/LiveryLooks/NAME.json, written by the Liveries page. A look is
/// about the squadron and holds on every aircraft it flies; where marks go on an aircraft type is a profile
/// (LiveryProfiles) and holds for every squadron. Whose word counts for a squadron's paint, first to last: a livery
/// chosen in its file (never painted over), the look saved here, what a returning rival wore, "generatedLivery" and
/// "liveryStyle" in its file, and then what the mod rolls from its name.
/// </summary>
internal static class LiveryLooks
{
    private static string Folder => Path.Combine(BepInEx.Paths.ConfigPath, "NOAcesHigh", "LiveryLooks");
    internal static string FileOf(string squadron) => Path.Combine(Folder, string.Concat((squadron ?? "").Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.') + ".json");
    private static Dictionary<string, LiverySpec> _all;

    private static Dictionary<string, LiverySpec> All()
    {
        if (_all != null) return _all;
        _all = new Dictionary<string, LiverySpec>();
        if (!Directory.Exists(Folder)) return _all;
        foreach (var file in Directory.GetFiles(Folder, "*.json"))
            try
            {
                var o = JObject.Parse(File.ReadAllText(file));
                string name = (string)o["squadron"];
                var problems = new List<string>();
                var spec = LiverySpec.Read(o["generatedLivery"], problems);
                foreach (var p in problems) Plugin.Log.LogWarning($"Livery look {file}: {p}");
                if (!string.IsNullOrWhiteSpace(name) && spec != null) _all[name] = spec;
                else Plugin.Log.LogWarning($"Livery look {file}: needs \"squadron\" and \"generatedLivery\"; ignored.");
            }
            catch (Exception ex) { Plugin.Log.LogWarning($"Livery look {file}: {ex.Message}"); }
        return _all;
    }

    internal static void Reload() => _all = null;

    /// <summary>The look the player saved for a squadron, or null.</summary>
    internal static LiverySpec Saved(string squadron) => squadron != null && All().TryGetValue(squadron, out var s) ? s : null;

    /// <summary>The settled look of a squadron outside a fight: saved, remembered, or from its file.</summary>
    internal static LiverySpec Known(string squadron) =>
        squadron == null ? null : Saved(squadron) ?? Rivals.LookOf(squadron) ?? Squadrons.Handmade.FirstOrDefault(d => d.Squadron == squadron)?.GeneratedLivery;

    /// <summary>The look for a flight. A client goes by what the host sent, if anything.</summary>
    internal static LiverySpec For(ActiveEncounter enc) => enc.Look ?? (enc.FromHost ? null : Saved(enc.SquadronName) ?? Rivals.LookOf(enc.SquadronName)) ?? enc.Def?.GeneratedLivery;

    /// <summary>What other players must be told of a flight's look because they cannot work it out: null if they can.</summary>
    internal static string ToSend(ActiveEncounter enc)
    {
        if (Saved(enc.SquadronName) == null && Rivals.LookOf(enc.SquadronName) == null && !(LiveryOptions.OwnMix && enc.Def?.LiveryStyle == null && enc.Def?.GeneratedLivery?.Style == null)) return null;
        return LiveryForge.RecipeFor(enc).ToSpec().ToJson().ToString(Formatting.None);
    }

    internal static string Save(string squadron, LiverySpec look)
    {
        string file = FileOf(squadron);
        try
        {
            Directory.CreateDirectory(Folder);
            string tmp = file + ".tmp";
            File.WriteAllText(tmp, new JObject { ["squadron"] = squadron, ["generatedLivery"] = look.ToJson() }.ToString(Formatting.Indented));
            if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
            All()[squadron] = look;
            return $"Saved: {squadron} will look like this from its next flight on.";
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"Livery look {file}: {ex.Message}"); return "Could not save: " + ex.Message; }
    }

    internal static string Forget(string squadron)
    {
        try
        {
            string file = FileOf(squadron);
            if (File.Exists(file)) File.Delete(file);
            All().Remove(squadron);
            return $"{squadron} is back to its own look.";
        }
        catch (Exception ex) { return "Could not remove it: " + ex.Message; }
    }
}
