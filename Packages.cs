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
    internal static JToken Pick(SquadronDef def, MemberDef m, FactionHQ targetHQ)
    {
        var all = m?.Packages?.Where(p => p?.Loadout != null && KnownNeed(p.Needs)).ToList();
        if (all == null || all.Count == 0) return null;
        bool airbase = FactionRegistry.airbaseLookup.Values.Any(b => b != null && !b.AttachedAirbase && b.CurrentHQ == targetHQ);
        var fit = all.Where(p => string.IsNullOrWhiteSpace(p.Needs) || airbase).ToList();
        if (fit.Count == 0) fit = all;
        string key = def.Key + "/" + m.Callsign;
        if (fit.Count > 1 && LastPicked.TryGetValue(key, out var last)) fit = fit.Where(p => p.Name != last).DefaultIfEmpty(fit[0]).ToList();
        var pick = all.FirstOrDefault(p => Forced != null && string.Equals(p.Name, Forced, StringComparison.OrdinalIgnoreCase)) ?? fit[UnityEngine.Random.Range(0, fit.Count)];
        LastPicked[key] = pick.Name;
        Plugin.Log.LogInfo($"{def.Squadron}, {m.Callsign}: package {pick.Name} (of {string.Join(", ", all.Select(p => p.Name))}; the other side {(airbase ? "has" : "has no")} airbase).");
        return pick.Loadout;
    }
}
