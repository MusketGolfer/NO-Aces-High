using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// Gets encounters from the host to every client, assuming everyone runs NO Aces High (and its dependencies).
///
/// Transport: the game's own side-filtered mission message (MissionMessages.ShowMessage), so nothing new goes on the
/// wire. Each radio line is sent as its visible text, "Speaker: line", followed by a hidden TextMeshPro span
/// (&lt;size=0&gt;&lt;alpha=#00&gt;) holding base64 JSON: the speaker, colour and line, and on the first line of an
/// encounter the squadron itself (names, look, intro choices, and the aces' PersistentIDs).
///
/// - A modded client (or the host) intercepts the message before the feed shows it: it plays the line as a UIPlus
///   subtitle and, for the side being hunted, builds a local copy of the encounter and plays the intro on its own
///   screen (title card; the camera cut and slow motion only with the experimental settings).
/// - Fallback, for a player with no working copy of the mod: the feed shows the clean "Speaker: line" and hides the rest.
/// </summary>
internal static class NetSync
{
    private const string Marker = "NOAH1:";
    private const string HideOpen = "<size=0><alpha=#00>";
    private const string HideClose = "</alpha></size>";

    // Packet fields are short: they ride inside every radio line.
#pragma warning disable CS0649
    internal sealed class Packet
    {
        [JsonProperty("s")] public string Speaker;
        [JsonProperty("c")] public string Colour;
        [JsonProperty("t")] public string Text;
        [JsonProperty("e")] public EncounterInfo Encounter;
        [JsonProperty("end")] public int EndId;
        [JsonProperty("won", DefaultValueHandling = DefaultValueHandling.Ignore)] public bool Beaten;
        [JsonProperty("x")] public bool Enemy;
        /// <summary>Which recording goes with the line (VoiceLines), and whose squadron's; older versions leave both out.</summary>
        [JsonProperty("v")] public string Voice;
        [JsonProperty("n", DefaultValueHandling = DefaultValueHandling.Ignore)] public int From;
    }

    internal sealed class EncounterInfo
    {
        [JsonProperty("id")] public int Id;
        [JsonProperty("n")] public string Name;
        [JsonProperty("ti")] public string Title;
        [JsonProperty("u")] public string Unit;
        [JsonProperty("d")] public string Designation;
        [JsonProperty("c")] public string Colour;
        [JsonProperty("side")] public Side Side;
        [JsonProperty("sch")] public NamingScheme Scheme;
        [JsonProperty("card")] public CardStyle Card;
        [JsonProperty("shots")] public IntroShots Shots;
        [JsonProperty("shape")] public EmblemShape Shape;
        [JsonProperty("key")] public string Key;
        [JsonProperty("f")] public FormationKind Formation;
        [JsonProperty("tier")] public int Tier;
        /// <summary>The paint, when it does not follow from the name; older versions leave it out.</summary>
        [JsonProperty("lk")] public string Look;
        [JsonProperty("m")] public List<MemberInfo> Members;
    }

    internal sealed class MemberInfo
    {
        [JsonProperty("id")] public uint Id;
        [JsonProperty("cs")] public string Callsign;
        [JsonProperty("p")] public string Pilot;
        [JsonProperty("l")] public bool Lead;
        [JsonProperty("no")] public int? Number;
    }
#pragma warning restore CS0649

    private static int _nextId = 1;

    internal static int NewEncounterId() => _nextId++;

    // ---- host side ------------------------------------------------------------------------------------

