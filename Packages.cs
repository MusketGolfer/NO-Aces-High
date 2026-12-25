using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>One of the loads a member may come with ("packages" in squadron.json).</summary>
internal sealed class PackageDef
{
    [JsonProperty("name")] public string Name;
    /// <summary>"airbase": only against a side that has one. Unset: anywhere.</summary>
    [JsonProperty("needs")] public string Needs;
    [JsonProperty("loadout")] public JToken Loadout;
    /// <summary>What to do with the cargo in the loadout: "parachute" or "landing" (see Airlift).</summary>
    [JsonProperty("delivery")] public string Delivery;
    /// <summary>How far from the objective it is delivered, km.</summary>
    [JsonProperty("near")] public float Near = 6f;
    [JsonProperty("far")] public float Far = 14f;
    /// <summary>The delivered vehicles stay where they are put (launchers, guns, radars) instead of driving at the enemy.</summary>
    [JsonProperty("hold")] public bool Hold;
    [JsonIgnore] internal bool Lands => string.Equals(Delivery?.Trim(), "landing", StringComparison.OrdinalIgnoreCase);
    internal static bool KnownDelivery(string d) => string.IsNullOrWhiteSpace(d) || d.Trim().ToLowerInvariant() is "parachute" or "landing";
}

internal static class Packages
{
    /// <summary>Record mode: the package to use, by name.</summary>
    internal static string Forced;

    private static readonly Dictionary<string, string> LastPicked = new();

    internal static bool KnownNeed(string needs) => string.IsNullOrWhiteSpace(needs) || needs.Trim().Equals("airbase", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The loadout this member flies with this time: one of its packages that fits the map, not the same one twice running
    /// when there is a choice. Null when it has none.
    /// </summary>
    internal static PackageDef Pick(SquadronDef def, MemberDef m, FactionHQ targetHQ)
    {
        var all = m?.Packages?.Where(p => p?.Loadout != null && KnownNeed(p.Needs)).ToList();
        if (all == null || all.Count == 0) return null;
        bool airbase = FactionRegistry.airbaseLookup.Values.Any(b => b != null && !b.AttachedAirbase && b.CurrentHQ == targetHQ);
        var fit = all.Where(p => (string.IsNullOrWhiteSpace(p.Needs) || airbase) && (!p.Lands || Strips.AnyFor(targetHQ, p.Near * 1000f, p.Far * 1000f))).ToList();
        if (fit.Count == 0) fit = all.Where(p => !p.Lands).DefaultIfEmpty(all[0]).ToList();
        string key = def.Key + "/" + m.Callsign;
        if (fit.Count > 1 && LastPicked.TryGetValue(key, out var last)) fit = fit.Where(p => p.Name != last).DefaultIfEmpty(fit[0]).ToList();
        var pick = all.FirstOrDefault(p => Forced != null && string.Equals(p.Name, Forced, StringComparison.OrdinalIgnoreCase)) ?? fit[UnityEngine.Random.Range(0, fit.Count)];
        LastPicked[key] = pick.Name;
        Plugin.Log.LogInfo($"{def.Squadron}, {m.Callsign}: package {pick.Name} (of {string.Join(", ", all.Select(p => p.Name))}; the other side {(airbase ? "has" : "has no")} airbase).");
        return pick;
    }
}
