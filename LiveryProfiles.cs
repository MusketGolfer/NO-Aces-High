using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace NOAcesHigh;

#pragma warning disable CS0649 // filled by Json.NET

/// <summary>
/// Where marks go on one aircraft type, written down: a small JSON file anyone can edit. Every spot stands on its own, so
/// a correction to one leaves the rest to the mod. Looked for in this order, spot by spot: the player's own
/// (BepInEx/config/NOAcesHigh/LiveryProfiles), the mod's own (LiveryProfiles beside the plugin), ones that other mods
/// bring (a folder AcesLiveryProfiles anywhere under BepInEx/plugins), and then what the mod works out itself.
/// </summary>
internal sealed class LiveryProfile
{
    internal const int CurrentVersion = 1;

    [JsonProperty("profileVersion")] public int Version = CurrentVersion;
    [JsonProperty("aircraft")] public string Aircraft;          // the airframe's key (never its display name alone)
    [JsonProperty("aircraftName")] public string AircraftName;  // for people
    [JsonProperty("mod")] public string Mod;                    // the plugin that brings the aircraft, if known
    [JsonProperty("gameVersion")] public string GameVersion;
    [JsonProperty("fingerprint")] public string Fingerprint;    // of the shape it was measured on
    [JsonProperty("madeBy")] public string MadeBy;
    [JsonProperty("frame")] public string Frame = "metres from the aircraft's origin: x right, y up, z forward, as it flies";
    [JsonProperty("exclude")] public List<Exclusion> Exclude;
    [JsonProperty("spots")] public List<Spot> Spots = new();

    /// <summary>Skin never to mark: a part or renderer by name, or everything inside a box.</summary>
    internal sealed class Exclusion
    {
        [JsonProperty("part")] public string Part;
        [JsonProperty("renderer")] public string Renderer;
        [JsonProperty("min")] public float[] Min;
        [JsonProperty("max")] public float[] Max;
    }

    internal sealed class Spot
    {
        [JsonProperty("id")] public string Id;                  // fin-left, side-right, nose-left, wing-right...
        [JsonProperty("enabled")] public bool Enabled = true;   // false: nothing is ever put here
        [JsonProperty("position")] public float[] Position;
        [JsonProperty("normal")] public float[] Normal;
        [JsonProperty("up")] public float[] Up;
        [JsonProperty("width")] public float Width;             // the most a mark may cover, metres
        [JsonProperty("height")] public float Height;
        [JsonProperty("depth")] public float Depth;             // how far the skin may curve away, metres
        [JsonProperty("maxAngle")] public float MaxAngle = 58f; // how far it may turn away, degrees
        [JsonProperty("marks")] public string[] Marks;          // emblem, number; unset: either
        [JsonProperty("part")] public string Part;              // what it sits on, and where on it: finds the place again
        [JsonProperty("renderer")] public string Renderer;      // when an update moves the part
        [JsonProperty("onPart")] public float[] OnPart;         // position, normal and up in the renderer's own frame

        internal bool Takes(string mark) => Marks == null || Marks.Length == 0 || Marks.Contains(mark, StringComparer.OrdinalIgnoreCase);
    }
}

internal static class LiveryProfiles
{
    internal static string UserFolder => Path.Combine(BepInEx.Paths.ConfigPath, "NOAcesHigh", "LiveryProfiles");
    private static string ShippedFolder => Path.Combine(Path.GetDirectoryName(typeof(LiveryProfiles).Assembly.Location) ?? "", "LiveryProfiles");

    internal sealed class Source { public string Kind, File; public LiveryProfile Profile; }

    private static List<Source> _all;
    /// <summary>Goes up when profiles are read again or saved: what was made from the old ones is made anew.</summary>
    internal static int Revision { get; private set; }

    internal static void Reload() { _all = null; Revision++; }

