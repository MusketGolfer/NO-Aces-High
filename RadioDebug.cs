using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>A flight that exists only for the radio: no aircraft, no mission. The test bench and the self-test use it.</summary>
internal static class RadioBench
{
    internal sealed class Clock : RadioDirector.IRadioClock
    {
        public float Now { get; set; } = 100f;
        public float Air { get; set; } = 100f;
        public void Step(float dt, float scale = 1f) { Now += dt * scale; if (scale > 0f) Air += dt; }
    }

    /// <summary>A squadron from its file, or a made-up one for a null <paramref name="def"/>.</summary>
    internal static ActiveEncounter Flight(SquadronDef def, int size = 4, NamingScheme scheme = NamingScheme.Classic, string name = "Test Flight")
    {
        def ??= new SquadronDef { Squadron = name, Members = Enumerable.Range(1, size).Select(i => new MemberDef { Callsign = $"{name.Split(' ')[0]} {i}", Name = $"{name} pilot {i}", Lead = i == 1 }).ToList() };
        var enc = new ActiveEncounter
        {
            Def = def, Sandbox = true, SquadronName = def.Squadron ?? "Test", Title = def.Title ?? "", Unit = def.Unit ?? "", Designation = def.Designation ?? "", Tier = def.Tier ?? 3,
            Side = Factions.Parse(def.Faction), Scheme = Variants.TryParse(def.Naming, out NamingScheme s) ? s : scheme, FormationHeld = true, NetId = -1,
        };
        foreach (var m in (def.Members is { Count: > 0 } ? def.Members : Enumerable.Range(1, size).Select(i => new MemberDef { Callsign = $"Ace {i}", Name = $"Ace pilot {i}", Lead = i == 1 }).ToList()).Where(m => m != null))
            enc.Members.Add(new AceMember { Def = m, Callsign = m.Callsign ?? $"Ace {enc.Members.Count + 1}", PilotName = m.Name ?? "", Lead = m.Lead, Vital = m.Vital });
        if (enc.Members.Count > 0 && !enc.Members.Any(m => m.Lead)) enc.Members[0].Lead = true;
        return enc;
    }

    internal static void Lose(RadioDirector radio, ActiveEncounter enc, AceMember m)
    {
        if (!m.Alive) return;
        m.Alive = false;
        radio.Casualty(enc, m);
    }
}

/// <summary>
/// The RADIO page of the Aces menu: a test bench with a radio of its own, where any squadron's lines and conversations can be tried
/// without a mission. And, for a look at the real radio in flight, a small window (9. Experimental and testing, RadioWindow).
/// </summary>
internal static class RadioDebug
{
    private static Rect _window = new(20f, 60f, 760f, 620f);
    private static Vector2 _scroll;

    // the bench
    private static readonly RadioBench.Clock Clock = new();
    private static RadioDirector _radio;
    private static ActiveEncounter _enc;
    private static int _squadron = -1, _speaker = -1;
    private static bool _details;
    private static int _frame;
    private static readonly List<(string speaker, string text, bool controller)> Heard = new();

    // ---- in flight: the live radio ----------------------------------------------------------------------------

    internal static void OnGUI()
    {
        if (Plugin.RadioWindow?.Value != true) return;
        var before = GUI.matrix;
        float scale = Mathf.Max(1f, Screen.height / 1000f); // readable on a big screen
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        _window = GUI.Window(0x0ACE5, _window, DrawLive, "Aces High radio");
        GUI.matrix = before;
    }

