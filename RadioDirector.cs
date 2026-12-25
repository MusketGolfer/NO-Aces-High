using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>Something the radio has been asked to say, waiting its turn. What exactly is said is decided when it goes out.</summary>
internal sealed class RadioRequest
{
    public int Id;
    public string Key;
    public RadioEvent Event;
    public ActiveEncounter Enc;
    public AceMember Speaker, Subject;
    public string SubjectCallsign;
    public FactionHQ Audience;
    public int Priority;
    public float At, Until;             // game time: not before, not after
    public bool Announce, Closes, Beaten;
    public bool Casualty;               // picks its own key from what was lost (RadioDirector.LossKeys)
    public Func<bool> StillTrue;        // asked again just before it goes out
    public RadioTalk Talk;              // a turn of a running conversation
    public RadioTurn Turn;
    public string Controller;           // that turn's speaker, when it is no pilot

    public string Who => Speaker?.Callsign ?? Controller ?? "?";
}

/// <summary>A line on the air.</summary>
internal sealed class RadioTransmission
{
    public int Id;
    public ActiveEncounter Enc;
    public RadioRequest Request;
    public RadioLine Line;
    public string Key, Speaker, Text, Voice, Source;
    public AceMember Member;
    public Color Colour;
    public bool Enemy;
    public FactionHQ Audience;
    public int Priority;
    public float Time, From, Ends;      // game time; on-air time
}

/// <summary>A conversation being held.</summary>
internal sealed class RadioTalk
{
    public RadioConversation Def;
    public ActiveEncounter Enc;
    public RadioEvent Event;
    public string Key;
    public FactionHQ Audience;
    public int Priority;
    public List<RadioTurn> Turns;
    public Dictionary<string, RadioVoice> Cast;
    public AceMember Actor, Subject;
    public int Next;                    // the turn to come
    public float NextAir;               // on-air time it is due
    public bool Waiting;                // that turn is in the queue
    public bool Response;               // the authored answer to an interruption: it is not answered itself
}

/// <summary>
/// The radio. Gameplay asks for a line about an event (<see cref="Request"/>, or Chatter.Say); the director decides who says it,
/// what, when, and whether at all:
///
///   request -> queue -> (its turn, still true, speaker still there) -> speaker and line chosen -> on the air -> remembered
///
/// - Each side hears its own channel, one line at a time. A more important line goes first and may cut in; what waits too
///   long is dropped, so nothing piles up. Silence is fine.
/// - Losses at about the same time get one call, the most telling one.
/// - Lines are chosen only when they go out, so a line that was never said is not used up.
///
/// Clocks: events, expiry and cooldowns run on game time (they stop with a pause and stretch with slow motion). How long a line
/// is on the air runs on real time that stops with a pause (<see cref="IRadioClock.Air"/>), as speech and reading do.
///
/// Only the machine that decides the encounters runs one; clients are sent the lines (NetSync). It has its own random
/// numbers, so what is said never changes what the aircraft do.
/// </summary>
internal sealed class RadioDirector
{
    internal interface IRadioClock { float Now { get; } float Air { get; } }

    private sealed class GameClock : IRadioClock
    {
        private float _air;
        private int _frame = -1;
        public float Now => Time.time;
        public float Air
        {
            get
            {
                if (_frame == Time.frameCount) return _air;
                _frame = Time.frameCount;
                if (Time.timeScale > 0f) _air += Mathf.Min(Time.unscaledDeltaTime, 0.1f); // a hitch is not air time
                return _air;
            }
        }
    }

    private sealed class Channel
    {
        public FactionHQ Audience;
        public RadioTransmission Last;
        public float Free = -999f;                        // on-air time the last line ends
        public readonly Queue<string> Recent = new();     // the last lines heard here, whoever said them
    }

    internal static readonly RadioDirector Main = new(new GameClock(), Chatter.Send);

    private const int MostWaiting = 14, MostTalks = 2, MostHistory = 40;
    private const float Cut = 1.2f;                       // s: a line with less than this left is let finish

    private readonly IRadioClock _clock;
    private readonly Action<RadioTransmission> _send;
    private readonly List<RadioRequest> _waiting = new();
    private readonly List<RadioTalk> _talks = new();
    private readonly List<Channel> _channels = new();
    private readonly System.Random _rng;
    private int _nextId = 1;
    private float _looked = -1f;

    /// <summary>Isolated (debug window, self-test): no live game state is asked about.</summary>
    internal bool Sandbox;

    internal RadioDirector(IRadioClock clock, Action<RadioTransmission> send, int? seed = null)
    {
        _clock = clock;
        _send = send;
        _rng = seed is { } s ? new System.Random(s) : new System.Random();
    }

    // ---- for the debug window ------------------------------------------------------------------------------

    internal readonly List<RadioTransmission> History = new();
    internal readonly List<string> Notes = new();         // what was dropped, and why
    internal readonly List<string> Choices = new();       // how lines were chosen (only while Tracing)
    internal bool Tracing;
    internal IReadOnlyList<RadioRequest> Waiting => _waiting;
    internal IReadOnlyList<RadioTalk> Talks => _talks;
    internal IEnumerable<(FactionHQ audience, RadioTransmission line, float left)> OnAir => _channels.Where(c => c.Last != null).Select(c => (c.Audience, c.Last, c.Free - _clock.Air));
    internal float Now => _clock.Now;