    private static List<Source> All()
    {
        if (_all != null) return _all;
        _all = new List<Source>();
        void Folder(string kind, string dir)
        {
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                try
                {
                    var p = JsonConvert.DeserializeObject<LiveryProfile>(File.ReadAllText(file));
                    if (p == null || string.IsNullOrWhiteSpace(p.Aircraft)) { Plugin.Log.LogWarning($"Livery profile {file}: no \"aircraft\"; ignored."); continue; }
                    if (p.Version > LiveryProfile.CurrentVersion) { Plugin.Log.LogWarning($"Livery profile {file}: made for a newer version of the mod; ignored."); continue; }
                    p.Spots ??= new();
                    _all.Add(new Source { Kind = kind, File = file, Profile = p });
                }
                catch (Exception ex) { Plugin.Log.LogWarning($"Livery profile {file}: {ex.Message}"); }
        }
        Folder("your own", UserFolder);
        Folder("the mod's", ShippedFolder);
        try { foreach (var dir in Directory.GetDirectories(BepInEx.Paths.PluginPath, "AcesLiveryProfiles", SearchOption.AllDirectories).OrderBy(d => d, StringComparer.OrdinalIgnoreCase)) Folder("an add-on's", dir); }
        catch (Exception ex) { Plugin.Log.LogInfo("Livery profiles of other mods: " + ex.Message); }
        return _all;
    }

    /// <summary>The profiles for an aircraft, best first (main thread; the result may go to a worker).</summary>
    internal static List<Source> For(string aircraft) => All().Where(s => string.Equals(s.Profile.Aircraft, aircraft, StringComparison.OrdinalIgnoreCase)).ToList();

    internal enum Answer { None, Off, Use }

    /// <summary>
    /// What the profiles say about one spot. A profile measured on another version of the aircraft is followed only if the
    /// part it names is still there and the place on it is still skin; otherwise it is passed over, with a warning.
    /// </summary>
    internal static Answer Find(List<Source> sources, string id, string mark, LiverySurface s, LiveryPlacement place, out LiverySpot spot, Action<string> warn)
    {
        spot = null;
        foreach (var src in sources)
        {
            var p = src.Profile.Spots.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
            if (p == null) continue;
            if (!p.Enabled) return Answer.Off;
            if (!p.Takes(mark)) continue;
            string where = $"{src.Kind} profile, spot {id}";
            if (p.Position is not { Length: 3 } || p.Normal is not { Length: 3 } || !(p.Width > 0.05f) || !(p.Height > 0.05f)) { warn($"{where}: position, normal, width and height are needed; passed over."); continue; }
            var f = LiveryFrame.Make(V(p.Position, 0), V(p.Normal, 0), p.Up is { Length: 3 } ? V(p.Up, 0) : Vector3.up, p.Width, p.Height, p.Depth, Mathf.Clamp(p.MaxAngle, 10f, 85f));
            bool stale = !string.IsNullOrEmpty(src.Profile.Fingerprint) && src.Profile.Fingerprint != s.Fingerprint;
            if (stale)
            {
                var same = s.Renderers.Where(r => r.Name == p.Renderer && (p.Part == null || r.Part == p.Part)).ToList();
                if (p.OnPart is not { Length: 9 } || same.Count != 1)
                {
                    warn($"{where}: the aircraft has changed since it was measured and {(same.Count > 1 ? "more than one part is" : "no part is")} called {p.Part}/{p.Renderer}; passed over.");
                    continue;
                }
                var m = same[0].ToAircraft;
                f = LiveryFrame.Make(m.MultiplyPoint3x4(V(p.OnPart, 0)), m.MultiplyVector(V(p.OnPart, 3)), m.MultiplyVector(V(p.OnPart, 6)), p.Width, p.Height, p.Depth, Mathf.Clamp(p.MaxAngle, 10f, 85f));
            }
            if (!place.Stands(ref f, out int rend)) { warn($"{where}: there is no skin there{(stale ? " any more (the aircraft has changed)" : "")}; passed over."); continue; }
            if (stale) warn($"{where}: measured on another version of the aircraft; moved with its part. Check it on the Liveries page.");
            spot = new LiverySpot { Id = id, Frame = f, Rend = rend, Score = 9f, Fit = 1f, Source = src.Kind + " profile" + (stale ? ", moved with its part" : "") };
            return Answer.Use;
        }
        return Answer.None;
    }

    private static Vector3 V(float[] a, int at) => new(a[at], a[at + 1], a[at + 2]);
    private static float[] A(params Vector3[] v) => v.SelectMany(x => new[] { x.x, x.y, x.z }).Select(x => Mathf.Round(x * 10000f) / 10000f).ToArray();

