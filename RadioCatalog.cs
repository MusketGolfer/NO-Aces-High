using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>How much a radio line matters. The numbers are in <see cref="RadioCatalog.Priority"/> (RadioPriorities setting).</summary>
internal enum RadioCategory { Critical, Casualty, Encounter, Tactics, Reaction, Character, Ambient, Incidental }

/// <summary>One thing the radio can be asked to talk about.</summary>
internal sealed class RadioEvent
{
    public string Key, About;
    public RadioCategory Category;
    /// <summary>Seconds a line may wait before it is no longer worth saying.</summary>
    public float Expires = 5f;
    /// <summary>Seconds before the same squadron says something about this again.</summary>
    public float Cooldown;
    /// <summary>Spoken by AWACS or command ("AWACS: ..."), not by a pilot.</summary>
    public bool Controller;
    /// <summary>Still said after the encounter has ended.</summary>
    public bool Survives;
    /// <summary>The speaker may be on the way home (an ordinary line needs a pilot who is still in the fight).</summary>
    public bool Leaving;
    /// <summary>Another pilot may say it if the one asked no longer can.</summary>
    public bool AnyVoice;
    /// <summary>Once per encounter.</summary>
    public bool Once;
    /// <summary>The same words may be repeated soon (short tactical calls).</summary>
    public bool Repeatable;
}

/// <summary>One condition a line can have, and how it is checked.</summary>
internal sealed class RadioConditionDef
{
    public enum Kind { Number, Flag, Text }
    public string Name, About;
    public Kind Type;
    public Func<RadioContext, float> Number;
    public Func<RadioContext, bool> Flag;
    public Func<RadioContext, IEnumerable<string>> Text; // any of these may match
    /// <summary>For text: the values that make sense, when they are known (for the validator and an editor).</summary>
    public Func<IEnumerable<string>> Known;
}

/// <summary>
/// Everything the radio knows about, in one place: events, conditions, speaker selectors, placeholders, personalities
/// and priorities. The parser, the checker, the debug window and the guide's tables (record mode, -noahRadioTest
/// writes them) all read from here, so there is one list to extend.
/// </summary>
internal static class RadioCatalog
{
    // ---- priorities ------------------------------------------------------------------------------------

    private static readonly Dictionary<RadioCategory, int> DefaultPriority = new()
    {
        [RadioCategory.Critical] = 100, [RadioCategory.Casualty] = 90, [RadioCategory.Encounter] = 80, [RadioCategory.Tactics] = 70,
        [RadioCategory.Reaction] = 60, [RadioCategory.Character] = 50, [RadioCategory.Ambient] = 30, [RadioCategory.Incidental] = 10,
    };
    private static string _prioritiesRead;
    private static Dictionary<RadioCategory, int> _priority = DefaultPriority;

    internal static int Priority(RadioCategory c)
    {
        string set = Plugin.RadioPriorities?.Value ?? "";
        if (set != _prioritiesRead)
        {
            _prioritiesRead = set;
            _priority = new Dictionary<RadioCategory, int>(DefaultPriority);
            foreach (var pair in set.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = pair.Split('=');
                if (kv.Length == 2 && Enum.TryParse(kv[0].Trim(), true, out RadioCategory which) && int.TryParse(kv[1].Trim(), out int value)) _priority[which] = value;
                else Plugin.Log.LogWarning($"RadioPriorities: \"{pair.Trim()}\" is not understood; write it like \"Ambient=30\".");
            }
        }
        return _priority[c];
    }

    // ---- events ----------------------------------------------------------------------------------------

    internal static readonly Dictionary<string, RadioEvent> Events = new();

    private static void E(string key, RadioCategory c, string about, float expires = 5f, float cooldown = 0f, bool controller = false,
        bool survives = false, bool leaving = false, bool anyVoice = false, bool once = false, bool repeatable = false) =>
        Events[key] = new RadioEvent { Key = key, Category = c, About = about, Expires = expires, Cooldown = cooldown, Controller = controller,
            Survives = survives, Leaving = leaving, AnyVoice = anyVoice, Once = once, Repeatable = repeatable };

