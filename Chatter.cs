using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// The way in and out of the radio. Gameplay asks for a line here (<see cref="Say"/>, <see cref="Taunt"/>); RadioDirector decides
/// what is said and when; what it says comes back to <see cref="Send"/> and is shown: as UIPlus subtitles when its
/// arcade HUD is showing messages, otherwise in the game's message feed. UIPlus has no public API, so its subtitle queue is found
/// by reflection and the feed is the fallback.
/// </summary>
internal static class Chatter
{
    internal static readonly Color AwacsColour = new(0.55f, 0.8f, 1f);
    private static readonly Color EnemyColour = new(1f, 0.45f, 0.4f);

    private static bool _uiPlusTried;
    private static MethodInfo _queueSubtitle;
    private static PropertyInfo _messagesActive;

    internal static void Clear()
    {
        RadioDirector.Main.Clear();
        EnemyLines.Clear();
    }

    internal static void Tick() => RadioDirector.Main.Tick();

    /// <summary>
    /// Asks for a line by key. Lines written "AWACS: text" or "Command: text" (any speaker before ": " when the key
    /// is a controller's: awacs, allied, defeated) are controller lines; the rest are spoken by <paramref name="speaker"/>.
    /// "allied" lines go to the aces' own side; everything else to the side they are hunting (who hear the aces' radio).
    /// <paramref name="announce"/>: it also tells clients about the encounter. <paramref name="closes"/>: it closes their copy of it.
    /// </summary>
    internal static void Say(ActiveEncounter enc, string key, AceMember speaker, float delay, string subjectCallsign = null,
        bool announce = false, bool closes = false, bool beaten = false) =>
        RadioDirector.Main.Request(enc, key, speaker, delay, subjectCallsign, announce, closes, beaten);

    // The radio's own dice: Unity's are the game's, and what is said must not change what happens.
    private static readonly System.Random Rng = new();
    private const float TauntGap = 15f;

    /// <summary>
    /// An ace mouthing off after a manoeuvre (evade / snap / overshoot lines), spoken by that ace to the side it
    /// hunts. At most one every 15 s per squadron, and only some of the time (more for those who like to talk), so it stays a surprise.
    /// </summary>
    internal static void Taunt(ActiveEncounter enc, AceMember member, string key)
    {
        float now = Time.time;
        var state = RadioState.Of(enc, now);
        if (now < state.NextTaunt) return;
        var p = state.Persona(member);
        float chance = 0.3f + p.Verbosity * 0.5f + (key is "snap" or "overshoot" or "parthian" ? (p.Taunting - 0.35f) * 0.3f : 0f);
        if (Rng.NextDouble() > chance) return;
        if (RadioDirector.Main.Request(enc, key, member, 0.4f) != null) state.NextTaunt = now + TauntGap;
    }

    internal static Color ColourOf(ActiveEncounter enc) => enc.Colour.a > 0f ? enc.Colour : EnemyColour;