    private static void Keep(List<string> list, string s, int most) { list.Add(s); if (list.Count > most) list.RemoveAt(0); }

    private void Note(string what, string why)
    {
        Keep(Notes, $"{_clock.Now:0.0}  {what}: {why}", 60);
        if (Plugin.RadioLog?.Value == true) Plugin.Log.LogInfo($"Radio: {what} dropped: {why}.");
    }

    private void Drop(RadioRequest r, string why)
    {
        _waiting.Remove(r);
        Note($"{r.Key} ({r.Who})", why);
        if (r.Talk != null) Interrupt(r.Talk, "a turn was dropped: " + why, r.Talk.Def.OnInterrupted);
    }

    // ---- asking ------------------------------------------------------------------------------------------------

    /// <summary>Asks for a line about an event. Null when it is turned down at once (said too recently, already waiting).</summary>
    internal RadioRequest Request(ActiveEncounter enc, string key, AceMember speaker, float delay, string subjectCallsign = null, bool announce = false,
        bool closes = false, bool beaten = false, AceMember subject = null, Func<bool> stillTrue = null)
    {
        if (enc == null) return null;
        var ev = RadioCatalog.EventOf(key) ?? new RadioEvent { Key = key, Category = RadioCategory.Reaction };
        float now = _clock.Now;
        var state = RadioState.Of(enc, now);
        bool must = announce || closes; // it also tells clients something: always goes out
        if (!must)
        {
            string no = speaker is { Launched: true } ? "drones have no voice"
                : enc.Ended && !ev.Survives ? "the encounter is over"
                : ev.Once && state.Said.Contains(ev.Key) ? "comes once"
                : ev.Cooldown > 0f && state.SaidAt.TryGetValue(ev.Key, out float at) && now - at < ev.Cooldown ? $"said {now - at:0} s ago"
                : _waiting.Any(w => w.Enc == enc && w.Event == ev && w.Talk == null && (w.Speaker == speaker || !ev.Repeatable)) ? "already waiting"
                : null;
            if (no != null) { Note($"{key} ({speaker?.Callsign ?? "anyone"})", no); return null; }
        }
        var r = new RadioRequest
        {
            Id = _nextId++, Key = key, Event = ev, Enc = enc, Speaker = speaker, Subject = subject, SubjectCallsign = subjectCallsign ?? subject?.Callsign,
            // A friendly flight come to fight hostile aces talks on its own side's radio; everyone else is heard by the side they hunt.
            Audience = ev.Key == "allied" || enc.Supporting != null ? enc.EnemyHQ : enc.TargetHQ,
            Priority = RadioCatalog.Priority(ev.Category), At = now + delay, Until = now + delay + ev.Expires,
            Announce = announce, Closes = closes, Beaten = beaten, StillTrue = stillTrue,
        };
        Add(r);
        return r;
    }

    private void Add(RadioRequest r)
    {
        _waiting.Add(r);
        if (_waiting.Count <= MostWaiting) return;
        var least = _waiting.Where(w => !w.Announce && !w.Closes).OrderBy(w => w.Priority).ThenBy(w => w.Id).FirstOrDefault();
        if (least != null) Drop(least, "too much waiting");
    }

    /// <summary>Talk without an event, if nobody has anything better to say. False: not now.</summary>
    internal bool Ambient(ActiveEncounter enc, string key, AceMember speaker = null)
    {
        if (enc == null || enc.Ended || enc.Def?.RadioOptions?.Ambient == false) return false;
        float now = _clock.Now;
        var state = RadioState.Of(enc, now);
        var ch = Of(enc.Supporting != null ? enc.EnemyHQ : enc.TargetHQ);
        if (now < state.QuietUntil || _waiting.Any(w => w.Enc == enc) || _talks.Any(t => t.Enc == enc) || _clock.Air < ch.Free + 5f) return false;
        speaker ??= RadioCast.Choose(enc, state, RadioCatalog.EventOf(key), Chatter.Keys(enc, key), now, _rng);
        return speaker != null && Request(enc, key, speaker, 0f) != null;
    }

    /// <summary>One of them is lost. Waits a moment for others, so that several at once get one call.</summary>
    internal void Casualty(ActiveEncounter enc, AceMember lost)
    {
        if (enc == null || lost == null || lost.Launched) return; // nobody mourns a drone
        float now = _clock.Now;
        var state = RadioState.Of(enc, now);
        _ = state.Strength;
        if (state.Lost.Contains(lost)) return;
        state.Lost.Add(lost);
        state.QuietUntil = now + Mathf.Max(0f, Plugin.RadioQuietAfterLoss?.Value ?? 8f);
        RadioMoods.Loss(enc, state, lost, now);

        foreach (var r in _waiting.Where(w => w.Enc == enc && w.Talk == null && !w.Announce && !w.Closes && !w.Casualty && (w.Speaker == lost && !w.Event.AnyVoice || w.Subject == lost && w.Event.Category != RadioCategory.Casualty)).ToList())
            Drop(r, $"{lost.Callsign} is down");

        bool answered = false;
        foreach (var t in _talks.Where(t => t.Enc == enc).ToList())
        {
            bool part = t.Cast.Values.Any(v => v.Member == lost);
            if (!part && t.Event.Category != RadioCategory.Ambient && !lost.Lead) continue;
            var answer = lost.Lead && t.Def.OnLeadLost != null ? t.Def.OnLeadLost : part ? t.Def.OnSpeakerLost : null;
            answered |= Interrupt(t, $"{lost.Callsign} is down", answer, RadioCategory.Casualty);
        }
        if (enc.Ended) return;
        // The conversation's own answer stands for the ordinary call; a new leader still takes over below.
        if (!answered) state.Unspoken.Add(lost);
        var waiting = _waiting.FirstOrDefault(w => w.Enc == enc && w.Casualty);
        if (waiting != null) waiting.At = Mathf.Min(now + 1f, waiting.Until - 8f);
        else if (!answered)
        {
            var ev = RadioCatalog.Events[lost.Vital ? "vitalDown" : "wingmanDown"];
            Add(new RadioRequest
            {
                Id = _nextId++, Key = ev.Key, Event = ev, Enc = enc, Subject = lost, SubjectCallsign = lost.Callsign, Casualty = true, Priority = RadioCatalog.Priority(ev.Category),
                Audience = enc.Supporting != null ? enc.EnemyHQ : enc.TargetHQ, At = now + 0.8f, Until = now + 0.8f + ev.Expires,
            });
        }
        if (lost.Lead && !lost.Vital && state.Surviving >= 2) Request(enc, "newLead", null, 4.5f, lost.Callsign, subject: lost, stillTrue: () => state.Surviving >= 2);
    }

