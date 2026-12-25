using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>One line as written: a plain string in the file, or an object with "text" and the rest. Never changes in play.</summary>
internal sealed class RadioLine
{
    public string Id, Text;
    public float Weight = 1f;
    public float? Cooldown;             // s before the same squadron says it again
    public string Voice;                // its own recording ("lines/x.ogg@0:04-0:07")
    public List<RadioTest> Conditions;
    public string Key;                  // the line key it is under
    public int Index;                   // its place in the list as written ("voice" lists go by it)
    public string Owner;                // the pilot whose own line it is
    public string From;                 // where it came from, for the debug window

    /// <summary>What the recording is found by, the same on every machine with the squadron installed.</summary>
    internal string Ref => (Owner != null ? Owner + "/" : "") + (Id ?? $"{Key}#{Index}");
    internal string Label => Id ?? (Text.Length > 40 ? Text.Substring(0, 40) + "..." : Text);
}

/// <summary>One turn of a conversation.</summary>
internal sealed class RadioTurn
{
    public string Speaker;              // a role, or a selector
    public float Delay;                 // s after the turn before has finished
    public RadioLine Line;
}

/// <summary>An exchange between several speakers, as written.</summary>
internal sealed class RadioConversation
{
    public string Id, Key, From;
    public float Weight = 1f;
    public bool OncePerEncounter = true;
    public List<RadioTest> Conditions;
    public Dictionary<string, string> Roles = new(StringComparer.OrdinalIgnoreCase); // role -> selector
    public List<RadioTurn> Turns = new();
    public List<RadioTurn> OnSpeakerLost, OnCombatStarted, OnLeadLost, OnInterrupted;
}

/// <summary>What a squadron allows its radio to do ("radio" in its file). Unset: the usual.</summary>
internal sealed class RadioOptions
{
    /// <summary>The mod's own lines may fill in for keys the squadron has none for.</summary>
    public bool? Fallback;
    /// <summary>The mod's own lines for a personality may be used.</summary>
    public bool? PersonalityLines;
    /// <summary>Talk without an event behind it.</summary>
    public bool? Ambient;
    /// <summary>Their mood changes with the fight.</summary>
    public bool? Emotions;
    /// <summary>The mod's own conversations may be used.</summary>
    public bool? Conversations;

    internal static readonly string[] Names = { "fallback", "personalityLines", "ambient", "emotions", "conversations" };
}

/// <summary>Reads the radio parts of a squadron.json. A bad entry is reported and left out; the rest still works.</summary>
internal static class RadioScript
{
    internal const int MaxTurns = 12, MaxResponse = 4;
    private const float MaxDelay = 20f;
    private static readonly string[] LineFields = { "id", "text", "weight", "conditions", "cooldown", "voice" };
    private static readonly string[] ConversationFields = { "id", "weight", "oncePerEncounter", "conditions", "roles", "turns", "onSpeakerLost", "onCombatStarted", "onLeadLost", "onInterrupted" };
    private static readonly string[] TurnFields = { "speaker", "delay", "id", "text", "conditions", "voice" };

