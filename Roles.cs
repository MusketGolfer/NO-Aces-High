using System;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;
using UnityEngine;
using Random = UnityEngine.Random;

namespace NOAcesHigh;

/// <summary>What one ace is there to do.</summary>
internal enum AceRole
{
    Fighter, // hunts the target pilot (the classic ace)
    Escort,  // covers the attackers: engages whoever goes for them, else hunts
    Cas,     // close air support: guns, rockets, short-range missiles and bombs on units near the fight
    Sead,    // suppression of air defences: anti-radiation missiles and jammers on the radars first
    Strike,  // a strike on objectives: stand-off missiles and bombs (bombers fly this)
}

/// <summary>What the whole flight is there to do.</summary>
internal enum AceMission
{
    Hunt,   // the classic encounter: hunt a pilot
    Cas,    // attack the hunted side's ground forces near the fight (where the hunted pilot is)
    Strike, // attack the hunted side's objectives: bases, depots, ships
}

/// <summary>
/// Roles and missions: which aces attack the ground, with what, and in which package. The mission is rolled at spawn
/// (or set in squadron.json: "mission"); each ace's role comes from its jet and the loadouts it can carry (or
/// squadron.json: a member's "role"). A flight on a ground mission becomes a package: radar hunters (SEAD) first,
/// the attackers, and fighters escorting them.
/// </summary>
internal static class Roles
{
    private static readonly Dictionary<Aircraft, AceRole> RoleOf = new();

    internal static void Reset() => RoleOf.Clear();

    internal static AceRole Of(Aircraft a) => a != null && RoleOf.TryGetValue(a, out var r) ? r : AceRole.Fighter;
    internal static void Set(Aircraft a, AceRole r) { if (a != null) RoleOf[a] = r; }
    internal static void Forget(Aircraft a) { if (a != null) RoleOf.Remove(a); }

    internal static bool IsAttacker(AceRole r) => r is AceRole.Cas or AceRole.Sead or AceRole.Strike;
    internal static bool IsAttacker(Aircraft a) => IsAttacker(Of(a));

    internal static string Describe(AceRole r) => r switch
    {
        AceRole.Fighter => "fighter",
        AceRole.Escort => "escort",
        AceRole.Cas => "close air support",
        AceRole.Sead => "air defence suppression",
        AceRole.Strike => "strike",
        _ => r.ToString(),
    };

    internal static bool TryParseRole(string text, out AceRole role)
    {
        role = AceRole.Fighter;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string t = text.Trim().ToLowerInvariant();
        switch (t)
        {
            case "bomber": case "bombing": role = AceRole.Strike; return true;
            case "wildweasel": case "wild weasel": case "wild-weasel": role = AceRole.Sead; return true;
            case "air": case "airsuperiority": case "air superiority": role = AceRole.Fighter; return true;
            case "cover": role = AceRole.Escort; return true;
        }
        return Variants.TryParse(t, out role);
    }

    internal static bool TryParseMission(string text, out AceMission mission)
    {
        mission = AceMission.Hunt;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string t = text.Trim().ToLowerInvariant();
        if (t is "air" or "intercept" or "fighter") { mission = AceMission.Hunt; return true; }
        if (t is "attack" or "ground") { mission = Random.value < 0.5f ? AceMission.Cas : AceMission.Strike; return true; }
        return Variants.TryParse(t, out mission);
    }

    // ---- what a loadout is good for ----------------------------------------------------------------------

    private static bool Radar(WeaponInfo i) => i.effectiveness.antiRadar >= 0.5f || i.targetRequirements.minRadar > 0f && i.effectiveness.antiSurface < 0.2f;
    private static bool Surface(WeaponInfo i) => i.effectiveness.antiSurface >= 0.3f && !i.jammer;