    /// <summary>What to say about the losses nobody has mentioned, the most telling first. Crossing a mark counts even if it goes unsaid.</summary>
    private static List<string> LossKeys(RadioState state, out AceMember about)
    {
        var lost = state.Unspoken;
        about = lost.FirstOrDefault(m => m.Vital) ?? lost.FirstOrDefault(m => m.Lead) ?? lost.LastOrDefault();
        int left = state.Surviving, of = state.Strength;
        var keys = new List<string>();
        void Mark(string key, bool crossed) { if (crossed && state.Said.Add(key)) keys.Add(key); }
        if (lost.Any(m => m.Vital)) keys.Add("vitalDown");
        Mark("lastMan", left == 1 && of >= 3);
        if (lost.Any(m => m.Lead)) keys.Add("leadDown");
        Mark("lastTwo", left <= 2 && of >= 4);
        if (lost.Count >= 2) keys.Add("severalDown");
        Mark("halfStrength", left * 2 <= of && of >= 4);
        Mark("firstLoss", state.Lost.Count >= 1 && of >= 3);
        if (lost.Count != 1 || !lost[0].Lead) keys.Add("wingmanDown");
        return keys;
    }

    /// <summary>The formation has broken: talk that belonged to the way in stops.</summary>
    internal void CombatStarted(ActiveEncounter enc)
    {
        var state = RadioState.Of(enc, _clock.Now);
        if (state.FightSince < 0f) state.FightSince = _clock.Now;
        foreach (var r in _waiting.Where(w => w.Enc == enc && w.Talk == null && w.Event.Key == "chatterIngress").ToList()) Drop(r, "the fight has started");
        foreach (var t in _talks.Where(t => t.Enc == enc && t.Event.Key == "chatterIngress").ToList())
            Interrupt(t, "the fight has started", t.Def.OnCombatStarted, RadioCategory.Tactics);
    }

    /// <summary>The encounter is over: only what is said about its end still goes out.</summary>
    internal void Ended(ActiveEncounter enc)
    {
        _talks.RemoveAll(t => t.Enc == enc);
        foreach (var r in _waiting.Where(w => w.Enc == enc && !w.Announce && !w.Closes && (w.Talk != null || !w.Event.Survives)).ToList())
        {
            _waiting.Remove(r);
            Note($"{r.Key} ({r.Who})", "the encounter is over");
        }
    }

    internal void Clear()
    {
        _waiting.Clear();
        _talks.Clear();
        _channels.Clear();
        History.Clear();
        Notes.Clear();
        Choices.Clear();
        _looked = -1f;
    }

    // ---- the schedule ------------------------------------------------------------------------------------------

    private Channel Of(FactionHQ audience)
    {
        foreach (var c in _channels) if (c.Audience == audience) return c;
        var n = new Channel { Audience = audience };
        _channels.Add(n);
        return n;
    }

    /// <summary>Call every frame: it looks ten times a second, and only when there is something to do.</summary>
    internal void Tick()
    {
        float air = _clock.Air; // (keeps the clock going)
        if (_waiting.Count == 0 && _talks.Count == 0 || air == _looked || air - _looked < 0.1f && air > _looked) return;
        _looked = air;
        float now = _clock.Now;

        for (int i = _talks.Count - 1; i >= 0; i--) Advance(_talks[i], now, air);

        for (int i = _waiting.Count - 1; i >= 0; i--)
        {
            if (i >= _waiting.Count) continue; // (a dropped turn can take others with it)
            var r = _waiting[i];
            string no = Invalid(r, now);
            if (no != null) Drop(r, no);
        }

        foreach (var ch in _channels) ch.Free = Mathf.Min(ch.Free, air + 30f);
        if (_waiting.Count == 0) return;
        foreach (var audience in _waiting.Select(w => w.Audience).Distinct().ToList())
        {
            var ch = Of(audience);
            foreach (var r in _waiting.Where(w => w.Audience == audience && now >= w.At).OrderByDescending(w => w.Priority).ThenBy(w => w.Id).ToList())
            {
                if (!_waiting.Contains(r) || !Room(ch, r, now, air)) continue;
                _waiting.Remove(r);
                if (Transmit(ch, r, now, air)) break;
            }
        }
    }