    internal static void Read(SquadronDef def, List<string> problems)
    {
        def.Lines = Lines(def.LinesRaw, null, "squadron.json", "\"lines\"", problems);
        def.RadioOptions = Options(def.RadioRaw, problems);
        def.Talks = Conversations(def.ConversationsRaw, problems);
        if (def.Personality is { Length: > 0 }) CheckPersonality(def.Personality, "\"personality\"", problems);
        var ids = new HashSet<string>();
        void Seen(IEnumerable<RadioLine> lines, string where)
        {
            foreach (var l in lines)
                if (l.Id != null && !ids.Add(l.Ref)) problems.Add($"{where}: the id \"{l.Id}\" is used twice; recordings and history go by it, so each needs its own.");
        }
        if (def.Lines != null) Seen(def.Lines.Values.SelectMany(x => x), "\"lines\"");
        foreach (var m in def.Members ?? new List<MemberDef>())
        {
            if (m == null) continue;
            string who = m.Callsign ?? "a member";
            m.Lines = Lines(m.LinesRaw, m.Callsign, who, $"{who}'s \"lines\"", problems);
            if (m.Lines != null) Seen(m.Lines.Values.SelectMany(x => x), $"{who}'s \"lines\"");
            if (m.PersonalityRaw != null && m.PersonalityRaw.Type != JTokenType.Null)
            {
                if (m.PersonalityRaw.Type == JTokenType.String) { m.Personality = m.PersonalityRaw.ToString(); CheckPersonality(m.Personality, $"{who}'s \"personality\"", problems); }
                else problems.Add($"{who}'s \"personality\" should be a word such as \"professional\"; it is ignored.");
            }
            m.Traits = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            if (m.Extra == null) continue;
            foreach (var pair in m.Extra)
            {
                if (!RadioPersonalities.Traits.Contains(pair.Key, StringComparer.OrdinalIgnoreCase)) continue; // an unknown field: SquadronCheck says so
                if (pair.Value.Type is JTokenType.Integer or JTokenType.Float)
                {
                    float v = pair.Value.Value<float>();
                    if (v is < 0f or > 1f) problems.Add($"{who}'s \"{pair.Key}\": {v} is outside 0 to 1; it is clamped.");
                    m.Traits[pair.Key] = Mathf.Clamp01(v);
                }
                else problems.Add($"{who}'s \"{pair.Key}\" should be a number from 0 to 1; it is ignored.");
            }
        }
        // Roles that name a pilot must name one of theirs.
        foreach (var c in def.Talks.Values.SelectMany(x => x))
            foreach (var s in c.Roles.Values.Concat(AllTurns(c).Select(t => t.Speaker)).Distinct())
                if (!c.Roles.ContainsKey(s) && !RadioCast.KnownSelector(s, def))
                    problems.Add($"Conversation \"{c.Id}\": no speaker \"{s}\"; it is not a role of the conversation, a selector or a callsign. The conversation is never used.");
    }

    internal static IEnumerable<RadioTurn> AllTurns(RadioConversation c) =>
        c.Turns.Concat(c.OnSpeakerLost ?? new()).Concat(c.OnCombatStarted ?? new()).Concat(c.OnLeadLost ?? new()).Concat(c.OnInterrupted ?? new());

    private static void CheckPersonality(string name, string where, List<string> problems)
    {
        foreach (var n in Variants.Entries(name))
            if (!RadioPersonalities.All.ContainsKey(n))
                problems.Add($"{where}: \"{n}\" is not known{SquadronCheck.Suggest(n, RadioPersonalities.All.Keys)}; use one of {string.Join(", ", RadioPersonalities.All.Keys)}. \"professional\" is used.");
    }

    /// <summary>{ "evade": ["text", { "text": ..., "conditions": ... }] }; one line may also stand without the list.</summary>
    internal static Dictionary<string, List<RadioLine>> Lines(JToken token, string owner, string from, string where, List<string> problems)
    {
        if (token == null || token.Type == JTokenType.Null) return null;
        var all = new Dictionary<string, List<RadioLine>>();
        if (token is not JObject o) { problems.Add($"{where} should be {{ \"evade\": [\"...\"], ... }}; it is ignored."); return all; }
        foreach (var p in o.Properties())
        {
            var list = all[p.Name] = new List<RadioLine>();
            var entries = p.Value is JArray a ? a.ToList() : new List<JToken> { p.Value };
            for (int i = 0; i < entries.Count; i++)
            {
                var line = Line(entries[i], $"{where} \"{p.Name}\" #{i + 1}", LineFields, problems);
                if (line == null) continue;
                line.Key = p.Name;
                line.Index = i;
                line.Owner = owner;
                line.From = from;
                list.Add(line);
            }
        }
        return all;
    }