    static RadioCatalog()
    {
        // launch and the end
        E("awacs", RadioCategory.Encounter, "AWACS warns the hunted side of the squadron", 60f, controller: true, survives: true);
        E("allied", RadioCategory.Encounter, "command tells the aces' own side they are up", 60f, controller: true, survives: true);
        E("intro", RadioCategory.Encounter, "the lead's opening line", 25f, anyVoice: true);
        E("duel", RadioCategory.Encounter, "a rival ace squadron is up", 20f, anyVoice: true);
        E("reinforcementArrival", RadioCategory.Encounter, "AWACS: another ace squadron joins one already up", 20f, controller: true);
        E("defeated", RadioCategory.Critical, "AWACS: the whole squadron is down", 60f, controller: true, survives: true);
        E("withdraw", RadioCategory.Encounter, "the squadron leaves the fight", 60f, survives: true, leaving: true, anyVoice: true);
        E("withdrawCalled", RadioCategory.Encounter, "AWACS reports the squadron leaving, when it has nothing to say about it itself", 60f, controller: true, survives: true);
        E("rivalWithdraw", RadioCategory.Character, "the rival ace squadron has left", 15f, survives: true, leaving: true, once: true, anyVoice: true);
        E("rivalDefeated", RadioCategory.Character, "the rival ace squadron has been shot down", 15f, survives: true, leaving: true, once: true, anyVoice: true);

        // tactics
        E("break", RadioCategory.Tactics, "the flight breaks formation to fight", 8f, once: true, anyVoice: true);
        E("split", RadioCategory.Tactics, "a wingman goes after another aircraft", 5f, 15f, repeatable: true);
        E("splitThreat", RadioCategory.Tactics, "a wingman goes after someone chasing an ace", 5f, 10f, repeatable: true);
        E("rejoin", RadioCategory.Tactics, "a wingman comes back", 6f, 15f, repeatable: true);
        E("cover", RadioCategory.Tactics, "an ace turns to help one who is being chased", 4f, 8f, repeatable: true);
        E("pincer", RadioCategory.Tactics, "two aces attack from both sides", 5f, 10f, repeatable: true);
        E("salvo", RadioCategory.Tactics, "a timed salvo from several aces", 4f, 10f, repeatable: true);
        E("dark", RadioCategory.Tactics, "radars off", 6f, 20f);
        E("newLead", RadioCategory.Tactics, "the next pilot takes command", 14f, anyVoice: true);

        // reactions
        E("evade", RadioCategory.Reaction, "an ace has dodged a missile", 4f, 8f);
        E("snap", RadioCategory.Reaction, "a quick shot at a crossing target", 3f, 8f);
        E("parthian", RadioCategory.Reaction, "a shot at someone chasing", 3f, 8f);
        E("overshoot", RadioCategory.Reaction, "the pursuer flew past", 4f, 8f);
        E("intercept", RadioCategory.Reaction, "shooting down an incoming missile", 3f, 8f, repeatable: true);
        E("splash", RadioCategory.Reaction, "an ace shot an aircraft down", 8f, 3f);
        E("aceKill", RadioCategory.Reaction, "an ace shot down one of the rival aces", 8f, 3f);
        E("memberDamaged", RadioCategory.Reaction, "this ace has been hit and flies on", 5f, 40f);
        E("memberSaved", RadioCategory.Reaction, "an ace who was being chased is free of the pursuer", 6f, 45f);
        E("failedAttack", RadioCategory.Reaction, "several missiles in a row have missed", 6f, 60f);
        E("playerDamaged", RadioCategory.Reaction, "the hunted pilot has been hit", 5f, 60f);

        // about the hunted pilot, and the fight as a whole
        E("playerMultiKill", RadioCategory.Character, "the same pilot shot down two or more aces within half a minute", 12f, 60f, anyVoice: true);
        E("playerGunsKill", RadioCategory.Character, "an ace was shot down with guns", 12f, 60f, anyVoice: true);
        E("playerDisappeared", RadioCategory.Character, "nobody on their side has seen the hunted pilot for a while", 8f, 90f, anyVoice: true);
        E("playerReacquired", RadioCategory.Character, "the hunted pilot is on their scopes again", 6f, 90f, anyVoice: true);
        E("playerEjected", RadioCategory.Character, "the hunted pilot has ejected", 12f, 20f, anyVoice: true);
        E("extendedFight", RadioCategory.Character, "the fight has gone on for more than five minutes", 20f, once: true, anyVoice: true);
        E("objectiveLost", RadioCategory.Encounter, "what this ground mission was after is destroyed", 15f, once: true, anyVoice: true);
        E("baseLost", RadioCategory.Encounter, "an airbase of the aces' own side was lost", 15f, 60f, anyVoice: true);
        E("carrierLost", RadioCategory.Encounter, "a carrier of the aces' own side was sunk", 15f, 60f, anyVoice: true);
        E("nuclearDetonation", RadioCategory.Encounter, "a nuclear weapon went off within sight", 8f, 60f, anyVoice: true);

        // losses: one call for everything lost at about the same time, the most telling one (RadioDirector.Casualty)
        E("vitalDown", RadioCategory.Casualty, "the aircraft the squadron was built around is lost", 12f, survives: true, anyVoice: true);
        E("lastMan", RadioCategory.Casualty, "one pilot is left of three or more", 12f, once: true, anyVoice: true);
        E("leadDown", RadioCategory.Casualty, "the leader is lost", 12f, anyVoice: true);
        E("lastTwo", RadioCategory.Casualty, "two pilots are left of four or more", 12f, once: true, anyVoice: true);
        E("severalDown", RadioCategory.Casualty, "two or more lost at about the same time", 12f, anyVoice: true);
        E("halfStrength", RadioCategory.Casualty, "half the squadron (of four or more) is lost", 12f, once: true, anyVoice: true);
        E("firstLoss", RadioCategory.Casualty, "the first loss of a squadron of three or more", 12f, once: true, anyVoice: true);
        E("wingmanDown", RadioCategory.Casualty, "a wingman is lost", 12f, anyVoice: true);

        // leaving on their own
        E("winchester", RadioCategory.Reaction, "out of weapons, going home", 10f, leaving: true, repeatable: true);
        E("bingo", RadioCategory.Reaction, "out of fuel, going home", 10f, leaving: true, repeatable: true);

        // ground missions
        E("lowIngress", RadioCategory.Tactics, "going low under a radar", 8f, 20f);
        E("hold", RadioCategory.Tactics, "waiting outside the air defences", 8f, 20f);
        E("rifle", RadioCategory.Reaction, "an air-to-ground weapon released", 4f, 8f, repeatable: true);
        E("magnum", RadioCategory.Reaction, "an anti-radiation missile released", 4f, 8f, repeatable: true);
        E("escort", RadioCategory.Tactics, "an escort takes on a fighter", 5f, 10f, repeatable: true);
        E("groundKill", RadioCategory.Reaction, "a ground target destroyed", 6f, 5f, repeatable: true);
        E("radarKill", RadioCategory.Reaction, "a radar or air defence destroyed", 6f, 5f, repeatable: true);
        E("shipKill", RadioCategory.Reaction, "a ship destroyed", 8f, 5f, repeatable: true);

        // squadrons built around one aircraft
        E("vitalArrived", RadioCategory.Encounter, "the main aircraft nears its target", 12f, once: true);
        E("vitalLaunch", RadioCategory.Tactics, "the main aircraft does its job", 10f, 30f);
        E("vitalLeaving", RadioCategory.Encounter, "the main aircraft turns for home", 20f, leaving: true, survives: true);
        E("vitalAway", RadioCategory.Encounter, "AWACS: the main aircraft got away", 30f, controller: true, survives: true);
        E("dronesDone", RadioCategory.Critical, "AWACS: what it left behind is gone too", 60f, controller: true, survives: true);

        // no event at all
        E("chatterIngress", RadioCategory.Ambient, "talk on the way in", 4f);
        E("chatterFight", RadioCategory.Ambient, "talk during the fight", 4f);
        E("chatter", RadioCategory.Ambient, "talk at any time", 4f);

        BuildConditions();
    }

