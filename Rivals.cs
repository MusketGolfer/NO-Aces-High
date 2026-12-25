using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// Rivalry memory, kept by whoever decides the encounters (single player, or the host) in
/// BepInEx/config/NOAcesHigh/rivals.json.
///
/// A random squadron that leaves a fight with pilots still flying (driven off, or got away) is remembered: its name,
/// look, jet, survivors and the pilots it lost. When the next random squadron is rolled for that side, a remembered
/// one may come back instead (RivalReturnChance), its survivors flying again with replacements for the fallen, a
/// tier better for every meeting it lost pilots in (up to tier 3). A squadron wiped out is gone for good.
///
/// Every squadron, handmade or not, also gets lines for the rematch: "Rematch" variants when it has met this side
/// before, "Grudge" when it has lost pilots to them, with {fallen} for a pilot it lost and {meetings} for how many
/// times it has fought them.
/// </summary>
internal static class Rivals
{
    internal sealed class Pilot
    {
        public string Callsign, Name;
        public bool Lead;
        public int? Number; // on the aircraft
    }

    internal sealed class Rival
    {
        public string Name, Title, Unit, Designation, Colour, Shape, Scheme, Side, Aircraft;
        public int Tier, Size, Meetings, Losses;
        public List<Pilot> Survivors = new();
        public List<string> Fallen = new();  // callsigns, most recent last
        public string LastOutcome;            // withdraw / escaped / defeated
        public string LastMet;
        public Newtonsoft.Json.Linq.JObject Livery; // what a random squadron wore, in full: it comes back in the same paint
        public bool Gone;                     // wiped out: never comes back
    }

    private sealed class Store
    {
        public Dictionary<string, Rival> Squadrons = new();
    }

    internal static bool _testing; // the record-mode rivalry test itself
    private static Store _s;
    private static string FilePath => Path.Combine(BepInEx.Paths.ConfigPath, "NOAcesHigh", "rivals.json");