    /// <summary>How well a loadout suits a role (0 or less: not at all). Nuclear weapons are never counted.</summary>
    internal static float Score(Loadout loadout, AceRole role, float armour = 0f)
    {
        if (loadout?.mounts == null) return 0f;
        if (loadout.Weapons().Any(w => w?.info != null && w.info.nuclear)) return -100f;
        if (role is AceRole.Fighter or AceRole.Escort) return AceSpawner.AirToAirScoreOf(loadout);
        float score = 0f, selfDefence = 0f;
        foreach (var w in loadout.Weapons())
        {
            var i = w?.info;
            if (i == null) continue;
            if (i.nuclear) return -100f;
            int n = Mathf.Max(1, w.ammo);
            // Against a fleet: what cannot get through a warship's armour hardly counts.
            float pierce = armour > 0f && i.armorTierEffectiveness < armour ? 0.1f : 1f;
            float before = score;
            float rounds = i.gun ? 1f : n; // a gun is one weapon however many rounds
            bool aam = AceSpawner.IsAirToAirMissile(i);
            if (aam) selfDefence += n;
            switch (role)
            {
                case AceRole.Sead:
                    if (Radar(i) && !i.jammer) score += 3f * n;
                    else if (i.jammer) score += 2f;
                    else if (Surface(i) && !i.gun) score += 0.3f * n;
                    break;
                case AceRole.Cas:
                    // Weapons for units in contact: guns, rockets, short-range missiles, bombs.
                    // Many small weapons count, but less than in proportion (30 glide bombs are not 4x 8 missiles).
                    if (Surface(i) && i.targetRequirements.maxRange <= 25000f)
                        score += i.gun ? 2f * i.effectiveness.antiSurface : (i.missile || i.laserGuided ? 1.2f : 0.6f) * Mathf.Pow(rounds, 0.8f) * i.effectiveness.antiSurface;
                    else if (Surface(i) && !i.gun) score += 0.4f * Mathf.Pow(rounds, 0.8f) * i.effectiveness.antiSurface;
                    else if (Radar(i)) score += 0.5f * n;
                    break;
                case AceRole.Strike:
                    // Weapons for objectives: reach counts most (out of the air defences' reach), then how many.
                    if (Surface(i) && !i.gun)
                        score += Mathf.Pow(rounds, 0.7f) * i.effectiveness.antiSurface * (1f + Mathf.Clamp(i.targetRequirements.maxRange / 20000f, 0f, 3f)) * (i.bomb ? 0.6f : 1f);
                    else if (Radar(i)) score += 0.5f * n;
                    break;
            }
            if (role != AceRole.Sead) score = before + (score - before) * pierce;
        }
        // An attacker carrying a missile or two for itself is better than one carrying none.
        return score > 0f ? score + Mathf.Min(selfDefence, 2f) * 0.5f : score;
    }

    /// <summary>Best role score among the given loadouts.</summary>
    internal static float Best(IEnumerable<Loadout> loadouts, AceRole role) => loadouts.Select(l => Score(l, role)).DefaultIfEmpty(0f).Max();

    /// <summary>Whether this weapon serves the role (for building a loadout station by station).</summary>
    internal static bool Serves(WeaponInfo i, AceRole role) => i != null && !i.nuclear && role switch
    {
        AceRole.Sead => Radar(i) || i.jammer,
        AceRole.Cas => Surface(i) && i.targetRequirements.maxRange <= 25000f,
        AceRole.Strike => Surface(i) && !i.gun,
        _ => AceSpawner.IsAirToAirMissile(i),
    };

    // ---- missions ----------------------------------------------------------------------------------------

    /// <summary>Jets that cannot fight in the air at all (bombers): they always fly a ground mission.</summary>
    internal static bool CannotHunt(AircraftDefinition a) => a != null && a.roleIdentity.antiAir < 0.2f;

    /// <summary>A jet with real ground-attack loadouts.</summary>
    internal static bool CanAttack(AircraftDefinition a) =>
        a != null && a.roleIdentity.antiSurface >= 0.45f && Standards(a).Any(l => Score(l, AceRole.Cas) > 1f || Score(l, AceRole.Strike) > 1f || Score(l, AceRole.Sead) > 1f);

    internal static IEnumerable<Loadout> Standards(AircraftDefinition a) =>
        (a?.aircraftParameters?.StandardLoadouts ?? Array.Empty<StandardLoadout>())
        .Where(s => s != null && !s.disabled && s.loadout?.mounts != null && AceSpawnerLoadoutAllowed(a, s.loadout)).Select(s => s.loadout);

    private static bool AceSpawnerLoadoutAllowed(AircraftDefinition a, Loadout l) =>
        l.Weapons().All(w => w == null || AirframeChecklist.IsWeaponAllowed(a, w));

    /// <summary>
    /// The flight's mission: as squadron.json says ("hunt", "cas", "strike", "random", or a list to pick from), else
    /// a ground mission at the configured chance when the jets can do it, always one for bombers.
    /// </summary>
    internal static AceMission ResolveMission(SquadronDef def, IEnumerable<AircraftDefinition> frames)
    {
        var jets = frames.Where(f => f != null).Distinct().ToList();
        string wanted = Variants.Pick(def?.Mission);
        if (Variants.IsRandom(wanted))
            return jets.Any(CanAttack) ? (AceMission)Random.Range(0, 3) : AceMission.Hunt;
        if (TryParseMission(wanted, out var set))
        {
            if (set == AceMission.Hunt && jets.Count > 0 && jets.All(CannotHunt)) return Random.value < 0.5f ? AceMission.Cas : AceMission.Strike;
            return set;
        }
        if (jets.Count > 0 && jets.All(CannotHunt)) return Random.value < 0.5f ? AceMission.Cas : AceMission.Strike;
        // Helicopters work the area of the fight: close air support unless the squadron says otherwise.
        if (jets.Count > 0 && jets.All(Helos.Is) && jets.Any(CanAttack)) return AceMission.Cas;
        if (Plugin.GroundAttack.Value && jets.Any(CanAttack) && Random.value < Plugin.AttackMissionChance.Value)
            return Random.value < 0.5f ? AceMission.Cas : AceMission.Strike;
        return AceMission.Hunt;
    }