    internal static readonly string[] Suffixes = { "Grudge", "Rematch", "Helo", "Support", "Cas", "Strike", "Ground" };

    /// <summary>The event a line key belongs to: the key itself, or without its Grudge / Helo / Ground ... ending.</summary>
    internal static RadioEvent EventOf(string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        if (Events.TryGetValue(key, out var e)) return e;
        foreach (var end in Suffixes)
            if (key.EndsWith(end, StringComparison.Ordinal) && Events.TryGetValue(key.Substring(0, key.Length - end.Length), out e)) return e;
        return null;
    }

    // ---- placeholders and speakers -----------------------------------------------------------------------

    internal static readonly (string name, string about)[] Placeholders =
    {
        ("squadron", "the squadron's name"), ("title", "its title"), ("unit", "its unit number"), ("designation", "its parent organisation"),
        ("callsign", "the pilot the line is about (one just lost), else the speaker"), ("self", "the speaker's callsign"), ("pilot", "the speaker's name"),
        ("lead", "whoever leads now"), ("target", "the hunted pilot, or the rival squadron for a friendly flight"),
        ("objective", "the ground target"), ("rival", "the other ace squadron"), ("fallen", "a pilot lost in an earlier meeting"),
        ("meetings", "how many times they have met, this one included"), ("alive", "how many of them still fly"), ("losses", "how many they have lost"),
        ("faction", "the aces' side, short"), ("factionLong", "the aces' side"), ("country", "the aces' country"), ("foe", "the hunted side, short"), ("foeLong", "the hunted side"),
    };