    /// <summary>The mission message for a radio line, carrying the encounter when <paramref name="announce"/> is set.</summary>
    internal static string Encode(string speaker, Color colour, string text, ActiveEncounter announce, int endId, bool enemy, bool beaten = false, string voice = null, int from = 0)
    {
        var packet = new Packet
        {
            Speaker = speaker,
            Colour = "#" + ColorUtility.ToHtmlStringRGB(colour),
            Text = text,
            Encounter = announce != null ? Describe(announce) : null,
            EndId = endId,
            Beaten = beaten,
            Enemy = enemy,
            Voice = voice,
            From = voice != null ? from : 0,
        };
        string json = JsonConvert.SerializeObject(packet, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
        string data = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        return $"{speaker}: {text}{HideOpen}{Marker}{data}{HideClose}";
    }

    private static EncounterInfo Describe(ActiveEncounter enc)
    {
        var numbers = LiveryForge.NumbersOf(enc);
        return new()
        {
            Id = enc.NetId,
            Name = enc.SquadronName,
            Title = enc.Title,
            Unit = enc.Unit,
            Designation = enc.Designation,
            Colour = "#" + ColorUtility.ToHtmlStringRGB(enc.Colour),
            Side = enc.Side,
            Scheme = enc.Scheme,
            Card = enc.Card,
            Shots = enc.Shots,
            Shape = enc.Shape,
            Key = enc.Def is { Handmade: true } ? enc.Def.Key : null,
            Formation = enc.Formation,
            Tier = enc.Tier,
            Look = LiveryLooks.ToSend(enc),
            Members = enc.Members.Select(m => new MemberInfo
            {
                Id = m.Aircraft != null ? m.Aircraft.persistentID.Id : 0,
                Callsign = m.Callsign,
                Pilot = m.PilotName,
                Lead = m.Lead,
                Number = numbers.TryGetValue(m.Callsign ?? "", out int no) ? no : null,
            }).ToList(),
        };
    }

    // ---- receiving side (host included) -------------------------------------------------------------

    internal static void Apply(Harmony harmony)
    {
        Patches.Patch(harmony, "ace radio and encounter sync",
            AccessTools.Method(typeof(MissionMessages), "ShowMessgeLocal"),
            prefix: nameof(ShowMessageLocalPrefix), owner: typeof(NetSync));
    }

    private static MethodInfo _isLocalFaction, _playSound;

    /// <summary>What a message carries; null when it is not one of ours.</summary>
    internal static Packet Decode(string message)
    {
        int at = message.IndexOf(Marker, StringComparison.Ordinal);
        if (at < 0) return null;
        int end = message.IndexOf(HideClose, at, StringComparison.Ordinal);
        string data = message.Substring(at + Marker.Length, (end > at ? end : message.Length) - at - Marker.Length);
        return JsonConvert.DeserializeObject<Packet>(Encoding.UTF8.GetString(Convert.FromBase64String(data)));
    }

    /// <summary>Takes our messages out of the feed and plays them properly; anything else goes through untouched.</summary>
    private static bool ShowMessageLocalPrefix(MissionMessages __instance, string message, bool playsound, FactionHQ filterFaction)
    {
        if (string.IsNullOrEmpty(message)) return true;
        if (message.IndexOf(Marker, StringComparison.Ordinal) < 0) return true;
        try
        {
            var packet = Decode(message);
            if (packet == null) return true;
            if (!IsLocalFaction(filterFaction)) return false; // not for this side: same as the game's own filter

            if (playsound) PlaySound(__instance);
            ColorUtility.TryParseHtmlString(packet.Colour ?? "", out var colour);
            Chatter.ShowLocal(packet.Speaker, colour.a > 0f ? colour : Color.white, packet.Text, packet.Enemy, packet.Voice, packet.From);

            // The host already has the real encounter; clients build their copy.
            if (!Session.Authoritative)
            {
                if (packet.Encounter != null) BeginMirror(packet.Encounter);
                if (packet.EndId != 0 && Mirrors.TryGetValue(packet.EndId, out var ending)) EndMirror(ending, "ended by the host", packet.Beaten);
            }
            return false;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("Could not read an ace radio message, showing it as text: " + ex.Message);
            return true;
        }
    }

    private static bool IsLocalFaction(FactionHQ filter)
    {
        try
        {
            _isLocalFaction ??= AccessTools.Method(typeof(MissionMessages), "IsLocalFaction");
            if (_isLocalFaction != null) return (bool)_isLocalFaction.Invoke(null, new object[] { filter });
        }
        catch { /* fall through */ }
        return filter == null || Session.LocalHQ == filter;
    }

    private static void PlaySound(MissionMessages messages)
    {
        try
        {
            _playSound ??= AccessTools.Method(typeof(MissionMessages), "PlaySound");
            _playSound?.Invoke(messages, null);
        }
        catch { /* sound is optional */ }
    }

    // ---- the client's copy of the encounter ---------------------------------------------------------

    // Every flight the host has told this client about, by encounter id: the ones hunting this side (intro, music,
    // health bars) and the ones flying for it (friendly support, or this side's own aces), which only need their
    // looks (generated liveries).
    private static readonly Dictionary<int, ActiveEncounter> Mirrors = new();
    private static readonly HashSet<int> FriendlyMirrors = new();
    private const float ResolveGrace = 15f; // seconds to wait for an ace's aircraft to reach this client

    /// <summary>The flights hunting this client's side.</summary>
    internal static IEnumerable<ActiveEncounter> HostileMirrors => Mirrors.Values.Where(e => !e.Ended && !FriendlyMirrors.Contains(e.NetId));

    /// <summary>Every flight copy on this client, hostile and friendly.</summary>
    internal static IEnumerable<ActiveEncounter> AllMirrors => Mirrors.Values.Where(e => !e.Ended);

    private static void BeginMirror(EncounterInfo info)
    {
        if (Mirrors.TryGetValue(info.Id, out var known)) // told twice (the AWACS and command lines both carry it), or grown since
        {
            foreach (var m in info.Members ?? new List<MemberInfo>())
                if (m.Id != 0 && known.Members.All(x => x.NetId != m.Id))
                    known.Members.Add(new AceMember { NetId = m.Id, Callsign = m.Callsign, PilotName = m.Pilot, Lead = m.Lead, Aircraft = Resolve(m.Id) });
            return;
        }
        var def = (!string.IsNullOrEmpty(info.Key) ? Squadrons.Handmade.FirstOrDefault(d => d.Key == info.Key) : null) ?? new SquadronDef { NotHere = !string.IsNullOrEmpty(info.Key) };
        ColorUtility.TryParseHtmlString(info.Colour ?? "", out var colour);
        if (colour.a <= 0f) colour = Color.white;

        // Aces of this client's own side: a friendly copy, for their looks only.
        var acesHQ = Factions.HQFor(info.Side);
        bool friendly = acesHQ != null && acesHQ == Session.LocalHQ;
        var enc = new ActiveEncounter
        {
            NetId = info.Id,
            Def = def,
            Side = info.Side,
            TargetHQ = friendly ? Factions.Opponent(Session.LocalHQ) : Session.LocalHQ,
            EnemyHQ = acesHQ ?? Factions.Opponent(Session.LocalHQ),
            SquadronName = info.Name ?? "Aces",
            Title = info.Title ?? "",
            Unit = info.Unit ?? "",
            Designation = info.Designation ?? "",
            Colour = colour,
            Scheme = info.Scheme,
            Card = info.Card,
            Shots = info.Shots,
            Shape = info.Shape,
            Formation = info.Formation,
            Tier = info.Tier,
            StartTime = Time.time,
            Announced = true,
            Look = ReadLook(info.Look),
            FromHost = true,
            Numbers = (info.Members ?? new List<MemberInfo>()).Where(m => m.Number != null && m.Callsign != null).GroupBy(m => m.Callsign).ToDictionary(g => g.Key, g => g.First().Number.Value),
        };
        enc.Emblem = def.LoadedEmblem ?? Emblem.Generate(enc.SquadronName, enc.Colour, info.Shape, info.Side, enc.Look ?? def.GeneratedLivery ?? new LiverySpec());
        foreach (var m in info.Members ?? new List<MemberInfo>())
            enc.Members.Add(new AceMember { NetId = m.Id, Callsign = m.Callsign, PilotName = m.Pilot, Lead = m.Lead, Aircraft = Resolve(m.Id) });
        if (enc.Members.Count > 0 && !enc.Members.Any(x => x.Lead)) enc.Members[0].Lead = true;

        Mirrors[enc.NetId] = enc;
        if (friendly)
        {
            FriendlyMirrors.Add(enc.NetId);
            VoiceLines.Prepare(enc);
        }
        Plugin.Log.LogInfo($"Host launched {enc.SquadronName} ({info.Side}, {enc.Members.Count} aces) {(friendly ? "for" : "at")} this side; " +
                           $"{enc.Members.Count(x => x.Aircraft != null)} aircraft found so far.");
        if (!friendly && Session.LocalAircraft != null)
        {
            if (!Music.Busy) Music.Begin(enc);
            VoiceLines.Prepare(enc);
            IntroDirector.Begin(enc);
        }
    }

    private static LiverySpec ReadLook(string json)
    {
        try { return string.IsNullOrEmpty(json) ? null : LiverySpec.Read(Newtonsoft.Json.Linq.JToken.Parse(json), null); }
        catch (Exception ex) { Plugin.Log.LogInfo("The host's livery look could not be read: " + ex.Message); return null; }
    }

    private static Aircraft Resolve(uint id)
    {
        if (id == 0) return null;
        try
        {
            return new PersistentID { Id = id }.TryGetUnit(out Unit unit) ? unit as Aircraft : null;
        }
        catch
        {
            return null;
        }
    }

    private static void EndMirror(ActiveEncounter mirror, string why, bool beaten = false)
    {
        if (mirror == null || mirror.Ended) return;
        bool friendly = FriendlyMirrors.Remove(mirror.NetId);
        Mirrors.Remove(mirror.NetId);
        if (!friendly)
        {
            IntroDirector.Drop(mirror);
            Music.End(mirror, beaten || mirror.AliveCount == 0 ? "defeated" : "withdraw");
            if (beaten || mirror.AliveCount == 0) SquadronDown.Show(mirror, Time.time - mirror.StartTime, -1, mirror.Members.Count, null);
        }
        mirror.Ended = true;
        Plugin.Log.LogInfo($"Encounter copy of {mirror.SquadronName} closed ({why}).");
    }

    /// <summary>Client upkeep: find aces' aircraft as they arrive and close the copy when they are all gone.</summary>
    internal static void Tick()
    {
        if (Mirrors.Count == 0) return;
        if (Session.Authoritative || GameManager.gameState != GameState.Multiplayer)
        {
            foreach (var m in Mirrors.Values.ToList()) EndMirror(m, "left the game");
            return;
        }
        foreach (var mirror in Mirrors.Values.ToList())
        {
            bool waiting = Time.time - mirror.StartTime < ResolveGrace;
            foreach (var m in mirror.Members)
            {
                if (m.Aircraft == null && m.NetId != 0) m.Aircraft = Resolve(m.NetId);
                m.Alive = m.Aircraft != null ? !m.Aircraft.disabled : waiting;
            }
            if (mirror.AliveCount == 0) EndMirror(mirror, "all aces gone");
        }
    }

    internal static void Reset()
    {
        foreach (var m in Mirrors.Values.ToList()) EndMirror(m, "mission changed");
    }
}