    private static RadioLine Line(JToken t, string where, string[] fields, List<string> problems)
    {
        if (t.Type == JTokenType.Null) return null;
        if (t.Type == JTokenType.String)
        {
            string s = t.ToString();
            return string.IsNullOrWhiteSpace(s) ? null : new RadioLine { Text = Checked(s, where, problems) };
        }
        if (t is not JObject o) { problems.Add($"{where} should be a text or {{ \"text\": ... }}; it is left out."); return null; }
        foreach (var p in o.Properties())
            if (!fields.Contains(p.Name)) problems.Add($"{where}: unknown field \"{p.Name}\"{SquadronCheck.Suggest(p.Name, fields)}; it is ignored.");
        string text = Str(o, "text");
        if (string.IsNullOrWhiteSpace(text)) { problems.Add($"{where} has no \"text\"; it is left out."); return null; }
        var tests = RadioTest.Parse(o["conditions"], where, problems);
        if (tests == null) return null;
        return new RadioLine
        {
            Id = Str(o, "id"), Text = Checked(text, where, problems), Voice = Str(o, "voice"), Conditions = tests.Count > 0 ? tests : null,
            Weight = Number(o, "weight", 1f, 0f, 100f, where, problems) ?? 1f, Cooldown = Number(o, "cooldown", null, 0f, 3600f, where, problems),
        };
    }