    internal static readonly (string name, string about)[] Speakers =
    {
        ("lead", "the squadron's leader, or whoever leads now"), ("currentLead", "the same as lead"), ("originalLead", "the leader it launched with; no one else"),
        ("wingman", "someone other than the lead"), ("otherWingman", "a different wingman from those already in the conversation"),
        ("anyone", "any pilot still in the fight and not yet in the conversation"), ("eventActor", "who did what set this off"),
        ("eventTarget", "the squadron pilot it happened to"), ("member:2", "the second pilot on the list (any number)"),
        ("Wolf 2", "a callsign from the squadron's list"), ("AWACS", "the hunted side's controller"), ("Command", "the squadron's own command (any name ending in Command or Control)"),
    };

    // ---- conditions ----------------------------------------------------------------------------------------

    internal static readonly Dictionary<string, RadioConditionDef> Conditions = new(StringComparer.OrdinalIgnoreCase);

    private static void Num(string name, string about, Func<RadioContext, float> get) =>
        Conditions[name] = new RadioConditionDef { Name = name, About = about, Type = RadioConditionDef.Kind.Number, Number = get };
    private static void Flag(string name, string about, Func<RadioContext, bool> get) =>
        Conditions[name] = new RadioConditionDef { Name = name, About = about, Type = RadioConditionDef.Kind.Flag, Flag = get };
    private static void Text(string name, string about, Func<RadioContext, IEnumerable<string>> get, Func<IEnumerable<string>> known = null) =>
        Conditions[name] = new RadioConditionDef { Name = name, About = about, Type = RadioConditionDef.Kind.Text, Text = get, Known = known };

    private static IEnumerable<string> One(string s) { if (!string.IsNullOrEmpty(s)) yield return s; }

