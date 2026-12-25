using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>Someone who can say a line: one of the aces, or a controller who is only a name.</summary>
internal sealed class RadioVoice
{
    public AceMember Member;
    public string Controller;
}

/// <summary>What a line is chosen by: who speaks, about whom, and how the fight stands. Made when a line is about to go out.</summary>
internal sealed class RadioContext
{
    public ActiveEncounter Enc;
    public RadioState State;
    public RadioEvent Event;
    public string Key;
    public AceMember Speaker, Subject;
    public string SubjectCallsign;
    public float Now;
    public RadioPersona Persona;
    public int Alive, Strength;

    private bool _looked;
    private Aircraft _target;
    public Aircraft Target
    {
        get
        {
            if (!_looked && !Enc.Sandbox) _target = Encounters.TargetAircraft(Enc);
            _looked = true;
            return _target;
        }
    }
    public ActiveEncounter Rival => Enc.Sandbox ? Enc.Supporting : Encounters.RivalOf(Enc);
    public float Mood(Func<RadioMood, float> part, float otherwise) => Persona == null ? otherwise : part(Persona.Mood(Now, State.InFight(Now)));

    internal static RadioContext For(ActiveEncounter enc, RadioEvent ev, string key, AceMember speaker, AceMember subject, string subjectCallsign, float now)
    {
        var state = RadioState.Of(enc, now);
        return new RadioContext
        {
            Enc = enc, State = state, Event = ev, Key = key, Speaker = speaker, Subject = subject, SubjectCallsign = subjectCallsign, Now = now,
            Persona = speaker != null ? state.Persona(speaker) : null, Alive = enc.Members.Count(m => RadioCast.InFight(enc, m)), Strength = state.Strength,
        };
    }
}

/// <summary>What the radio remembers about one encounter. It hangs on the encounter and goes with it.</summary>
internal sealed class RadioState
{
    public ActiveEncounter Enc;
    public float Started, FightSince = -1f;
    public int Evaded, Kills, Missed;
    public bool TargetHit;
    public float QuietUntil = -1f;      // after a loss: no small talk
    public float NextTaunt = -1f;
    public float CombatAt = -999f;      // last time something about the fighting was said
    public readonly List<AceMember> Lost = new();       // shot down, in order
    public readonly List<AceMember> Unspoken = new();   // of those, the ones nobody has mentioned
    public readonly HashSet<string> Said = new();       // events that come once
    public readonly Dictionary<string, float> SaidAt = new();
    public readonly Dictionary<string, RadioLine> LastFor = new();
    public readonly Dictionary<RadioLine, float> Used = new();
    public readonly HashSet<string> Talks = new();      // conversations held
    public AceMember LastSpeaker;
    public RadioEvents.Watch Watch;     // what RadioEvents saw last
    private readonly Dictionary<AceMember, RadioPersona> _personas = new();
    private int _strength;

    /// <summary>How many it launched with (drones dropped later do not count).</summary>
    public int Strength => _strength = Mathf.Max(_strength, Enc.Members.Count(m => !m.Launched));
    public int Surviving => Mathf.Max(0, Strength - Lost.Count);
    public float InFight(float now) => FightSince < 0f ? 0f : now - FightSince;
    public RadioPersona Persona(AceMember m) => _personas.TryGetValue(m, out var p) ? p : _personas[m] = RadioPersonalities.Of(Enc, m);

    internal static RadioState Of(ActiveEncounter enc, float now) => enc.Radio ??= new RadioState { Enc = enc, Started = now };

    /// <summary>Forgets what was said (the debug window's button); who is lost stays.</summary>
    internal void Forget() { Said.Clear(); SaidAt.Clear(); LastFor.Clear(); Used.Clear(); Talks.Clear(); LastSpeaker = null; NextTaunt = QuietUntil = CombatAt = -999f; }
}

/// <summary>Who can speak, who leads, and who a conversation's roles go to.</summary>
internal static class RadioCast
{
    private static bool Flies(ActiveEncounter enc, AceMember m) => m != null && (enc.Sandbox ? m.Alive : m.Aircraft != null && !m.Aircraft.disabled);

    /// <summary>Still in the fight: flying, and not on the way home.</summary>
    internal static bool InFight(ActiveEncounter enc, AceMember m) =>
        m is { Alive: true, Launched: false } && Flies(enc, m) && (enc.Sandbox || !Encounters.IsEgressing(m.Aircraft));

    /// <summary>Able to talk at all, on the way home included.</summary>
    internal static bool CanSpeak(ActiveEncounter enc, AceMember m, bool leaving) => leaving ? m is { Launched: false } && Flies(enc, m) : InFight(enc, m);

    /// <summary>The leader, or the next pilot on the list still in the fight.</summary>
    internal static AceMember CurrentLead(ActiveEncounter enc, bool leaving = false)
    {
        AceMember next = null;
        foreach (var m in enc.Members)
        {
            if (!CanSpeak(enc, m, leaving)) continue;
            if (m.Lead) return m;
            next ??= m;
        }
        return next;
    }

    /// <summary>Whether the pilot got out; false while that is not known.</summary>
    internal static bool Ejected(AceMember m)
    {
        if (m == null) return false;
        try { return m.Aircraft?.pilots is { Length: > 0 } p && p[0] != null && p[0].ejected; }
        catch { return false; }
    }

    internal static IEnumerable<string> RolesOf(ActiveEncounter enc, AceMember m)
    {
        if (m == null) yield break;
        yield return m == CurrentLead(enc) ? "lead" : "wingman";
        yield return m.Role.ToString();
    }