    private bool Room(Channel ch, RadioRequest r, float now, float air)
    {
        if (air < ch.Free)
        {
            // On the air: a much more important line cuts in, unless this one is nearly done or itself important.
            if (ch.Last == null || ch.Last.Priority >= RadioCatalog.Priority(RadioCategory.Encounter) || r.Priority < ch.Last.Priority + 20 || ch.Free - air < Cut) return false;
            Note($"{ch.Last.Key} ({ch.Last.Speaker})", $"cut off by {r.Key}");
        }
        else if (r.Talk == null)
        {
            float gap = Mathf.Max(0f, Plugin.RadioSpacing?.Value ?? 1.5f);
            if (r.Priority >= RadioCatalog.Priority(RadioCategory.Encounter)) gap = Mathf.Min(gap, 0.3f);
            else if (r.Priority >= RadioCatalog.Priority(RadioCategory.Reaction)) gap *= 0.5f;
            if (air < ch.Free + gap) return false;
        }
        if (r.Talk != null || r.Announce || r.Closes || r.Casualty) return true;
        var state = RadioState.Of(r.Enc, now);
        if (now < state.QuietUntil && r.Priority <= RadioCatalog.Priority(RadioCategory.Character)) return false;
        // The same voice does not go on and on: short calls leave a gap.
        return r.Speaker == null || r.Priority > RadioCatalog.Priority(RadioCategory.Reaction) || r.Event.Leaving || now - state.Persona(r.Speaker).LastSpoke >= Mathf.Max(0f, Plugin.RadioSpeakerCooldown?.Value ?? 6f);
    }

    /// <summary>Why a waiting line can no longer be said; null when it can.</summary>
    private string Invalid(RadioRequest r, float now)
    {
        if (r.Announce || r.Closes) return null;
        if (now > r.Until) return "waited too long";
        if (r.Enc.Ended && !r.Event.Survives) return "the encounter is over";
        if (r.Casualty)
        {
            if (RadioCast.CurrentLead(r.Enc, r.Event.Survives) == null) return "nobody left to say it";
            return null;
        }
        if (r.Talk != null) return r.Speaker != null && !RadioCast.InFight(r.Enc, r.Speaker) ? $"{r.Speaker.Callsign} is out of it" : null;
        if (r.Event.Controller) return null;
        if (r.Speaker != null && !RadioCast.CanSpeak(r.Enc, r.Speaker, r.Event.Leaving))
        {
            if (!r.Event.AnyVoice) return $"{r.Speaker.Callsign} is out of it";
            r.Speaker = null; // someone else can
        }
        if (r.StillTrue != null && !r.StillTrue()) return "no longer true";
        return null;
    }

    // ---- choosing ------------------------------------------------------------------------------------------------

    /// <summary>Whether the mod's own lines may stand in for a pilot's.</summary>
    private static bool Generic(ActiveEncounter enc, RadioPersona p) => enc.Def?.RadioOptions?.Fallback ?? p is not { Profile: { Machine: true } };

    /// <summary>
    /// A squadron that has written most of its radio itself keeps its voice: the mod's lines still fill the keys there have always been
    /// lines for, but the newer events and the personality lines stay out unless its file asks for them.
    /// </summary>
    private static bool KeepsItsVoice(ActiveEncounter enc) =>
        enc.Def is { Handmade: true, Lines: { Count: >= 12 } } d && d.RadioOptions?.Fallback != true;

    private bool Transmit(Channel ch, RadioRequest r, float now, float air)
    {
        var enc = r.Enc;
        var state = RadioState.Of(enc, now);
        if (r.Turn != null) { Say(ch, r, r.Turn.Line, RadioContext.For(enc, r.Event, r.Key, r.Speaker, r.Subject, r.SubjectCallsign, now), now, air); return true; }

        List<string> bases;
        bool leaving = r.Event.Leaving;
        if (r.Casualty)
        {
            bases = LossKeys(state, out var about);
            if (about == null || bases.Count == 0) return false;
            r.Subject = about;
            r.SubjectCallsign = about.Callsign;
            leaving = about.Vital;
        }
        else if (r.Event.Key == "chatterIngress" || r.Event.Key == "chatterFight") bases = new List<string> { r.Key, "chatter" };
        else bases = new List<string> { r.Key };

        var keys = bases.Select(b => Chatter.Keys(enc, b)).ToList();
        if (r.Closes && r.Speaker != null && !RadioCast.CanSpeak(enc, r.Speaker, true)) r.Speaker = null;
        if (r.Speaker == null && !r.Event.Controller)
        {
            r.Speaker = RadioCast.Choose(enc, state, r.Event, keys.SelectMany(k => k), now, _rng, leaving, r.Casualty ? null : r.Subject);
            if (r.Speaker == null && !r.Closes) { Note(r.Key, "nobody to say it"); return false; }
        }
        var c = RadioContext.For(enc, r.Event, r.Key, r.Speaker, r.Subject, r.SubjectCallsign, now);
        var trace = Tracing || Plugin.RadioLog?.Value == true ? new List<string>() : null;

        // A conversation, where there is one for this and enough of them to hold it.
        if (!r.Announce && !r.Closes && TryTalk(ch, r, c, keys, now, air, trace)) { Traced(trace); return true; }

        var line = Pick(c, ch, keys, now, trace);
        if (line == null && r.Closes)
        {
            // The end is always told, by AWACS if they have nothing to say: clients close their copy on it.
            r.Event = RadioCatalog.Events["withdrawCalled"];
            r.Speaker = null;
            line = Pick(RadioContext.For(enc, r.Event, "withdrawCalled", null, null, null, now), ch, new List<List<string>> { new() { "withdrawCalled" } }, now, trace);
        }
        // An announcement goes out whatever the squadron allows: clients learn of the encounter from it.
        if (line == null && r.Announce) line = keys.SelectMany(k => k).Select(k => RadioLibrary.Generic(k, enc.Side, _rng)?.FirstOrDefault()).FirstOrDefault(l => l != null);
        Traced(trace);
        if (line == null) { Note($"{r.Key} ({r.Who})", "nothing left to say about it"); return false; }
        if (r.Casualty)
        {
            r.Key = line.Key;
            // (In a "leadDown" line {callsign} has always been the speaker.)
            if (RadioCatalog.EventOf(line.Key)?.Key == "leadDown") r.SubjectCallsign = null;
            state.Unspoken.Clear();
        }
        Say(ch, r, line, c, now, air);
        return true;
    }