    private static void BuildConditions()
    {
        // Numbers take "Min" and "Max" endings (aliveMin, aliveMax), or an exact value (alive).
        Num("alive", "pilots of the squadron still in the fight", c => c.Alive);
        Num("strength", "how many it launched with", c => c.Strength);
        Num("losses", "how many of them have been shot down", c => c.State.Lost.Count);
        Num("elapsed", "seconds since it launched", c => c.Now - c.State.Started);
        Num("meetings", "earlier meetings with this side", c => c.Enc.PriorMeetings);
        Num("tier", "the squadron's tier", c => c.Enc.Tier);
        Num("confidence", "0 to 1: the speaker's confidence now", c => c.Mood(m => m.Confidence, 0.5f));
        Num("stress", "0 to 1", c => c.Mood(m => m.Stress, 0f));
        Num("anger", "0 to 1", c => c.Mood(m => m.Anger, 0f));
        Num("cohesion", "0 to 1: how much they still work as one", c => c.Mood(m => m.Cohesion, 1f));
        Num("respect", "0 to 1: for the pilot they hunt", c => c.Mood(m => m.Respect, 0f));
        Num("composure", "0 to 1: a trait, it does not change", c => c.Persona?.Composure ?? 0.5f);
        Num("verbosity", "0 to 1: a trait", c => c.Persona?.Verbosity ?? 0.5f);
        Num("missilesEvaded", "missiles the speaker has dodged", c => c.Persona?.Evaded ?? 0);
        Num("squadronEvaded", "missiles the whole squadron has dodged", c => c.State.Evaded);
        Num("kills", "aircraft the speaker has shot down this time", c => c.Persona?.Kills ?? 0);
        Num("squadronKills", "aircraft the squadron has shot down this time", c => c.State.Kills);
        Num("missedShots", "missiles in a row that have missed", c => c.State.Missed);

        Flag("isLead", "the speaker leads now", c => c.Speaker != null && c.Speaker == RadioCast.CurrentLead(c.Enc));
        Flag("originalLead", "the speaker is the leader it launched with", c => c.Speaker is { Lead: true });
        Flag("leadLost", "the leader it launched with is gone", c => c.State.Lost.Any(m => m.Lead));
        Flag("lastSurvivor", "the speaker is the only one left of two or more", c => c.State.Surviving == 1 && c.Strength > 1);
        Flag("met", "this squadron has fought this side before", c => c.Enc.PriorMeetings > 0);
        Flag("grudge", "it lost a pilot to them then", c => c.Enc.PriorMeetings > 0 && !string.IsNullOrEmpty(c.Enc.PriorFallen));
        Flag("support", "a friendly squadron sent against hostile aces", c => c.Enc.Supporting != null);
        Flag("rivalUp", "another ace squadron is fighting this one now", c => c.Rival is { Ended: false });
        Flag("formation", "still in formation on the way in", c => c.Enc.FormationHeld);
        Flag("ejected", "the pilot the line is about has ejected (true) or was still in the aircraft (false)", c => RadioCast.Ejected(c.Subject));
        Flag("targetFlying", "the hunted pilot is flying", c => c.Target != null && !c.Target.disabled);
        Flag("targetDamaged", "the hunted pilot's aircraft has been hit", c => c.State.TargetHit);

        Text("speaker", "the speaker's callsign", c => One(c.Speaker?.Callsign));
        Text("subject", "the callsign of the pilot the line is about", c => One(c.Subject?.Callsign ?? c.SubjectCallsign));
        Text("flying", "callsigns of those still in the fight", c => c.Enc.Members.Where(m => RadioCast.InFight(c.Enc, m)).Select(m => m.Callsign));
        Text("lost", "callsigns of those shot down", c => c.State.Lost.Select(m => m.Callsign));
        Text("personality", "the speaker's personality", c => One(c.Persona?.Profile.Name), () => RadioPersonalities.All.Keys);
        Text("role", "lead, wingman, or the job: fighter, escort, cas, sead, strike", c => RadioCast.RolesOf(c.Enc, c.Speaker), () => new[] { "lead", "wingman", "fighter", "escort", "cas", "sead", "strike" });
        Text("mission", "hunt, cas or strike", c => One(c.Enc.Mission.ToString()), () => Enum.GetNames(typeof(AceMission)).Select(n => n.ToLowerInvariant()));
        Text("aircraft", "the speaker's aircraft, or any part of its name", c => One(c.Speaker?.Aircraft?.definition?.unitName));
        Text("faction", "the aces' side: BDF or PALA", c => One(c.Enc.Side.ToString()), () => new[] { "BDF", "PALA" });
        Text("rival", "the name of the other ace squadron", c => One(c.Rival?.SquadronName));
        Text("lastOutcome", "how the last meeting ended: withdraw, escaped or defeated", c => One(c.Enc.PriorOutcome), () => new[] { "withdraw", "escaped", "defeated" });
        Text("target", "the hunted pilot's name", c => One(Session.PlayerName(c.Enc.TargetPlayer)));
    }
}

/// <summary>One checked condition of a line: a definition from the catalog and what it is compared with.</summary>
internal sealed class RadioTest
{
    public RadioConditionDef Def;
    public string Written;       // as in the file: "aliveMin"
    public float Min = float.NegativeInfinity, Max = float.PositiveInfinity;
    public bool Want;
    public List<string> AnyOf;   // text: one of these ("!x": not x)