    /// <summary>
    /// Someone to say it, by how much they talk, who spoke last, and the event: leaders give the orders, those who care take a loss the hardest,
    /// and whoever has words of their own for it goes first.
    /// </summary>
    internal static AceMember Choose(ActiveEncounter enc, RadioState state, RadioEvent ev, IEnumerable<string> keys, float now, System.Random rng, bool leaving = false, AceMember not = null)
    {
        var lead = CurrentLead(enc, leaving);
        if (ev.Key is "newLead" or "intro" or "break" or "duel" or "withdraw") return lead;
        var able = enc.Members.Where(m => m != not && CanSpeak(enc, m, leaving)).ToList();
        if (able.Count == 0) return not != null && CanSpeak(enc, not, leaving) ? not : null;
        var own = keys.ToList();
        return Weighted(able, m =>
        {
            var p = state.Persona(m);
            float w = 0.15f + p.Verbosity;
            if (m == lead) w *= ev.Category == RadioCategory.Ambient ? Mathf.Max(1f, (able.Count - 1) * 0.67f) : 1.5f;
            if (ev.Category == RadioCategory.Casualty) w *= 0.4f + p.Empathy + p.Sensitivity * 0.5f;
            if (own.Any(k => m.Def?.Lines != null && m.Def.Lines.TryGetValue(k, out var l) && l.Count > 0)) w *= ev.Category == RadioCategory.Casualty ? 6f : 1.5f;
            if (m == state.LastSpeaker && able.Count > 1) w *= 0.25f;
            else if (now - p.LastSpoke < 20f) w *= 0.6f;
            return w;
        }, rng);
    }

    internal static T Weighted<T>(IList<T> list, Func<T, float> weight, System.Random rng) where T : class
    {
        float sum = 0f;
        var w = new float[list.Count];
        for (int i = 0; i < list.Count; i++) sum += w[i] = Mathf.Max(0f, weight(list[i]));
        if (sum <= 0f) return null;
        float at = (float)rng.NextDouble() * sum;
        for (int i = 0; i < list.Count; i++) { if (w[i] <= 0f) continue; at -= w[i]; if (at <= 0f) return list[i]; }
        for (int i = list.Count - 1; i >= 0; i--) if (w[i] > 0f) return list[i];
        return null;
    }

    // ---- roles -------------------------------------------------------------------------------------------

    private static bool Is(string s, string name) => string.Equals(s, name, StringComparison.OrdinalIgnoreCase);
    private static bool IsController(string s) => Is(s, "AWACS") || s.EndsWith("Command", StringComparison.OrdinalIgnoreCase) || s.EndsWith("Control", StringComparison.OrdinalIgnoreCase);
    private static bool Open(string s) => Is(s, "wingman") || Is(s, "otherWingman") || Is(s, "anyone");
    private static int Member(string s) => s.StartsWith("member:", StringComparison.OrdinalIgnoreCase) && int.TryParse(s.Substring(7), out int n) ? n : 0;

    internal static bool KnownSelector(string s, SquadronDef def) =>
        !string.IsNullOrWhiteSpace(s) && (Open(s) || Is(s, "lead") || Is(s, "currentLead") || Is(s, "originalLead") || Is(s, "eventActor") || Is(s, "eventTarget") || Member(s) > 0 || IsController(s) ||
        def?.Members != null && def.Members.Any(m => Is(m?.Callsign, s)));

    /// <summary>Gives every role of a conversation its speaker, for good; null when one cannot be filled.</summary>
    internal static Dictionary<string, RadioVoice> Assign(RadioConversation talk, ActiveEncounter enc, AceMember actor, AceMember subject, System.Random rng)
    {
        var cast = new Dictionary<string, RadioVoice>(StringComparer.OrdinalIgnoreCase);
        var roles = talk.Turns.Select(t => t.Speaker).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string Selector(string role) => talk.Roles.TryGetValue(role, out var s) ? s : role;
        // Named ones first, so that "wingman" does not take the pilot another role asks for.
        foreach (var role in roles.OrderBy(r => Open(Selector(r)) ? 1 : 0))
        {
            var v = Resolve(Selector(role), enc, actor, subject, cast.Values, rng);
            if (v == null) return null;
            cast[role] = v;
        }
        return cast;
    }

    internal static RadioVoice Resolve(string selector, ActiveEncounter enc, AceMember actor, AceMember subject, IEnumerable<RadioVoice> taken, System.Random rng)
    {
        if (IsController(selector)) return new RadioVoice { Controller = selector };
        var lead = CurrentLead(enc);
        AceMember m = null;
        if (Open(selector))
        {
            var busy = new HashSet<AceMember>(taken.Select(t => t.Member).Where(x => x != null));
            var free = enc.Members.Where(x => InFight(enc, x) && !busy.Contains(x) && (Is(selector, "anyone") || x != lead)).ToList();
            m = free.Count > 0 ? free[rng.Next(free.Count)] : null;
        }
        else if (Is(selector, "lead") || Is(selector, "currentLead")) m = lead;
        else if (Is(selector, "originalLead")) m = enc.Members.FirstOrDefault(x => x.Lead);
        else if (Is(selector, "eventActor")) m = actor;
        else if (Is(selector, "eventTarget")) m = subject;
        else if (Member(selector) is > 0 and var n) m = enc.Members.Where(x => !x.Launched).ElementAtOrDefault(n - 1);
        else m = enc.Members.FirstOrDefault(x => Is(x.Callsign, selector));
        return InFight(enc, m) ? new RadioVoice { Member = m } : null;
    }
}