    private void Traced(List<string> trace)
    {
        if (trace == null || trace.Count == 0) return;
        string all = string.Join("\n", trace);
        Keep(Choices, all, 25);
        if (Plugin.RadioLog?.Value == true) Plugin.Log.LogInfo("Radio choice:\n" + all);
    }

    /// <summary>
    /// For each key, the most specific first (say introGrudge, intro): the pilot's own lines, the squadron's, then the mod's (for the pilot's
    /// personality, or for anyone). A squadron's general lines do not win over the mod's lines for a special situation, unless it has turned
    /// those off. With several things to choose from (a loss), what the squadron has written itself wins over all of the mod's.
    /// </summary>
    private RadioLine Pick(RadioContext c, Channel ch, List<List<string>> bases, float now, List<string> trace)
    {
        var def = c.Enc.Def;
        bool controller = c.Event.Controller;
        bool generic = controller || Generic(c.Enc, c.Persona);
        bool own_ = !controller && KeepsItsVoice(c.Enc);
        bool written = c.Speaker?.Def?.Personality != null || def?.Personality != null; // asked for in the file
        bool personal = !controller && c.Persona != null && (def?.RadioOptions?.PersonalityLines ?? (!own_ || written)) && (generic || c.Persona.Profile.Machine);
        trace?.Add($"Event: {string.Join(" / ", bases.Select(b => b[b.Count - 1]))}   Speaker: {c.Speaker?.Callsign ?? "controller"}   Alive: {c.Alive}/{c.Strength}   Meetings: {c.Enc.PriorMeetings}   Grudge: {!string.IsNullOrEmpty(c.Enc.PriorFallen)}" +
                   (c.Persona != null ? $"   {c.Persona.Profile.Name}, confidence {c.Mood(m => m.Confidence, 0f):0.00}, stress {c.Mood(m => m.Stress, 0f):0.00}, anger {c.Mood(m => m.Anger, 0f):0.00}" : ""));

        bool resting = false; // there is something of their own for this, only not again so soon: better silence than a stranger's words
        RadioLine Own(string key)
        {
            RadioLine first = null;
            if (!controller && c.Speaker?.Def?.Lines != null && c.Speaker.Def.Lines.TryGetValue(key, out var mine) && mine.Count > 0) first = Draw(mine, c, ch, now, trace, ref resting);
            if (first != null && !c.State.Used.ContainsKey(first)) return first;
            var second = def?.Lines != null && def.Lines.TryGetValue(key, out var ours) && ours.Count > 0 ? Draw(ours, c, ch, now, trace, ref resting) : null;
            // A pilot with a line or two of their own does not repeat them while the squadron has others.
            return first == null || second != null && (!c.State.Used.ContainsKey(second) || _rng.NextDouble() < 0.5) ? second : first;
        }
        RadioLine Ours(string key)
        {
            bool no = false;
            RadioLine said = null;
            if (personal && RadioLibrary.For(c.Persona.Profile.Name, key) is { } p && (!generic || _rng.NextDouble() < 0.6 || !RadioLibrary.Has(key, c.Enc.Side)))
                if (Draw(p, c, ch, now, trace, ref no) is { } line)
                {
                    if (!c.State.Used.ContainsKey(line)) return line;
                    said = line; // a personality has a line or two for each thing: something new goes before those again
                }
            if (own_ && RadioCatalog.EventOf(key) is { } ev && !RandomNames.DefaultLines.ContainsKey(ev.Key)) return said;
            var any = generic && RadioLibrary.Generic(key, c.Enc.Side, _rng) is { } g ? Draw(g, c, ch, now, trace, ref no) : null;
            return said == null || any != null && !c.State.Used.ContainsKey(any) ? any : said;
        }

        bool several = bases.Count > 1;
        foreach (var keys in bases)
            foreach (var key in keys)
            {
                if (Own(key) is { } own) return own;
                if (resting && !several) return null;
                if (!several && Ours(key) is { } ours) return ours;
            }
        if (resting) return null;
        if (several)
            foreach (var keys in bases)
                foreach (var key in keys)
                    if (Ours(key) is { } ours) return ours;
        return null;
    }