    /// <summary>Fills in a line's placeholders (RadioCatalog.Placeholders lists them).</summary>
    internal static string Fill(string line, ActiveEncounter enc, AceMember speaker, string subjectCallsign)
    {
        if (line.IndexOf('{') >= 0)
        {
            line = line.Replace("{squadron}", enc.SquadronName)
                       .Replace("{title}", enc.Title)
                       .Replace("{designation}", string.IsNullOrEmpty(enc.Designation) ? enc.SquadronName : enc.Designation)
                       .Replace("{unit}", enc.Unit ?? "")
                       .Replace("{callsign}", subjectCallsign ?? speaker?.Callsign ?? "")
                       .Replace("{self}", speaker?.Callsign ?? "")
                       .Replace("{pilot}", speaker?.PilotName ?? "")
                       .Replace("{lead}", RadioCast.CurrentLead(enc, true)?.Callsign ?? "Lead")
                       .Replace("{target}", TargetName(enc))
                       .Replace("{objective}", string.IsNullOrEmpty(enc.MissionName) ? "the target area" : enc.MissionName)
                       .Replace("{rival}", (enc.Sandbox ? enc.Supporting : Encounters.RivalOf(enc))?.SquadronName ?? "the other aces")
                       .Replace("{fallen}", enc.PriorFallen ?? "my wingman")
                       .Replace("{meetings}", (enc.PriorMeetings + 1).ToString())
                       .Replace("{alive}", Number(enc.Radio?.Surviving ?? enc.AliveCount))
                       .Replace("{losses}", Number(enc.Radio?.Lost.Count ?? 0))
                       .Replace("{factionLong}", Factions.Long(enc.EnemyHQ))
                       .Replace("{faction}", Factions.Short(enc.EnemyHQ))
                       .Replace("{country}", Factions.Country(enc.EnemyHQ))
                       .Replace("{foeLong}", Factions.Long(enc.TargetHQ))
                       .Replace("{foe}", Factions.Short(enc.TargetHQ));
        }
        // A filled-in name opening a sentence ("{objective} is safe" -> "the fleet is safe") gets its capital.
        return System.Text.RegularExpressions.Regex.Replace(line, @"(^|[.!?] )([a-z])", m => m.Groups[1].Value + char.ToUpperInvariant(m.Groups[2].Value[0]));
    }