    internal bool Holds(RadioContext c)
    {
        switch (Def.Type)
        {
            case RadioConditionDef.Kind.Number:
                float v = Def.Number(c);
                return v >= Min - 0.0001f && v <= Max + 0.0001f;
            case RadioConditionDef.Kind.Flag:
                return Def.Flag(c) == Want;
            default:
                bool any = false, positive = false;
                foreach (var want in AnyOf)
                {
                    bool not = want.StartsWith("!");
                    string w = not ? want.Substring(1) : want;
                    bool match = false;
                    foreach (var have in Def.Text(c))
                        if (Def.Name == "aircraft" ? have.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0 : string.Equals(have, w, StringComparison.OrdinalIgnoreCase)) match = true;
                    if (not) { if (match) return false; }
                    else { positive = true; any |= match; }
                }
                return any || !positive;
        }
    }

    internal string Why(RadioContext c)
    {
        string have = Def.Type == RadioConditionDef.Kind.Number ? Def.Number(c).ToString("0.##") : Def.Type == RadioConditionDef.Kind.Flag ? Def.Flag(c).ToString().ToLowerInvariant()
            : string.Join("/", Def.Text(c).DefaultIfEmpty("nothing"));
        string want = Def.Type == RadioConditionDef.Kind.Number ? (float.IsNegativeInfinity(Min) ? $"at most {Max:0.##}" : float.IsPositiveInfinity(Max) ? $"at least {Min:0.##}" : Min == Max ? $"{Min:0.##}" : $"{Min:0.##} to {Max:0.##}")
            : Def.Type == RadioConditionDef.Kind.Flag ? Want.ToString().ToLowerInvariant() : string.Join(" or ", AnyOf);
        return $"{Def.Name} is {have}, needs {want}";
    }

    /// <summary>Reads one "conditions" block. Anything it cannot use is reported, and makes the entry unusable (null).</summary>
    internal static List<RadioTest> Parse(JToken token, string where, List<string> problems)
    {
        var list = new List<RadioTest>();
        if (token == null || token.Type == JTokenType.Null) return list;
        if (token is not JObject o) { problems.Add($"{where}: \"conditions\" should be {{ \"aliveMax\": 2, ... }}."); return null; }
        bool ok = true;
        foreach (var p in o.Properties())
        {
            string name = p.Name, end = "";
            if (!RadioCatalog.Conditions.TryGetValue(name, out var def))
            {
                foreach (var e in new[] { "Min", "Max" })
                    if (name.EndsWith(e, StringComparison.OrdinalIgnoreCase) && RadioCatalog.Conditions.TryGetValue(name.Substring(0, name.Length - 3), out def) && def.Type == RadioConditionDef.Kind.Number) { end = e; break; }
                    else def = null;
            }
            if (def == null)
            {
                problems.Add($"{where}: unknown condition \"{name}\"{SquadronCheck.Suggest(name, RadioCatalog.Conditions.Keys)}; the entry is left out.");
                ok = false;
                continue;
            }
            var t = new RadioTest { Def = def, Written = name };
            string bad = null;
            switch (def.Type)
            {
                case RadioConditionDef.Kind.Number:
                    if (p.Value.Type is not (JTokenType.Integer or JTokenType.Float)) { bad = "a number"; break; }
                    float v = p.Value.Value<float>();
                    if (end != "Max") t.Min = v;
                    if (end != "Min") t.Max = v;
                    break;
                case RadioConditionDef.Kind.Flag:
                    if (p.Value.Type != JTokenType.Boolean) { bad = "true or false"; break; }
                    t.Want = p.Value.Value<bool>();
                    break;
                default:
                    var values = p.Value is JArray a ? a.ToList() : new List<JToken> { p.Value };
                    if (values.Count == 0 || values.Any(x => x.Type != JTokenType.String)) { bad = "a word or a list of words"; break; }
                    t.AnyOf = values.Select(x => x.ToString().Trim()).ToList();
                    if (def.Known != null)
                        foreach (var w in t.AnyOf.Select(x => x.TrimStart('!')).Where(x => !def.Known().Contains(x, StringComparer.OrdinalIgnoreCase)))
                            problems.Add($"{where}: \"{name}\": \"{w}\" is not known{SquadronCheck.Suggest(w, def.Known())}; it never matches.");
                    break;
            }
            if (bad != null) { problems.Add($"{where}: condition \"{name}\" needs {bad}; the entry is left out."); ok = false; continue; }
            list.Add(t);
        }
        return ok ? list : null;
    }
}