    private RadioLine Draw(List<RadioLine> pool, RadioContext c, Channel ch, float now, List<string> trace, ref bool resting)
    {
        bool ambient = c.Event.Category is RadioCategory.Ambient or RadioCategory.Incidental;
        c.State.LastFor.TryGetValue(c.Event.Key, out var last);
        float Weight(RadioLine l)
        {
            if (l.Conditions != null)
                foreach (var t in l.Conditions)
                    if (!t.Holds(c)) { trace?.Add($"  Rejected: {l.Label}   ({l.From})   {t.Why(c)}"); return -1f; }
            if (ambient && c.Alive == 1 && c.Strength > 1 && (l.Conditions?.Count ?? 0) == 0) { trace?.Add($"  Rejected: {l.Label}   small talk, and nobody left to hear it"); return -1f; }
            float w = l.Weight * (1f + (l.Conditions?.Count ?? 0) * 0.5f); // what fits exactly goes before what always fits
            if (c.State.Used.TryGetValue(l, out float at))
            {
                float rest = l.Cooldown ?? (ambient ? float.MaxValue : c.Event.Repeatable || c.Event.Category <= RadioCategory.Encounter ? 0f : 20f);
                if (now - at < rest) { trace?.Add($"  Rejected: {l.Label}   said {now - at:0} s ago"); return 0f; }
                w *= 0.12f;
                if (l == last) w *= 0.1f;
            }
            else if (ch.Recent.Contains(l.Text)) w *= 0.15f; // another squadron said the same not long ago
            return w;
        }
        var weights = pool.ToDictionary(l => l, Weight);
        var pick = RadioCast.Weighted(pool, l => weights[l], _rng);
        if (pick != null) trace?.Add($"Selected: {pick.Label}\n  Source: {(pick.Owner != null ? pick.Owner + ", " : "")}{pick.From}, {pick.Key}\n  Weight: {weights[pick]:0.0#}");
        else if (weights.Values.Any(w => w == 0f)) resting = true;
        return pick;
    }

    private void Say(Channel ch, RadioRequest r, RadioLine line, RadioContext c, float now, float air)
    {
        var enc = r.Enc;
        var state = c.State;
        string text = Chatter.Fill(line.Text, enc, r.Speaker, r.SubjectCallsign);
        var tx = new RadioTransmission
        {
            Id = r.Id, Enc = enc, Request = r, Line = line, Key = r.Key, Text = text, Member = r.Speaker, Audience = r.Audience, Priority = r.Priority, Time = now, From = air,
            Voice = line.Ref, Source = (line.Owner != null ? line.Owner + ", " : "") + line.From, Speaker = r.Controller ?? r.Speaker?.Callsign ?? enc.SquadronName,
            Colour = Chatter.ColourOf(enc),
        };
        bool controlled = r.Controller != null;
        // "AWACS: text", "Command: text": a controller's line, not a pilot's.
        int colon = text.IndexOf(": ", StringComparison.Ordinal);
        if (r.Turn == null && colon > 0 && colon <= 24 && (r.Event.Controller || text.StartsWith("AWACS", StringComparison.OrdinalIgnoreCase)))
        {
            tx.Speaker = text.Substring(0, colon);
            tx.Text = text.Substring(colon + 2);
            controlled = true;
        }
        if (controlled) { tx.Colour = Chatter.AwacsColour; tx.Member = null; }
        tx.Enemy = !controlled && enc.Supporting == null; // red chevrons for the other side's aces only

        float voice = Sandbox ? 0f : VoiceLines.Duration(enc.NetId, tx.Voice, tx.Speaker, tx.Text);
        tx.Ends = air + (voice > 0f ? voice + 0.2f : ReadingTime(tx.Text));
        ch.Last = tx;
        ch.Free = tx.Ends;
        ch.Recent.Enqueue(line.Text);
        while (ch.Recent.Count > 32) ch.Recent.Dequeue();

        // Remembered now that it is said, not when it was asked for.
        state.Used[line] = now;
        var ev = r.Casualty ? RadioCatalog.EventOf(line.Key) ?? r.Event : r.Event;
        state.LastFor[r.Event.Key] = line;
        if (r.Talk == null || r.Talk.Next <= 1 && !r.Talk.Response)
        {
            state.SaidAt[ev.Key] = now;
            if (ev.Once) state.Said.Add(ev.Key);
        }
        if (ev.Category is RadioCategory.Tactics or RadioCategory.Reaction or RadioCategory.Casualty) state.CombatAt = now;
        if (r.Speaker != null)
        {
            state.LastSpeaker = r.Speaker;
            c.Persona.LastSpoke = now;
            c.Persona.Spoken++;
        }
        History.Add(tx);
        if (History.Count > MostHistory) History.RemoveAt(0);
        if (r.Talk != null) { r.Talk.Waiting = false; r.Talk.NextAir = tx.Ends + (r.Talk.Next < r.Talk.Turns.Count ? r.Talk.Turns[r.Talk.Next].Delay : 0f); }
        _send(tx);
    }

    /// <summary>How long a line without a recording holds the radio: long enough to read.</summary>
    internal static float ReadingTime(string text) => Mathf.Clamp(1.1f + (text?.Length ?? 0) * 0.055f, 1.8f, 7f);

    // ---- conversations -------------------------------------------------------------------------------------------

