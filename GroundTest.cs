using System;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.Networking;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// Record mode only: a defended target area for ground-mission tests. For the hunted side, around a point: a SAM
/// with its own radar, anti-aircraft guns and armour; for the aces' side, armour 2.5 km off (troops in contact, for
/// close air support to find). Both sides are told where the other's units are.
/// </summary>
internal static class GroundTest
{
    private static readonly List<Unit> Spawned = new();
    private static readonly Dictionary<Unit, string> Kind = new();

    private static bool HasRadar(UnitDefinition d) => d?.unitPrefab != null && d.unitPrefab.GetComponentInChildren<Radar>(true) != null;
    private static bool HasLauncher(UnitDefinition d) => d?.unitPrefab != null && d.unitPrefab.GetComponentInChildren<MissileLauncher>(true) != null;

    private static IEnumerable<VehicleDefinition> Vehicles => Encyclopedia.i.vehicles.Where(v => v != null && v.unitPrefab != null && v.unitPrefab.GetComponent<GroundVehicle>() != null);

    internal static void Build(GlobalPosition at, FactionHQ hunted, FactionHQ ours, Action<string> log)
    {
        Clear();
        // Never anything that launches ballistic or nuclear missiles (one ended the mission in testing).
        var all = Vehicles.Where(v => (v.unitName ?? "").IndexOf("Ballistic", StringComparison.OrdinalIgnoreCase) < 0 &&
                                      (v.unitName ?? "").IndexOf("Nuclear", StringComparison.OrdinalIgnoreCase) < 0).ToList();
        VehicleDefinition Named(string name) => all.FirstOrDefault(v => string.Equals(v.unitName, name, StringComparison.OrdinalIgnoreCase));
        var sam = Named("T9K41 Boltstrike") ?? all.Where(v => v.roleIdentity.antiAir >= 0.5f && HasRadar(v) && HasLauncher(v)).OrderByDescending(v => v.value).FirstOrDefault()
                  ?? all.Where(v => v.roleIdentity.antiAir >= 0.5f && HasRadar(v)).OrderByDescending(v => v.value).FirstOrDefault();
        var aa = Named("AeroSentry SPAAG") ?? all.Where(v => v.roleIdentity.antiAir >= 0.3f && v != sam && !HasLauncher(v)).OrderBy(v => v.value).FirstOrDefault();
        var ifv = Named("AFV8 IFV");
        var armour = Named("Type-12 MBT") ?? all.Where(v => v.roleIdentity.antiSurface >= 0.4f && v.roleIdentity.antiAir < 0.3f).OrderByDescending(v => v.value).FirstOrDefault();
        log($"ground test: SAM {sam?.unitName ?? "none"}, AA {aa?.unitName ?? "none"}, armour {armour?.unitName ?? "none"} " +
            $"(of {all.Count} vehicle types: {string.Join(", ", all.Select(v => $"{v.unitName} [air {v.roleIdentity.antiAir:0.##} surf {v.roleIdentity.antiSurface:0.##}{(HasRadar(v) ? " radar" : "")}{(HasLauncher(v) ? " launcher" : "")}]"))})");

        Vector3 c = at.ToLocalPosition();
        void Place(VehicleDefinition d, FactionHQ hq, Vector3 offset, string kind)
        {
            if (d == null || hq == null) return;
            Vector3 p = c + offset;
            float g = TerrainTactics.GroundY(p);
            if (float.IsNaN(g)) { log($"ground test: {kind} would be in the sea; skipped"); return; }
            p.y = g + 1.5f;
            var unit = NetworkSceneSingleton<Spawner>.i.SpawnVehicle(d.unitPrefab, p.ToGlobalPosition(), Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f),
                Vector3.zero, hq, $"{kind} {Spawned.Count + 1}", 1f, true, null);
            if (unit == null) return;
            Spawned.Add(unit);
            Kind[unit] = kind;
        }
        Place(sam, hunted, new Vector3(0f, 0f, 0f), "SAM");
        Place(aa, hunted, new Vector3(500f, 0f, 300f), "AA");
        Place(aa, hunted, new Vector3(-400f, 0f, -500f), "AA");
        for (int i = 0; i < 4; i++) Place(i % 2 == 1 && ifv != null ? ifv : armour, hunted, new Vector3(-800f + i * 250f, 0f, 1200f), "armour");
        for (int i = 0; i < 3; i++) Place(armour, ours, new Vector3(-600f + i * 300f, 0f, 3700f), "friendly armour");
    }

    /// <summary>A small fleet at sea for the hunted side: the smallest warship with a radar and air defences, and a transport.</summary>
    internal static Ship BuildFleet(GlobalPosition at, FactionHQ hunted, Action<string> log)
    {
        Clear();
        var ships = Encyclopedia.i.ships.Where(s => s != null && s.unitPrefab != null && s.unitPrefab.GetComponent<Ship>() != null).ToList();
        var warship = ships.Where(s => s.roleIdentity.antiAir >= 0.3f && HasRadar(s)).OrderBy(s => s.value).FirstOrDefault();
        var transport = ships.Where(s => s.roleIdentity.antiAir < 0.3f).OrderBy(s => s.value).FirstOrDefault();
        log($"ground test fleet: warship {warship?.unitName ?? "none"} (armour {warship?.armorTier ?? 0f:0.#}), transport {transport?.unitName ?? "none"} " +
            $"(of {ships.Count}: {string.Join(", ", ships.Select(s => $"{s.unitName} [air {s.roleIdentity.antiAir:0.##} armour {s.armorTier:0.#}{(HasRadar(s) ? " radar" : "")}]"))})");
        Ship flag = null;
        void Put(ShipDefinition d, Vector3 offset, string kind)
        {
            if (d == null || hunted == null) return;
            var p = new GlobalPosition(at.x + offset.x, 0f, at.z + offset.z);
            var ship = NetworkSceneSingleton<Spawner>.i.SpawnShip(d.unitPrefab, p, Quaternion.Euler(0f, 90f, 0f), hunted, $"{kind} {Spawned.Count + 1}", 1f, true);
            if (ship == null) return;
            Spawned.Add(ship);
            Kind[ship] = kind;
            flag ??= ship;
        }
        Put(warship, Vector3.zero, "warship");
        Put(transport, new Vector3(0f, 0f, 1200f), "transport");
        Put(transport, new Vector3(800f, 0f, -900f), "transport");
        return flag;
    }

    /// <summary>A convoy for the hunted side on the move: trucks with an IFV and a gun AA vehicle, driving 15 km on.</summary>
    internal static void BuildConvoy(GlobalPosition at, FactionHQ hunted, FactionHQ ours, Action<string> log)
    {
        Clear();
        var all = Vehicles.ToList();
        VehicleDefinition Named(string name) => all.FirstOrDefault(v => string.Equals(v.unitName, name, StringComparison.OrdinalIgnoreCase));
        var parts = new[] { ("AFV8 IFV", "IFV"), ("MSV Flatbed", "truck"), ("MSV Fuel Tanker", "truck"), ("AeroSentry SPAAG", "SPAAG"), ("MSV Munitions", "truck"), ("HLT Flatbed", "truck") };
        Vector3 c = at.ToLocalPosition();
        Vector3 dir = Vector3.right;
        var dest = (c + dir * 15000f).ToGlobalPosition();
        int i = 0;
        foreach (var (name, kind) in parts)
        {
            var d = Named(name);
            if (d == null) { log($"ground test convoy: no {name}"); continue; }
            Vector3 p = c - dir * (i++ * 60f);
            float g = TerrainTactics.GroundY(p);
            if (float.IsNaN(g)) continue;
            p.y = g + 1.5f;
            var unit = NetworkSceneSingleton<Spawner>.i.SpawnVehicle(d.unitPrefab, p.ToGlobalPosition(), Quaternion.LookRotation(dir), dir * 8f, hunted, $"{kind} {Spawned.Count + 1}", 1f, false, null);
            if (unit == null) continue;
            Spawned.Add(unit);
            Kind[unit] = kind;
            try { unit.UnitCommand?.SetDestination(dest, false); } catch (Exception ex) { log("ground test convoy: no move order: " + ex.Message); }
        }
        log($"ground test convoy: {Spawned.Count} vehicles heading 15 km east");
    }

    /// <summary>Average speed of the test units still alive (km/h), to show a convoy is moving.</summary>
    internal static float MeanSpeed() => Spawned.Where(u => u != null && !u.disabled).Select(u => u.speed * 3.6f).DefaultIfEmpty(0f).Average();

    /// <summary>Both sides learn where the other's test units are.</summary>
    internal static void Reveal(FactionHQ hunted, FactionHQ ours)
    {
        foreach (var u in Spawned)
        {
            if (u == null || u.disabled) continue;
            try { (u.NetworkHQ == hunted ? ours : hunted)?.RpcUpdateTrackingInfo(u.persistentID); } catch { /* not yet networked */ }
        }
    }

    /// <summary>"SAM 1/1, AA 2/2, ..." alive / spawned, by kind.</summary>
    internal static string Census() =>
        string.Join(", ", Kind.GroupBy(kv => kv.Value).Select(g => $"{g.Key} {g.Count(kv => kv.Key != null && !kv.Key.disabled)}/{g.Count()}"));

    internal static int Alive(string kind) => Kind.Count(kv => kv.Value == kind && kv.Key != null && !kv.Key.disabled);

    internal static void Clear()
    {
        foreach (var u in Spawned)
        {
            if (u == null) continue;
            try
            {
                var objects = NetworkManagerNuclearOption.i?.ServerObjectManager;
                if (objects != null && u.Identity != null) objects.Destroy(u.Identity, true);
                else UnityEngine.Object.Destroy(u.gameObject);
            }
            catch { /* gone */ }
        }
        Spawned.Clear();
        Kind.Clear();
    }
}