    private static void DrawLive(int id)
    {
        var colour = GUI.color;
        GUI.color = new Color(0.07f, 0.08f, 0.1f, 0.94f);
        GUI.DrawTexture(new Rect(2f, 18f, _window.width - 4f, _window.height - 20f), Texture2D.whiteTexture);
        GUI.color = colour;
        GUILayout.BeginHorizontal();
        RadioDirector.Main.Tracing = GUILayout.Toggle(RadioDirector.Main.Tracing, " Record how lines are chosen");
        if (GUILayout.Button("Close", GUILayout.Width(70f))) Plugin.RadioWindow.Value = false;
        GUILayout.EndHorizontal();
        _scroll = GUILayout.BeginScrollView(_scroll);
        Show(RadioDirector.Main, Encounters.Live.ToList());
        GUILayout.EndScrollView();
        GUI.DragWindow(new Rect(0f, 0f, 10000f, 20f));
    }

    private static void Head(string text) => GUILayout.Label($"<b>{text}</b>", Rich);
    private static GUIStyle _rich;
    private static GUIStyle Rich => _rich ??= new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true };
    private static void Line(string text) => GUILayout.Label(Plain(text), Rich);
    private static string Plain(string text) => text.Replace("<", "\u2039");

    private static void Show(RadioDirector radio, List<ActiveEncounter> flights)
    {
        float now = radio.Now;
        Head("On the air");
        foreach (var (audience, line, left) in radio.OnAir)
            Line($"{Factions.Short(audience)}: {(left > 0f ? $"{line.Speaker}: {line.Text}  ({left:0.0} s left, {line.Priority})" : $"quiet for {-left:0} s")}");
        Head($"Waiting ({radio.Waiting.Count})");
        foreach (var r in radio.Waiting.OrderByDescending(r => r.Priority))
            Line($"{r.Priority}  {r.Key}, {r.Who} of {r.Enc.SquadronName}: {(now < r.At ? $"in {r.At - now:0.0} s" : "ready")}, gone in {r.Until - now:0.0} s{(r.Talk != null ? $", conversation {r.Talk.Def.Id}" : "")}");
        foreach (var t in radio.Talks)
            Line($"Conversation {t.Def.Id}{(t.Response ? " (cut short)" : "")}: turn {t.Next} of {t.Turns.Count}; " + string.Join(", ", t.Cast.Select(c => $"{c.Key} = {c.Value.Member?.Callsign ?? c.Value.Controller}")));
        foreach (var e in flights)
        {
            if (e.Radio == null) continue;
            var s = e.Radio;
            Head($"{e.SquadronName}: {s.Surviving} of {s.Strength}, meetings {e.PriorMeetings}{(string.IsNullOrEmpty(e.PriorFallen) ? "" : $", grudge for {e.PriorFallen}")}{(now < s.QuietUntil ? $", no small talk for {s.QuietUntil - now:0} s" : "")}");
            foreach (var m in e.Members.Where(m => !m.Launched))
            {
                var p = s.Persona(m);
                var mood = p.Mood(now, s.InFight(now));
                Line($"{(m.Alive ? "" : "(down) ")}{m.Callsign}: {p.Profile.Name}; confidence {mood.Confidence:0.00}, stress {mood.Stress:0.00}, anger {mood.Anger:0.00}, cohesion {mood.Cohesion:0.00}, respect {mood.Respect:0.00}; " +
                     $"talkative {p.Verbosity:0.00}, composed {p.Composure:0.00}; {p.Spoken} lines{(p.Spoken > 0 ? $", last {now - p.LastSpoke:0} s ago" : "")}");
            }
            var waits = s.SaidAt.Where(x => RadioCatalog.EventOf(x.Key) is { } ev && now - x.Value < ev.Cooldown).Select(x => $"{x.Key} {RadioCatalog.EventOf(x.Key).Cooldown - (now - x.Value):0} s").ToList();
            if (waits.Count > 0) Line("Not again yet: " + string.Join(", ", waits));
        }
        Head("Said");
        foreach (var h in Enumerable.Reverse(radio.History).Take(12)) Line($"{now - h.Time:0} s ago, {h.Key}  {h.Speaker}: {h.Text}   [{h.Source}{(h.Line.Id != null ? ", " + h.Line.Id : "")}]");
        Head("Not said");
        foreach (var n in Enumerable.Reverse(radio.Notes).Take(12)) Line(n);
        if (radio.Choices.Count > 0)
        {
            Head("How the last lines were chosen");
            foreach (var c in Enumerable.Reverse(radio.Choices).Take(4)) Line(c);
        }
    }

    // ---- the Aces menu's page -----------------------------------------------------------------------------------

    private static void Reset()
    {
        _radio = new RadioDirector(Clock, tx => { Heard.Add((tx.Speaker, tx.Text, tx.Member == null)); if (Heard.Count > 30) Heard.RemoveAt(0); }) { Sandbox = true, Tracing = true };
        var def = _squadron >= 0 && _squadron < Squadrons.Handmade.Count ? Squadrons.Handmade[_squadron] : null;
        _enc = RadioBench.Flight(def, 4, NamingScheme.Classic, $"Bench{Mathf.Abs(Environment.TickCount) % 1000} Flight");
        RadioState.Of(_enc, Clock.Now);
        _ = _enc.Radio.Strength;
        _speaker = -1;
        Heard.Clear();
    }

    /// <summary>Puts a fight in progress on the bench, for a picture of it (self-test, menu screenshots).</summary>
    internal static void Demo(string squadron)
    {
        _squadron = Squadrons.Handmade.FindIndex(d => d.Squadron == squadron);
        Reset();
        Fight();
        _radio.Request(_enc, "evade", _enc.Members[1], 0f);
        RadioBench.Lose(_radio, _enc, _enc.Members[0]);
    }

    private static void Fight()
    {
        _enc.FormationHeld = false;
        _radio.CombatStarted(_enc);
        _radio.Request(_enc, "break", RadioCast.CurrentLead(_enc), 0.3f);
    }

    // What the guide leaves out, this page does too.
    private static readonly HashSet<string> Unlisted = new() { "dronesDone", "vitalLaunch", "vitalLeaving", "vitalAway", "withdrawCalled" };
    private static readonly (string title, Func<RadioEvent, bool> which)[] Groups =
    {
        ("The encounter", e => e.Category is RadioCategory.Critical or RadioCategory.Encounter),
        ("Fighting", e => e.Category is RadioCategory.Tactics or RadioCategory.Reaction),
        ("Remarks and small talk", e => e.Category is RadioCategory.Character or RadioCategory.Ambient or RadioCategory.Incidental),
    };

    internal static void DrawPage(GUIStyle heading, GUIStyle rich, GUIStyle small)
    {
        if (_radio == null) Reset();
        // Once a frame, and before anything is laid out: a line that comes in must not change the page between layout and drawing.
        if (Event.current.type == EventType.Layout && _frame != Time.frameCount)
        {
            _frame = Time.frameCount;
            Clock.Step(Mathf.Min(Time.unscaledDeltaTime, 0.1f));
            _radio.Tick();
        }
        GUILayout.Label("Try out how a squadron talks. Pick one, start the fight, set things off and shoot its pilots down: only this page hears it. " +
                        "Lines come with the same pauses and priorities as in a mission. Hold the pointer over a button to see what it stands for.", rich);
        GUILayout.Space(6);

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("\u25C4", GUILayout.Width(36f), GUILayout.Height(28f))) { _squadron = _squadron <= -1 ? Squadrons.Handmade.Count - 1 : _squadron - 1; Reset(); }
        GUILayout.Label(_squadron < 0 ? "Random squadron" : _enc.SquadronName, heading, GUILayout.Width(260f));
        if (GUILayout.Button("\u25BA", GUILayout.Width(36f), GUILayout.Height(28f))) { _squadron = _squadron >= Squadrons.Handmade.Count - 1 ? -1 : _squadron + 1; Reset(); }
        GUILayout.Space(16);
        if (GUILayout.Button(new GUIContent(_squadron < 0 ? "New pilots" : "Start over", "Everybody back in the air, nothing said yet."), GUILayout.Height(28f))) Reset();
        if (GUILayout.Button(new GUIContent("Reload files", "Reads the squadron files again, after you have changed one."), GUILayout.Height(28f)))
        {
            string name = _squadron >= 0 ? _enc.SquadronName : null;
            Squadrons.Reload();
            _squadron = name != null ? Squadrons.Handmade.FindIndex(d => d.Squadron == name) : -1;
            Reset();
        }
        if (GUILayout.Button(new GUIContent("Forget what was said", "Lines, conversations and waiting times start afresh; the losses stay."), GUILayout.Height(28f))) { _enc.Radio.Forget(); _radio.History.Clear(); }
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent($"Met before: {(_enc.PriorMeetings == 0 ? "never" : _enc.PriorMeetings == 1 ? "once" : _enc.PriorMeetings + " times")}", "Rematch lines and the met and meetings conditions."))) _enc.PriorMeetings = (_enc.PriorMeetings + 1) % 4;
        if (GUILayout.Button(new GUIContent($"Grudge: {(string.IsNullOrEmpty(_enc.PriorFallen) ? "no" : "for " + _enc.PriorFallen)}", "They lost a pilot to you last time.")))
        {
            _enc.PriorFallen = string.IsNullOrEmpty(_enc.PriorFallen) ? _enc.Members.Last().Callsign : null;
            if (_enc.PriorFallen != null && _enc.PriorMeetings == 0) _enc.PriorMeetings = 1;
        }
        if (GUILayout.Button(new GUIContent($"Mission: {_enc.Mission}", "Hunting you, close air support or a strike."))) _enc.Mission = _enc.Mission == AceMission.Hunt ? AceMission.Cas : _enc.Mission == AceMission.Cas ? AceMission.Strike : AceMission.Hunt;
        if (_enc.Ended) GUILayout.Label("It is over. Start over to go again.", rich);
        else
        {
            if (GUILayout.Button(_enc.FormationHeld ? "Start the fight" : "Fighting") && _enc.FormationHeld) Fight();
            if (GUILayout.Button(new GUIContent("End: beaten", "The whole squadron is down."))) End("defeated");
            if (GUILayout.Button(new GUIContent("End: they leave", "They break off and go home."))) End("withdraw");
        }
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        GUILayout.Space(8);

        GUILayout.BeginHorizontal();
        GUILayout.BeginVertical(GUILayout.Width(540f));
        GUILayout.Label("Pilots", heading);
        for (int i = 0; i < _enc.Members.Count; i++) Pilot(i, rich);
        GUILayout.Label("Tick a pilot to have them speak; otherwise the radio picks who does.", small);
        GUILayout.EndVertical();
        GUILayout.Space(16);
        GUILayout.BeginVertical();
        GUILayout.Label("On the radio", heading);
        GUILayout.BeginVertical(GUI.skin.box, GUILayout.MinHeight(190f));
        if (Heard.Count == 0) GUILayout.Label("<i>Silence.</i>", rich);
        foreach (var (speaker, text, controller) in Enumerable.Reverse(Heard).Take(9))
            GUILayout.Label($"<b><color={(controller ? "#8CCCFF" : "#FF7A6B")}>{Plain(speaker)}</color></b>  {Plain(text)}", rich);
        GUILayout.EndVertical();
        GUILayout.EndVertical();
        GUILayout.EndHorizontal();
        GUILayout.Space(8);

        if (_enc.Def?.Talks is { Count: > 0 } talks)
        {
            GUILayout.Label("Its conversations", heading);
            Grid(talks.Values.SelectMany(x => x).ToList(), 4, t => new GUIContent(t.Id, $"{t.Key}, {t.Turns.Count} turns. Everyone in it must still be flying."), t => _radio.StartTalk(_enc, t, Speaker, _enc.Members.FirstOrDefault(m => !m.Alive)));
        }
        foreach (var (title, which) in Groups)
        {
            GUILayout.Label(title, heading);
            Grid(RadioCatalog.Events.Values.Where(e => !Unlisted.Contains(e.Key) && which(e)).ToList(), 7, e => new GUIContent(e.Key, e.About), Ask);
        }
        if (VoiceLines.Any(_enc.Def))
        {
            GUILayout.Label("Its recordings", heading);
            Grid(VoiceLines.Read(_enc.Def).Take(60).ToList(), 4, v => new GUIContent(v.reference, v.line?.Text ?? "(no text)"), v => VoiceLines.Preview(v.track));
        }
        GUILayout.Space(8);
        _details = GUILayout.Toggle(_details, " Show moods, waiting lines and how each line was chosen");
        if (_details) Show(_radio, new List<ActiveEncounter> { _enc });
    }

    private static void Pilot(int i, GUIStyle rich)
    {
        var m = _enc.Members[i];
        GUILayout.BeginHorizontal();
        if (GUILayout.Toggle(_speaker == i, " ", GUILayout.Width(24f)) != (_speaker == i)) _speaker = _speaker == i ? -1 : i;
        string who = RadioState.Of(_enc, Clock.Now).Persona(m).Profile.Name;
        GUILayout.Label(m.Alive ? $"{Plain(m.Callsign)}  <color=#9AA5B2>{who}</color>" : $"<color=#7A7F87>{Plain(m.Callsign)}  down</color>", rich, GUILayout.Width(220f));
        if (m.Alive && !_enc.Ended)
        {
            if (Small("Lose", "Shot down (on this page only).")) RadioBench.Lose(_radio, _enc, m);
            if (Small("Dodges", "Gets away from a missile.")) Did(m, "evade");
            if (Small("Scores", "Shoots an aircraft down.")) Did(m, "splash");
            if (Small("Is hit", "Damaged, still flying.")) Did(m, "memberDamaged");
            if (Small("Misses", "One of their missiles misses. Four in a row are worth a remark."))
            {
                RadioMoods.Did(_enc, m, "missed", Clock.Now);
                if (_enc.Radio.Missed >= 4) _radio.Request(_enc, "failedAttack", m, 0.2f);
            }
        }
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
    }

    private static bool Small(string text, string tip) => GUILayout.Button(new GUIContent(text, tip), GUILayout.Width(56f));

    private static void Did(AceMember m, string what)
    {
        RadioMoods.Did(_enc, m, what, Clock.Now);
        _radio.Request(_enc, what, m, 0.2f);
    }

    private static void Grid<T>(List<T> items, int across, Func<T, GUIContent> label, Action<T> click)
    {
        for (int i = 0; i < items.Count; i += across)
        {
            GUILayout.BeginHorizontal();
            for (int j = i; j < Mathf.Min(i + across, items.Count); j++)
                if (GUILayout.Button(label(items[j]), GUILayout.Width(1090f / across - 4f))) click(items[j]);
            GUILayout.EndHorizontal();
        }
    }

    private static AceMember Speaker => _speaker >= 0 && _speaker < _enc.Members.Count ? _enc.Members[_speaker] : null;

    private static void Ask(RadioEvent ev)
    {
        if (ev.Category == RadioCategory.Ambient && _radio.Ambient(_enc, ev.Key, Speaker)) return;
        _radio.Request(_enc, ev.Key, ev.Controller ? null : Speaker ?? RadioCast.CurrentLead(_enc), 0f, subject: _enc.Members.FirstOrDefault(m => !m.Alive));
    }

    private static void End(string reason)
    {
        if (_enc.Ended) return;
        _enc.Ended = true;
        _radio.Ended(_enc);
        _radio.Request(_enc, reason, reason == "withdraw" ? RadioCast.CurrentLead(_enc, true) : null, 0.5f, closes: true, beaten: reason == "defeated");
    }
}