    private bool TryTalk(Channel ch, RadioRequest r, RadioContext c, List<List<string>> bases, float now, float air, List<string> trace)
    {
        if (Plugin.RadioConversations?.Value == false || _talks.Any(t => t.Enc == r.Enc) || _talks.Count(t => t.Audience == r.Audience) >= MostTalks) return false;
        var def = r.Enc.Def;
        var fits = new List<(RadioConversation talk, Dictionary<string, RadioVoice> cast)>();
        void Look(Dictionary<string, List<RadioConversation>> from, string key)
        {
            if (from == null || !from.TryGetValue(key, out var list)) return;
            foreach (var t in list)
            {
                if (t.OncePerEncounter && c.State.Talks.Contains(t.Id)) { trace?.Add($"  Rejected: {t.Id}   already held"); continue; }
                var no = t.Conditions?.FirstOrDefault(x => !x.Holds(c));
                if (no != null) { trace?.Add($"  Rejected: {t.Id}   {no.Why(c)}"); continue; }
                var cast = RadioCast.Assign(t, r.Enc, r.Speaker, r.Subject, _rng);
                if (cast == null) { trace?.Add($"  Rejected: {t.Id}   a role cannot be filled"); continue; }
                fits.Add((t, cast));
            }
        }
        bool own = false;
        foreach (var keys in bases)
        {
            foreach (var key in keys) { Look(def?.Talks, key); own |= def?.Talks != null && def.Talks.ContainsKey(key); }
            if (fits.Count > 0) break; // the most telling of several losses first
        }
        bool theirs = fits.Count > 0;
        bool ours = Generic(r.Enc, c.Persona) && (def?.RadioOptions?.Conversations ?? !own);
        // The mod's own small talk is only for squadrons without words of their own for the moment.
        if (ours && fits.Count == 0 && !bases.SelectMany(b => b).Any(k => def?.Lines != null && def.Lines.ContainsKey(k)))
            foreach (var key in bases.SelectMany(b => b)) Look(RadioLibrary.Talks, key);
        if (fits.Count == 0) return false;
        // One written for an event is held whenever it fits; small talk only now and then, where there is a line to say instead.
        if (!(theirs && r.Event.Category != RadioCategory.Ambient) && _rng.NextDouble() >= Mathf.Clamp01(Plugin.RadioConversationChance?.Value ?? 0.4f) &&
            bases.SelectMany(b => b).Any(k => c.Speaker?.Def?.Lines?.ContainsKey(k) == true || def?.Lines?.ContainsKey(k) == true || Generic(r.Enc, c.Persona) && RadioLibrary.Has(k, r.Enc.Side))) return false;

        var pick = RadioCast.Weighted(fits.Select(f => f.talk).ToList(), t => t.Weight * (1f + (t.Conditions?.Count ?? 0) * 0.5f), _rng);
        if (pick == null) return false;
        trace?.Add($"Selected: conversation {pick.Id}\n  Source: {pick.From}, {pick.Key}\n  Weight: {pick.Weight:0.0#}");
        if (r.Casualty)
        {
            r.Key = pick.Key;
            c.State.Unspoken.Clear();
        }
        Hold(ch, r, pick, fits.First(f => f.talk == pick).cast, c, now, air);
        return true;
    }

    private void Hold(Channel ch, RadioRequest r, RadioConversation def, Dictionary<string, RadioVoice> cast, RadioContext c, float now, float air)
    {
        var talk = new RadioTalk { Def = def, Enc = r.Enc, Event = r.Event, Key = r.Key, Audience = r.Audience, Priority = r.Priority, Turns = def.Turns, Cast = cast, Actor = r.Speaker, Subject = r.Subject, Next = 1 };
        c.State.Talks.Add(def.Id);
        _talks.Add(talk);
        var first = cast[def.Turns[0].Speaker];
        r.Talk = talk;
        r.Turn = def.Turns[0];
        r.Speaker = first.Member;
        r.Controller = first.Controller;
        Say(ch, r, r.Turn.Line, RadioContext.For(r.Enc, r.Event, r.Key, r.Speaker, r.Subject, r.SubjectCallsign, now), now, air);
    }

    /// <summary>Starts a conversation now, whatever the odds (debug window, tests).</summary>
    internal bool StartTalk(ActiveEncounter enc, RadioConversation def, AceMember actor = null, AceMember subject = null)
    {
        float now = _clock.Now;
        var ev = RadioCatalog.EventOf(def.Key) ?? RadioCatalog.Events["chatter"];
        var cast = RadioCast.Assign(def, enc, actor ?? RadioCast.CurrentLead(enc), subject, _rng);
        if (cast == null) { Note(def.Id, "a role cannot be filled"); return false; }
        var r = new RadioRequest { Id = _nextId++, Key = def.Key, Event = ev, Enc = enc, Speaker = actor, Subject = subject, Audience = enc.Supporting != null ? enc.EnemyHQ : enc.TargetHQ, Priority = RadioCatalog.Priority(ev.Category), At = now, Until = now + 5f };
        Hold(Of(r.Audience), r, def, cast, RadioContext.For(enc, ev, def.Key, actor, subject, null, now), now, _clock.Air);
        return true;
    }