    private static readonly string[] Numbers = { "none", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten" };
    private static string Number(int n) => n >= 0 && n < Numbers.Length ? Numbers[n] : n.ToString();

    /// <summary>
    /// The keys to try for a line, most specific first: "Grudge" / "Rematch" for a squadron met before, "Helo" for a helicopter
    /// flight, "Support" for friendly aces come to fight a hostile flight, "Cas" / "Strike" and then "Ground" for a ground
    /// mission, then the key itself.
    /// </summary>
    internal static List<string> Keys(ActiveEncounter enc, string key)
    {
        var keys = new List<string>(7);
        // A squadron that has fought this side before: a grudge if it lost pilots, else a rematch.
        if (enc.PriorMeetings > 0 && enc.Supporting == null)
        {
            if (!string.IsNullOrEmpty(enc.PriorFallen)) keys.Add(key + "Grudge");
            keys.Add(key + "Rematch");
        }
        foreach (var m in enc.Members)
            if (m.Aircraft != null && Helos.Is(m.Aircraft)) { keys.Add(key + "Helo"); break; }
        if (enc.Supporting != null) keys.Add(key + "Support");
        else if (enc.Mission != AceMission.Hunt)
        {
            keys.Add(key + (enc.Mission == AceMission.Strike ? "Strike" : "Cas"));
            keys.Add(key + "Ground");
        }
        keys.Add(key);
        return keys;
    }

    private static string TargetName(ActiveEncounter enc)
    {
        if (enc.Supporting != null) return enc.Supporting.SquadronName;
        string name = Session.PlayerName(enc.TargetPlayer);
        return string.IsNullOrEmpty(name) ? "the target" : name;
    }

    /// <summary>
    /// A line goes out.
    /// Single player: shown here if the local pilot is on the audience side.
    /// Multiplayer rules: sent as the game's own mission message, filtered to the audience side, with the line and
    /// (on the first one) the encounter hidden inside for modded clients (NetSync). Every player with the mod,
    /// the host included, plays it as a subtitle; anyone else sees the plain line in the feed.
    /// (Simulated multiplayer goes the same way and sends nothing.)
    /// </summary>
    internal static void Send(RadioTransmission tx)
    {
        Plugin.Log.LogInfo($"[radio -> {Factions.Short(tx.Audience)}] {tx.Speaker}: {tx.Text}");
        var r = tx.Request;
        string voice = VoiceLines.Any(tx.Enc.Def) ? tx.Voice : null;
        if (Session.MultiplayerRules)
        {
            try
            {
                if (NetworkSceneSingleton<MissionMessages>.i != null)
                {
                    string message = NetSync.Encode(tx.Speaker, tx.Colour, tx.Text, r.Announce ? tx.Enc : null, r.Closes ? tx.Enc.NetId : 0, tx.Enemy, r.Beaten, voice, tx.Enc.NetId);
                    MissionMessages.ShowMessage(message, true, tx.Audience, Session.InMultiplayer && Session.IsServer);
                    return;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Mission message failed, showing locally: " + ex.Message);
            }
        }
        if (tx.Audience != null && Session.LocalHQ != tx.Audience) return; // not for this side
        ShowLocal(tx.Speaker, tx.Colour, tx.Text, tx.Enemy, voice, tx.Enc.NetId);
    }

    /// <summary>
    /// On this screen: a UIPlus subtitle, else the game's message feed. Enemy lines (an ace talking to the side it
    /// hunts) get red chevrons instead of UIPlus's blue, so the player can tell at a glance who is speaking.
    /// </summary>
    internal static void ShowLocal(string speaker, Color colour, string text, bool enemy = false, string voice = null, int encounter = 0)
    {
        if (enemy)
        {
            EnemyLines.Add(text);
            if (EnemyLines.Count > 16) EnemyLines.RemoveAt(0);
        }
        float seconds = VoiceLines.TryPlay(encounter, voice, speaker, text) ? VoiceLines.PlayingUntil - Time.unscaledTime : RadioDirector.ReadingTime(text);
        if (!Plugin.RadioSubtitles.Value) return;
        if (TryUiPlus(speaker, colour, text, seconds)) return;
        var ui = SceneSingleton<MessageUI>.i;
        if (ui != null) ui.GameMessage(enemy ? $"<color=#{EnemyChevronHex}><noparse>>></noparse></color> {speaker}: {text} <color=#{EnemyChevronHex}><noparse><<</noparse></color>" : $"{speaker}: {text}");
    }

    // ---- red chevrons ---------------------------------------------------------------------------------

    private const string EnemyChevronHex = "FF4A3D";
    private static readonly List<string> EnemyLines = new();
    private static FieldInfo _subtitleLine, _subtitleBody;
    private static PropertyInfo _tmpText;

    /// <summary>
    /// UIPlus draws every subtitle as "&lt;&lt; body &gt;&gt;" with its blue chevron colour, in the private
    /// ArcadeHud.ShowSubtitleText. After it runs, enemy lines get the chevron colour swapped for red.
    /// </summary>
    internal static void ApplyUiPlusPatch(HarmonyLib.Harmony harmony)
    {
        // UI Plus is optional: without it there are no UI Plus subtitles to colour, so nothing to patch (and nothing wrong).
        if (!BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("UIPlus")) return;
        var hud = HarmonyLib.AccessTools.TypeByName("UIPlus.Helpers.ArcadeHud");
        Patches.Patch(harmony, "red chevrons on enemy subtitles",
            hud != null ? HarmonyLib.AccessTools.Method(hud, "ShowSubtitleText") : null,
            postfix: nameof(ShowSubtitleTextPostfix), owner: typeof(Chatter));
        if (hud != null) _subtitleLine = HarmonyLib.AccessTools.Field(hud, "_line");
    }

    private static void ShowSubtitleTextPostfix(object s)
    {
        try
        {
            if (s == null || EnemyLines.Count == 0 || _subtitleLine == null) return;
            _subtitleBody ??= HarmonyLib.AccessTools.Field(s.GetType(), "Body");
            if (_subtitleBody?.GetValue(s) is not string body || !EnemyLines.Contains(body)) return;
            object line = _subtitleLine.GetValue(null);
            if (line == null) return;
            _tmpText ??= line.GetType().GetProperty("text");
            if (_tmpText?.GetValue(line) is not string shown) return;
            // UIPlus writes its chevron colour as a <color=#RRGGBB> tag; any such tag here is a chevron.
            string recoloured = System.Text.RegularExpressions.Regex.Replace(shown, "<color=#[0-9A-Fa-f]{6}>", $"<color=#{EnemyChevronHex}>");
            if (recoloured != shown) _tmpText.SetValue(line, recoloured);
        }
        catch
        {
            // cosmetic only
        }
    }

    // UIPlus keeps every subtitle up for its own idea of a reading time, one after the other, so an exchange would fall further
    // behind with each line. Ours get the time the radio gives them, a little longer when nothing follows, and make way for the next.
    private const float Linger = 1.5f;
    private static readonly List<object> OurSubtitles = new();
    private static FieldInfo _subtitleQueue, _currentSubtitle, _subtitleDuration;

    private static void TimeSubtitle(float seconds)
    {
        try
        {
            if (_subtitleQueue?.GetValue(null) is not System.Collections.IList queue) return;
            object current = _currentSubtitle?.GetValue(null);
            if (current != null && OurSubtitles.Contains(current)) _subtitleDuration.SetValue(current, 0f);
            if (queue.Count == 0) return;
            object latest = queue[queue.Count - 1];
            _subtitleDuration.SetValue(latest, seconds + Linger);
            OurSubtitles.Add(latest);
            if (OurSubtitles.Count > 6) OurSubtitles.RemoveAt(0);
        }
        catch (Exception ex)
        {
            _subtitleQueue = null; // cosmetic: UIPlus's own times from now on
            Plugin.Log.LogInfo("UIPlus subtitle times are its own: " + ex.Message);
        }
    }

    private static bool TryUiPlus(string speaker, Color colour, string text, float seconds)
    {
        if (!_uiPlusTried)
        {
            _uiPlusTried = true;
            try
            {
                Type hud = HarmonyLib.AccessTools.TypeByName("UIPlus.Helpers.ArcadeHud");
                const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
                // (speaker, colour, body, mission) and, since UI Plus 0.5.0, an optional "playerChat"; any later options keep their defaults.
                _queueSubtitle = hud?.GetMethods(flags).FirstOrDefault(m => m.Name == "QueueSubtitle" && m.GetParameters() is { Length: >= 4 } p &&
                    p[0].ParameterType == typeof(string) && p[1].ParameterType == typeof(Color) && p[2].ParameterType == typeof(string) && p[3].ParameterType == typeof(bool) && p.Skip(4).All(o => o.IsOptional));
                _messagesActive = hud?.GetProperty("MessagesActive", flags);
                _subtitleQueue = hud?.GetField("SubtitleQueue", flags);
                _currentSubtitle = hud?.GetField("_current", flags);
                var item = _currentSubtitle?.FieldType;
                _subtitleDuration = item?.GetField("Duration", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (_subtitleDuration == null) _subtitleQueue = null;
                Plugin.Log.LogInfo(_queueSubtitle != null
                    ? "Radio lines go through UIPlus subtitles."
                    : "UIPlus subtitle queue not found; radio lines use the game's message feed.");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("UIPlus lookup failed: " + ex.Message);
            }
        }
        if (_queueSubtitle == null) return false;
        try
        {
            if (_messagesActive != null && !(bool)_messagesActive.GetValue(null)) return false;
            // mission: true. UIPlus drops chat-priority lines while a mission subtitle is up and lets each new one
            // replace the queued one; mission-priority lines queue (up to 4) and pre-empt chat and Yappinator voice
            // lines. They render identically, speaker and colour included.
            _queueSubtitle.Invoke(null, new object[] { speaker, colour, text, true }.Concat(_queueSubtitle.GetParameters().Skip(4).Select(o => o.DefaultValue)).ToArray());
            TimeSubtitle(seconds);
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("UIPlus subtitle failed, falling back to the message feed: " + ex.Message);
            _queueSubtitle = null;
            return false;
        }
    }
}