    private static string Checked(string text, string where, List<string> problems)
    {
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"\{([A-Za-z]+)\}"))
            if (RadioCatalog.Placeholders.All(p => p.name != m.Groups[1].Value))
                problems.Add($"{where}: unknown placeholder \"{m.Value}\"{SquadronCheck.Suggest(m.Groups[1].Value, RadioCatalog.Placeholders.Select(p => p.name))}; it is shown as written.");
        return text;
    }

    private static string Str(JObject o, string name) => o[name] is { Type: JTokenType.String } v && !string.IsNullOrWhiteSpace(v.ToString()) ? v.ToString() : null;

    private static float? Number(JObject o, string name, float? otherwise, float min, float max, string where, List<string> problems)
    {
        var v = o[name];
        if (v == null || v.Type == JTokenType.Null) return otherwise;
        if (v.Type is not (JTokenType.Integer or JTokenType.Float)) { problems.Add($"{where}: \"{name}\" should be a number; it is ignored."); return otherwise; }
        return Mathf.Clamp(v.Value<float>(), min, max);
    }

    private static RadioOptions Options(JToken token, List<string> problems)
    {
        var r = new RadioOptions();
        if (token == null || token.Type == JTokenType.Null) return r;
        if (token is not JObject o) { problems.Add("\"radio\" should be { \"fallback\": false, ... }; it is ignored."); return r; }
        foreach (var p in o.Properties())
        {
            if (!RadioOptions.Names.Contains(p.Name)) { problems.Add($"\"radio\": unknown field \"{p.Name}\"{SquadronCheck.Suggest(p.Name, RadioOptions.Names)}; it is ignored."); continue; }
            if (p.Value.Type != JTokenType.Boolean) { problems.Add($"\"radio\": \"{p.Name}\" should be true or false; it is ignored."); continue; }
            bool v = p.Value.Value<bool>();
            switch (p.Name)
            {
                case "fallback": r.Fallback = v; break;
                case "personalityLines": r.PersonalityLines = v; break;
                case "ambient": r.Ambient = v; break;
                case "emotions": r.Emotions = v; break;
                case "conversations": r.Conversations = v; break;
            }
        }
        return r;
    }

    internal static Dictionary<string, List<RadioConversation>> Conversations(JToken token, List<string> problems, string from = "squadron.json")
    {
        var all = new Dictionary<string, List<RadioConversation>>();
        if (token == null || token.Type == JTokenType.Null) return all;
        if (token is not JObject o) { problems.Add("\"conversations\" should be { \"chatterIngress\": [ ... ] }; it is ignored."); return all; }
        var ids = new HashSet<string>();
        foreach (var p in o.Properties())
        {
            if (RadioCatalog.EventOf(p.Name) == null) problems.Add($"\"conversations\": unknown key \"{p.Name}\"{SquadronCheck.Suggest(p.Name, RadioCatalog.Events.Keys)}; it is never used.");
            var list = all[p.Name] = new List<RadioConversation>();
            int n = 0;
            foreach (var t in p.Value is JArray a ? a.ToList() : new List<JToken> { p.Value })
            {
                n++;
                string id = t is JObject x ? Str(x, "id") : null;
                string where = $"Conversation {(id != null ? $"\"{id}\"" : $"\"{p.Name}\" #{n}")}";
                if (t is not JObject c) { problems.Add($"{where} should be an object with \"turns\"; it is left out."); continue; }
                foreach (var f in c.Properties())
                    if (!ConversationFields.Contains(f.Name)) problems.Add($"{where}: unknown field \"{f.Name}\"{SquadronCheck.Suggest(f.Name, ConversationFields)}; it is ignored.");
                var talk = new RadioConversation { Id = id ?? $"{p.Name}-{n}", Key = p.Name, From = from, Weight = Number(c, "weight", 1f, 0f, 100f, where, problems) ?? 1f };
                if (!ids.Add(talk.Id)) problems.Add($"{where}: the id is used twice; each conversation needs its own.");
                if (c["oncePerEncounter"] is { Type: JTokenType.Boolean } once) talk.OncePerEncounter = once.Value<bool>();
                talk.Conditions = RadioTest.Parse(c["conditions"], where, problems);
                if (talk.Conditions == null) continue;
                if (c["roles"] is JObject roles)
                    foreach (var r in roles.Properties())
                        if (r.Value.Type == JTokenType.String) talk.Roles[r.Name] = r.Value.ToString().Trim();
                        else problems.Add($"{where}: role \"{r.Name}\" should be a selector such as \"wingman\"; it is ignored.");
                talk.Turns = Turns(c["turns"], talk, "turns", where, MaxTurns, problems);
                if (talk.Turns == null || talk.Turns.Count == 0) { problems.Add($"{where} has no usable \"turns\"; it is left out."); continue; }
                talk.OnSpeakerLost = Turns(c["onSpeakerLost"], talk, "onSpeakerLost", where, MaxResponse, problems);
                talk.OnCombatStarted = Turns(c["onCombatStarted"], talk, "onCombatStarted", where, MaxResponse, problems);
                talk.OnLeadLost = Turns(c["onLeadLost"], talk, "onLeadLost", where, MaxResponse, problems);
                talk.OnInterrupted = Turns(c["onInterrupted"], talk, "onInterrupted", where, MaxResponse, problems);
                list.Add(talk);
            }
        }
        return all;
    }

    private static List<RadioTurn> Turns(JToken token, RadioConversation talk, string field, string where, int most, List<string> problems)
    {
        if (token == null || token.Type == JTokenType.Null) return null;
        var list = new List<RadioTurn>();
        foreach (var t in token is JArray a ? a.ToList() : new List<JToken> { token })
        {
            string at = $"{where}, {field} #{list.Count + 1}";
            if (list.Count >= most) { problems.Add($"{where}: \"{field}\" has more than {most} turns; the rest is left out."); break; }
            if (t is not JObject o) { problems.Add($"{at} should be {{ \"speaker\": ..., \"text\": ... }}; the conversation is left out."); return null; }
            var line = Line(t, at, TurnFields, problems);
            string speaker = Str(o, "speaker");
            if (line == null) return null;
            if (speaker == null) { problems.Add($"{at} has no \"speaker\"; the conversation is left out."); return null; }
            line.Key = $"{talk.Id}.{field}";
            line.Index = list.Count;
            line.From = talk.From;
            list.Add(new RadioTurn { Speaker = speaker.Trim(), Delay = Number(o, "delay", list.Count == 0 ? 0f : 0.8f, 0f, MaxDelay, at, problems) ?? 0.8f, Line = line });
        }
        return list;
    }
}