    private void Advance(RadioTalk t, float now, float air)
    {
        if (t.Enc.Ended) { _talks.Remove(t); return; }
        if (t.Waiting || air < t.NextAir) return;
        while (t.Next < t.Turns.Count)
        {
            var turn = t.Turns[t.Next++];
            if (!t.Cast.TryGetValue(turn.Speaker, out var v))
            {
                // Someone the conversation had not heard from yet (an answer to an interruption).
                v = RadioCast.Resolve(t.Def.Roles.TryGetValue(turn.Speaker, out var s) ? s : turn.Speaker, t.Enc, t.Actor, t.Subject, t.Cast.Values, _rng);
                if (v != null) t.Cast[turn.Speaker] = v;
            }
            bool there = v != null && (v.Member == null || RadioCast.InFight(t.Enc, v.Member));
            if (!there)
            {
                if (t.Response) continue; // answers go on without them
                Interrupt(t, $"{turn.Speaker} is out of it", t.Def.OnSpeakerLost);
                return;
            }
            var c = RadioContext.For(t.Enc, t.Event, t.Key, v.Member, t.Subject, null, now);
            if (turn.Line.Conditions != null && turn.Line.Conditions.Any(x => !x.Holds(c))) continue;
            t.Waiting = true;
            _waiting.Add(new RadioRequest
            {
                Id = _nextId++, Key = t.Key, Event = t.Event, Enc = t.Enc, Speaker = v.Member, Controller = v.Controller, Subject = t.Subject, SubjectCallsign = t.Subject?.Callsign, Audience = t.Audience,
                Priority = t.Priority, At = now, Until = now + 6f, Talk = t, Turn = turn,
            });
            return;
        }
        _talks.Remove(t);
    }

    /// <summary>Breaks a conversation off. True when the authors wrote an answer for it and somebody is there to give it.</summary>
    private bool Interrupt(RadioTalk t, string why, List<RadioTurn> answer, RadioCategory category = RadioCategory.Character)
    {
        if (!_talks.Remove(t)) return false;
        _waiting.RemoveAll(w => w.Talk == t);
        Note($"conversation {t.Def.Id}", why);
        if (t.Response || answer == null || answer.Count == 0 || t.Enc.Ended) return false;
        var next = new RadioTalk
        {
            Def = t.Def, Enc = t.Enc, Event = t.Event, Key = t.Key, Audience = t.Audience, Priority = Mathf.Max(t.Priority, RadioCatalog.Priority(category)), Turns = answer,
            Cast = new Dictionary<string, RadioVoice>(t.Cast, StringComparer.OrdinalIgnoreCase), Actor = t.Actor, Subject = t.Subject, Response = true, NextAir = _clock.Air + 0.6f + answer[0].Delay,
        };
        // Somebody of those who answer must still be there.
        bool anyone = answer.Any(a => next.Cast.TryGetValue(a.Speaker, out var v) ? v.Member == null || RadioCast.InFight(t.Enc, v.Member)
            : RadioCast.Resolve(t.Def.Roles.TryGetValue(a.Speaker, out var s) ? s : a.Speaker, t.Enc, t.Actor, t.Subject, next.Cast.Values, _rng) != null);
        if (!anyone) return false;
        _talks.Add(next);
        return true;
    }
}

/// <summary>What events do to the pilots' moods. Nothing here is looked at by the flying.</summary>
internal static class RadioMoods
{
    internal static void Loss(ActiveEncounter enc, RadioState state, AceMember lost, float now)
    {
        float t = state.InFight(now);
        bool alone = state.Surviving == 1;
        foreach (var m in enc.Members)
        {
            if (m == lost || !RadioCast.InFight(enc, m)) continue;
            var p = state.Persona(m);
            float hurt = 0.4f + p.Sensitivity;
            p.Shift(now, t, confidence: -0.12f * hurt, stress: (lost.Lead ? 0.28f : 0.2f) * hurt + (alone ? 0.25f : 0f), anger: 0.2f + p.Empathy * 0.15f, cohesion: lost.Lead ? -0.35f : -0.12f, respect: 0.12f);
        }
    }

    /// <summary>An event with one of them in it: a missile dodged, a kill, a hit, a shot that missed.</summary>
    internal static void Did(ActiveEncounter enc, AceMember who, string what, float now)
    {
        if (enc == null) return;
        var state = RadioState.Of(enc, now);
        float t = state.InFight(now);
        var p = who != null ? state.Persona(who) : null;
        switch (what)
        {
            case "evade":
                state.Evaded++;
                if (p != null) { p.Evaded++; p.Shift(now, t, confidence: 0.06f, stress: 0.09f, respect: 0.02f); }
                break;
            case "splash" or "aceKill":
                state.Kills++;
                state.Missed = 0;
                if (p != null) { p.Kills++; p.Shift(now, t, confidence: 0.15f, stress: -0.1f, anger: -0.1f); }
                break;
            case "memberDamaged": p?.Shift(now, t, confidence: -0.1f, stress: 0.25f, anger: 0.1f, respect: 0.05f); break;
            case "memberSaved": p?.Shift(now, t, stress: -0.1f, cohesion: 0.12f); break;
            case "playerDamaged":
                state.TargetHit = true;
                state.Missed = 0;
                foreach (var m in enc.Members) if (RadioCast.InFight(enc, m)) state.Persona(m).Shift(now, t, confidence: 0.06f);
                break;
            case "missed":
                state.Missed++;
                p?.Shift(now, t, confidence: -0.05f, stress: 0.03f, respect: 0.06f);
                break;
        }
    }
}