    private static Store Current
    {
        get
        {
            if (_s != null) return _s;
            try { _s = File.Exists(FilePath) ? JsonConvert.DeserializeObject<Store>(File.ReadAllText(FilePath)) : null; }
            catch (Exception ex) { Plugin.Log.LogWarning("Rivals: could not read rivals.json, starting fresh: " + ex.Message); }
            _s ??= new Store();
            _s.Squadrons ??= new Dictionary<string, Rival>();
            return _s;
        }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, JsonConvert.SerializeObject(Current, Formatting.Indented));
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Rivals: could not save: " + ex.Message); }
    }

    internal static void ResetAll()
    {
        _s = new Store();
        Save();
    }

    private static string Roman(int n)
    {
        var parts = new (int value, string text)[] { (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I") };
        var sb = new System.Text.StringBuilder();
        foreach (var (value, text) in parts) while (n >= value) { sb.Append(text); n -= value; }
        return sb.ToString();
    }

    /// <summary>Drops a squadron from memory (record-mode tests clean up after themselves).</summary>
    internal static void Forget(string squadron)
    {
        if (squadron != null && Current.Squadrons.Remove(squadron)) Save();
    }

    private static readonly Dictionary<string, (Newtonsoft.Json.Linq.JObject from, LiverySpec look)> Looks = new();

    /// <summary>The paint a remembered random squadron wore, or null. Squadrons with a file go by their file.</summary>
    internal static LiverySpec LookOf(string squadron)
    {
        if (Find(squadron)?.Livery is not { } o) return null;
        if (!Looks.TryGetValue(squadron, out var got) || got.from != o) Looks[squadron] = got = (o, LiverySpec.Read(o, null));
        return got.look;
    }

    /// <summary>The numbers a squadron's surviving pilots wore, by callsign.</summary>
    internal static Dictionary<string, int> NumbersOf(string squadron) =>
        Find(squadron)?.Survivors.Where(p => p.Number != null && p.Callsign != null).GroupBy(p => p.Callsign).ToDictionary(g => g.Key, g => g.First().Number.Value) ?? new Dictionary<string, int>();

    internal static Rival Find(string squadron) =>
        squadron != null && Current.Squadrons.TryGetValue(squadron, out var r) ? r : null;

    /// <summary>Remembered squadrons, most recent first (the roster screen).</summary>
    internal static IEnumerable<Rival> All => Current.Squadrons.Values.OrderByDescending(r => r.LastMet);

    /// <summary>A flight launched: counts the meeting (the record before it is what the rematch lines use).</summary>
    internal static void OnLaunch(ActiveEncounter enc)
    {
        if (enc?.SquadronName == null || enc.Supporting != null) return;
        var r = Find(enc.SquadronName);
        enc.PriorMeetings = r?.Meetings ?? 0;
        enc.PriorFallen = r?.Fallen.LastOrDefault();
        enc.PriorOutcome = r?.LastOutcome;
    }

    /// <summary>A flight's fight is over: remembers it (random squadrons can come back), or forgets it if wiped out.</summary>
    internal static void OnEnd(ActiveEncounter enc, string reason)
    {
        if (enc?.SquadronName == null || enc.Supporting != null) return;
        if (RecordMode.Requested && !_testing) return; // test fights never become your rivals
        try
        {
            var r = Find(enc.SquadronName) ?? new Rival { Name = enc.SquadronName };
            r.Title = enc.Title;
            r.Unit = enc.Unit;
            r.Designation = enc.Designation;
            r.Colour = "#" + ColorUtility.ToHtmlStringRGB(enc.Colour);
            r.Shape = enc.Shape.ToString();
            r.Scheme = enc.Scheme.ToString();
            r.Side = enc.Side.ToString();
            r.Tier = enc.Tier;
            r.Size = Mathf.Max(r.Size, enc.Members.Count);
            r.Aircraft = enc.Members.Select(m => m.Aircraft?.definition?.unitName).FirstOrDefault(n => !string.IsNullOrEmpty(n)) ?? r.Aircraft;
            r.Meetings++;
            var numbers = LiveryForge.NumbersOf(enc);
            // Kept in full from the first meeting, whatever later versions of the mod would roll for the name.
            if (enc.Def is not { Handmade: true }) r.Livery ??= LiveryForge.RecipeFor(enc).ToSpec().ToJson();
            var fallen = enc.Members.Where(m => !m.Alive).Select(m => m.Callsign).ToList();
            if (fallen.Count > 0) r.Losses++;
            r.Fallen.AddRange(fallen);
            if (r.Fallen.Count > 12) r.Fallen.RemoveRange(0, r.Fallen.Count - 12);
            r.Survivors = enc.Members.Where(m => m.Alive).Select(m => new Pilot { Callsign = m.Callsign, Name = m.PilotName, Lead = m.Lead, Number = numbers.TryGetValue(m.Callsign ?? "", out int no) ? no : null }).ToList();
            r.LastOutcome = reason;
            r.LastMet = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            r.Gone = r.Survivors.Count == 0;
            Current.Squadrons[r.Name] = r;
            Save();
            Plugin.Log.LogInfo($"Rivals: {r.Name} {(r.Gone ? "wiped out" : $"remembered ({r.Survivors.Count} survivors, {fallen.Count} lost)")}, meeting {r.Meetings}.");
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Rivals: could not record the fight: " + ex.Message); }
    }

    /// <summary>A remembered random squadron of this side to send back, or null (rolled against RivalReturnChance).</summary>
    internal static SquadronDef TryReturn(Side side)
    {
        if (Plugin.RivalReturnChance.Value <= 0f || UnityEngine.Random.value >= Plugin.RivalReturnChance.Value) return null;
        var handmade = new HashSet<string>(Squadrons.Handmade.Select(d => d.Squadron ?? ""));
        var pool = Current.Squadrons.Values
            .Where(r => !r.Gone && r.Survivors.Count > 0 && r.Side == side.ToString() && !handmade.Contains(r.Name) &&
                        !Encounters.Live.Any(e => e.SquadronName == r.Name))
            .ToList();
        if (pool.Count == 0) return null;
        // The ones that lost the most to this side want it most.
        var r = pool.OrderByDescending(x => x.Losses + UnityEngine.Random.value * 2f).First();
        int tier = Mathf.Clamp(Mathf.Max(1, r.Tier) + (r.LastOutcome == "withdraw" && r.Losses > 0 ? 1 : 0), 1, 3);
        var members = r.Survivors.OrderByDescending(p => p.Lead)
            .Select((p, i) => new MemberDef { Callsign = p.Callsign, Name = p.Name, Lead = i == 0 })
            .ToList();
        // Replacements for the fallen, up to the squadron's old size (callsigns from the naming scheme).
        // Replacements join the survivors' series: "Hammer 1, Hammer 3" gains "Hammer 2, Hammer 4", "Orel 01" gains
        // "Orel 02", "Copper I, Copper III" gains "Copper II, Copper IV". Any other callsign leaves them to the scheme.
        string first = members[0].Callsign ?? "";
        var digits = System.Text.RegularExpressions.Regex.Match(first, @"^(.*?)(\d+)$");
        var roman = System.Text.RegularExpressions.Regex.Match(first, @"^(.*\s)([IVXL]+)$");
        Func<int, string> name = null;
        if (digits.Success) { string stem = digits.Groups[1].Value; int width = digits.Groups[2].Value.Length; name = k => stem + k.ToString().PadLeft(width, '0'); }
        else if (roman.Success) { string stem = roman.Groups[1].Value; name = k => stem + Roman(k); }
        int number = 1;
        while (members.Count < r.Size)
        {
            string callsign = null;
            if (name != null)
            {
                while (members.Any(m => m.Callsign == name(number))) number++;
                callsign = name(number);
            }
            members.Add(new MemberDef { Callsign = callsign });
        }
        var def = new SquadronDef
        {
            Squadron = r.Name,
            Title = r.Title,
            Unit = r.Unit,
            Designation = r.Designation,
            Naming = r.Scheme,
            Color = r.Colour,
            EmblemShape = r.Shape,
            Tier = tier,
            Aircraft = string.IsNullOrEmpty(r.Aircraft) ? null : new List<string> { r.Aircraft },
            Members = members,
            Returning = r,
        };
        Plugin.Log.LogInfo($"Rivals: {r.Name} returns (meeting {r.Meetings + 1}, {r.Survivors.Count} survivors, tier {tier}).");
        return def;
    }
}