    // ---- the player's corrections -----------------------------------------------------------------------------

    internal static string UserFile(string aircraft) => Path.Combine(UserFolder, string.Concat(aircraft.Split(Path.GetInvalidFileNameChars())) + ".json");

    /// <summary>The file the player's corrections for an aircraft are in, or would be written to.</summary>
    internal static string FileFor(string aircraft) => All().FirstOrDefault(x => x.Kind == "your own" && string.Equals(x.Profile.Aircraft, aircraft, StringComparison.OrdinalIgnoreCase))?.File ?? UserFile(aircraft);

    /// <summary>Writes one spot to the player's own profile and leaves everything else in the file alone. frame null: switch the spot off.</summary>
    internal static string SaveSpot(AircraftDefinition def, LiverySurface s, string id, LiveryFrame? frame, int rend)
    {
        string key = AirframeChecklist.Key(def), file = UserFile(key);
        var p = All().FirstOrDefault(x => x.Kind == "your own" && string.Equals(x.Profile.Aircraft, key, StringComparison.OrdinalIgnoreCase));
        if (p != null) file = p.File;
        var profile = p?.Profile ?? new LiveryProfile { Aircraft = key, MadeBy = "the Liveries page" };
        // Spots measured on another version of the aircraft would be taken for measurements on this one.
        string note = "";
        if (!string.IsNullOrEmpty(profile.Fingerprint) && profile.Fingerprint != s.Fingerprint)
        {
            var surface = s;
            var place = new LiveryPlacement(surface, namedOnly: true);
            foreach (var old in profile.Spots.Where(x => x.Enabled && x.Id != id).ToList())
                if (Find(new List<Source> { p }, old.Id, old.Marks?.FirstOrDefault() ?? "emblem", surface, place, out var moved, _ => { }) == Answer.Use) Fill(old, surface, moved.Frame, moved.Rend);
                else { profile.Spots.Remove(old); note += $" Dropped {old.Id}: it no longer fits the aircraft."; }
        }
        profile.Version = LiveryProfile.CurrentVersion; profile.AircraftName = def.unitName; profile.Fingerprint = s.Fingerprint; profile.GameVersion = Application.version;
        var spot = profile.Spots.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
        if (spot == null) profile.Spots.Add(spot = new LiveryProfile.Spot { Id = id });
        spot.Enabled = frame != null;
        if (frame is { } f) Fill(spot, s, f, rend);
        return Write(file, profile) + note;
    }

    private static void Fill(LiveryProfile.Spot spot, LiverySurface s, LiveryFrame f, int rend)
    {
        spot.Position = A(f.At); spot.Normal = A(f.Normal); spot.Up = A(f.Up);
        spot.Width = R(f.Width); spot.Height = R(f.Height); spot.Depth = R(f.Depth); spot.MaxAngle = R(f.MaxAngle);
        var r = s.Renderers[Mathf.Clamp(rend, 0, s.Renderers.Length - 1)];
        spot.Part = r.Part; spot.Renderer = r.Name;
        var m = r.FromAircraft;
        spot.OnPart = A(m.MultiplyPoint3x4(f.At), m.MultiplyVector(f.Normal), m.MultiplyVector(f.Up));
    }

    private static float R(float x) => Mathf.Round(x * 1000f) / 1000f;

    /// <summary>Takes one spot out of the player's profile: it is worked out by the mod again.</summary>
    internal static string ClearSpot(string aircraft, string id)
    {
        var p = All().FirstOrDefault(x => x.Kind == "your own" && string.Equals(x.Profile.Aircraft, aircraft, StringComparison.OrdinalIgnoreCase));
        if (p == null || p.Profile.Spots.RemoveAll(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)) == 0) return "Nothing saved for " + id + ".";
        return Write(p.File, p.Profile);
    }

    private static string Write(string file, LiveryProfile p)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string tmp = file + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(p, Formatting.Indented, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore }));
            if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file); // never without a whole file
            Reload();
            return "Saved to " + Path.GetFileName(file) + ".";
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"Livery profile {file}: {ex.Message}"); Reload(); return "Could not save: " + ex.Message; }
    }
}