    /// <summary>
    /// Each member's role. Set by hand where squadron.json gives one; otherwise, on a hunt everyone fights (a bomber
    /// still attacks); on a ground mission the lead attacks, one ace hunts radars if a jet can carry anti-radiation
    /// missiles (three or more aces), a fighter-capable wingman escorts (two or more), and the rest attack.
    /// </summary>
    internal static List<AceRole> Plan(AceMission mission, IList<MemberDef> members, IList<AircraftDefinition> frames)
    {
        var roles = new List<AceRole>();
        var fixedRole = new bool[members.Count];
        AceRole attack = mission == AceMission.Strike ? AceRole.Strike : AceRole.Cas;
        for (int i = 0; i < members.Count; i++)
        {
            if (TryParseRole(members[i].Role, out var r)) { roles.Add(r); fixedRole[i] = true; continue; }
            var f = frames[i];
            roles.Add(mission == AceMission.Hunt
                ? (CannotHunt(f) ? (Best(Standards(f), AceRole.Strike) >= Best(Standards(f), AceRole.Cas) ? AceRole.Strike : AceRole.Cas) : AceRole.Fighter)
                : Fits(f, attack) ? attack : Fits(f, Other(attack)) ? Other(attack) : CannotHunt(f) ? attack : AceRole.Escort);
        }
        if (mission == AceMission.Hunt) return roles;

        // Order of preference for the package roles: wingmen from the back of the flight.
        var free = Enumerable.Range(0, members.Count).Where(i => !fixedRole[i] && !members[i].Lead).Reverse().ToList();
        if (members.Count >= 3 && !roles.Contains(AceRole.Sead))
        {
            int sead = Find(free, i => Fits(frames[i], AceRole.Sead));
            if (sead >= 0) { roles[sead] = AceRole.Sead; free.Remove(sead); }
        }
        if (members.Count >= 2 && !roles.Contains(AceRole.Escort) && roles.Count(IsAttacker) > 1)
        {
            int escort = Find(free, i => !CannotHunt(frames[i]) && frames[i].roleIdentity.antiAir >= 0.6f);
            if (escort >= 0) roles[escort] = AceRole.Escort;
        }
        // Somebody must attack.
        if (!roles.Any(IsAttacker))
        {
            int any = Find(Enumerable.Range(0, members.Count), i => !fixedRole[i] && (Fits(frames[i], attack) || Fits(frames[i], Other(attack))));
            if (any >= 0) roles[any] = Fits(frames[any], attack) ? attack : Other(attack);
        }
        return roles;
    }

    private static int Find(IEnumerable<int> indices, Func<int, bool> match)
    {
        foreach (int i in indices) if (match(i)) return i;
        return -1;
    }

    private static AceRole Other(AceRole attack) => attack == AceRole.Strike ? AceRole.Cas : AceRole.Strike;

    /// <summary>
    /// Whether the jet can fly the role. A radar hunter needs anti-radiation missiles reaching 20 km or more: one
    /// with 10 km weapons (a Brawler's Eyeballs) is inside a long-range SAM's reach before it can shoot, a suicide job.
    /// </summary>
    internal static bool Fits(AircraftDefinition f, AceRole role) => role switch
    {
        AceRole.Fighter or AceRole.Escort => !CannotHunt(f),
        AceRole.Sead => Standards(f).Any(l => l.Weapons().Any(w => w?.info != null && LongArm(w.info))) || BuildableFor(f, role, LongArm),
        _ => Best(Standards(f), role) > 1f || BuildableFor(f, role, null),
    };

    private static bool LongArm(WeaponInfo i) => Radar(i) && !i.jammer && i.targetRequirements.maxRange >= 20000f;

    private static bool BuildableFor(AircraftDefinition f, AceRole role, Func<WeaponInfo, bool> also)
    {
        try
        {
            var wm = f.unitPrefab.GetComponent<Aircraft>().weaponManager;
            return wm.hardpointSets.Any(set => set.weaponOptions.Any(w => w?.info != null && AirframeChecklist.IsWeaponAllowed(f, w) && Serves(w.info, role) &&
                                                                         !w.info.gun && (also == null || also(w.info))));
        }
        catch { return false; }
    }
}
