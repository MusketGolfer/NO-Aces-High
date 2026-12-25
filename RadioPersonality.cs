using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>A kind of pilot: how much they talk and how they take things. Only their radio goes by it, never their flying.</summary>
internal sealed class RadioProfile
{
    public string Name, About;
    public float Verbosity = 0.5f, Composure = 0.6f, Confidence = 0.55f, Aggression = 0.45f, Empathy = 0.5f, Discipline = 0.6f, Taunting = 0.35f, Sensitivity = 0.5f;
    /// <summary>Not a person: no moods, and none of the mod's lines written for people.</summary>
    public bool Machine;
}

/// <summary>What the fight has done to one pilot so far (0 to 1 each).</summary>
internal struct RadioMood
{
    public float Confidence, Stress, Anger, Cohesion, Respect;
}

/// <summary>One pilot as the radio knows them, for one encounter. The same pilot comes out the same every time.</summary>
internal sealed class RadioPersona
{
    public RadioProfile Profile;
    public float Verbosity, Composure, Confidence, Aggression, Empathy, Discipline, Taunting, Sensitivity;
    public bool Feels = true;
    public int Evaded, Kills, Spoken;
    public float LastSpoke = -999f;

    private RadioMood _mood;
    private float _at = float.NaN;

    internal RadioMood Rest => new() { Confidence = Confidence, Stress = (1f - Composure) * 0.25f, Anger = 0f, Cohesion = 0.6f + Discipline * 0.4f, Respect = 0.1f };

    /// <summary>The mood now: it drifts back to the pilot's own over a minute or two, slower the longer the fight has lasted.</summary>
    internal RadioMood Mood(float now, float inFight)
    {
        var rest = Rest;
        if (!Feels) return rest;
        rest.Stress += Mathf.Clamp01(inFight / 900f) * 0.3f * (1.2f - Composure);
        if (float.IsNaN(_at)) { _mood = rest; _at = now; return _mood; }
        float t = 1f - Mathf.Exp(-Mathf.Max(0f, now - _at) / 80f);
        _at = now;
        _mood.Confidence = Mathf.Lerp(_mood.Confidence, rest.Confidence, t * 0.6f);
        _mood.Stress = Mathf.Lerp(_mood.Stress, rest.Stress, t);
        _mood.Anger = Mathf.Lerp(_mood.Anger, rest.Anger, t * 0.6f);
        _mood.Cohesion = Mathf.Lerp(_mood.Cohesion, rest.Cohesion, t * 0.3f);
        return _mood; // respect stays
    }

    internal void Shift(float now, float inFight, float confidence = 0f, float stress = 0f, float anger = 0f, float cohesion = 0f, float respect = 0f)
    {
        if (!Feels) return;
        Mood(now, inFight);
        float steady = 1.25f - Composure * 0.75f; // a composed pilot moves less
        _mood.Confidence = Mathf.Clamp01(_mood.Confidence + confidence * steady);
        _mood.Stress = Mathf.Clamp01(_mood.Stress + stress * steady);
        _mood.Anger = Mathf.Clamp01(_mood.Anger + anger * (0.5f + Aggression));
        _mood.Cohesion = Mathf.Clamp01(_mood.Cohesion + cohesion);
        _mood.Respect = Mathf.Clamp01(_mood.Respect + respect);
    }
}

internal static class RadioPersonalities
{
    internal static readonly string[] Traits = { "verbosity", "composure", "confidence", "aggression", "empathy", "discipline", "taunting", "sensitivity" };

    internal static readonly Dictionary<string, RadioProfile> All = new(StringComparer.OrdinalIgnoreCase);

    private static void P(RadioProfile p) => All[p.Name] = p;

    static RadioPersonalities()
    {
        P(new() { Name = "professional", About = "short, clear, by the book", Verbosity = 0.5f, Composure = 0.75f, Discipline = 0.85f, Taunting = 0.15f });
        P(new() { Name = "cocky", About = "sure of themselves, and says so", Verbosity = 0.75f, Composure = 0.6f, Confidence = 0.8f, Aggression = 0.6f, Empathy = 0.35f, Discipline = 0.35f, Taunting = 0.8f, Sensitivity = 0.4f });
        P(new() { Name = "nervous", About = "good enough to be here, not sure of it", Verbosity = 0.65f, Composure = 0.25f, Confidence = 0.35f, Aggression = 0.3f, Empathy = 0.7f, Discipline = 0.5f, Taunting = 0.05f, Sensitivity = 0.85f });
        P(new() { Name = "veteran", About = "has seen all of it before", Verbosity = 0.4f, Composure = 0.9f, Confidence = 0.65f, Aggression = 0.4f, Empathy = 0.55f, Discipline = 0.7f, Taunting = 0.2f, Sensitivity = 0.35f });
        P(new() { Name = "aggressive", About = "here to win, now", Verbosity = 0.6f, Composure = 0.5f, Confidence = 0.7f, Aggression = 0.9f, Empathy = 0.25f, Discipline = 0.4f, Taunting = 0.6f, Sensitivity = 0.45f });
        P(new() { Name = "protective", About = "counts the others before anything else", Verbosity = 0.55f, Composure = 0.65f, Aggression = 0.45f, Empathy = 0.9f, Discipline = 0.6f, Taunting = 0.1f, Sensitivity = 0.8f });
        P(new() { Name = "sardonic", About = "dry about everything, this included", Verbosity = 0.65f, Composure = 0.7f, Confidence = 0.6f, Empathy = 0.4f, Discipline = 0.4f, Taunting = 0.55f, Sensitivity = 0.4f });
        P(new() { Name = "fanatical", About = "believes in it", Verbosity = 0.55f, Composure = 0.65f, Confidence = 0.8f, Aggression = 0.8f, Empathy = 0.3f, Discipline = 0.75f, Taunting = 0.4f, Sensitivity = 0.3f });
        P(new() { Name = "analytical", About = "treats it as a problem to be solved", Verbosity = 0.5f, Composure = 0.8f, Confidence = 0.6f, Aggression = 0.3f, Empathy = 0.35f, Discipline = 0.75f, Taunting = 0.15f, Sensitivity = 0.3f });
        P(new() { Name = "taciturn", About = "says as little as will do", Verbosity = 0.15f, Composure = 0.85f, Confidence = 0.6f, Aggression = 0.5f, Empathy = 0.45f, Discipline = 0.7f, Taunting = 0.05f, Sensitivity = 0.4f });
        P(new() { Name = "autonomous", About = "a machine: no moods, and no lines written for people", Verbosity = 0.5f, Composure = 1f, Confidence = 0.5f, Aggression = 0f, Empathy = 0f, Discipline = 1f, Taunting = 0f, Sensitivity = 0f, Machine = true });
    }

    // Who tends to fly together: a service squadron, a flight of hired or free pilots, a test unit.
    private static readonly (string name, float weight)[] Service = { ("professional", 4f), ("veteran", 2f), ("analytical", 1.5f), ("protective", 1.5f), ("taciturn", 1.2f), ("nervous", 1f), ("aggressive", 0.8f), ("sardonic", 0.6f), ("cocky", 0.5f), ("fanatical", 0.4f) };
    private static readonly (string name, float weight)[] Free = { ("cocky", 2.5f), ("sardonic", 2.5f), ("aggressive", 2f), ("veteran", 2f), ("protective", 1.2f), ("nervous", 1f), ("professional", 1f), ("taciturn", 1f), ("analytical", 0.6f), ("fanatical", 0.5f) };
    private static readonly (string name, float weight)[] Test = { ("analytical", 3f), ("professional", 2.5f), ("taciturn", 1.5f), ("veteran", 1.2f), ("sardonic", 1f), ("nervous", 0.8f), ("cocky", 0.6f) };

    /// <summary>The same words give the same number on every machine and in every session (string.GetHashCode does not).</summary>
    private static uint Hash(string s)
    {
        uint h = 2166136261;
        foreach (char ch in s) { h ^= ch; h *= 16777619; }
        h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
        return h;
    }

    private static float Share(string s) => (Hash(s) % 10000u) / 10000f;

    /// <summary>
    /// Who this pilot is: from the squadron's file where it says so, the rest from the name, so a squadron that comes
    /// back brings the same people.
    /// </summary>
    internal static RadioPersona Of(ActiveEncounter enc, AceMember m)
    {
        string who = $"{enc.SquadronName}|{(string.IsNullOrEmpty(m.PilotName) ? m.Callsign : m.PilotName)}";
        RadioProfile profile = null;
        string written = m.Def?.Personality ?? enc.Def?.Personality;
        if (!string.IsNullOrWhiteSpace(written))
        {
            var list = Variants.Entries(written).Where(All.ContainsKey).ToArray();
            profile = All[list.Length > 0 ? list[Hash(who) % (uint)list.Length] : "professional"];
        }
        profile ??= All[Roll(enc, who, m.Lead)];

        float Trait(string name, float usual)
        {
            if (m.Def?.Traits != null && m.Def.Traits.TryGetValue(name, out float set)) return set;
            return profile.Machine ? usual : Mathf.Clamp01(usual + (Share(who + name) - 0.5f) * 0.16f);
        }
        return new RadioPersona
        {
            Profile = profile,
            Verbosity = Trait("verbosity", profile.Verbosity), Composure = Trait("composure", profile.Composure), Confidence = Trait("confidence", profile.Confidence),
            Aggression = Trait("aggression", profile.Aggression), Empathy = Trait("empathy", profile.Empathy), Discipline = Trait("discipline", profile.Discipline),
            Taunting = Trait("taunting", profile.Taunting), Sensitivity = Trait("sensitivity", profile.Sensitivity),
            Feels = !profile.Machine && enc.Def?.RadioOptions?.Emotions != false,
        };
    }

    private static string Roll(ActiveEncounter enc, string who, bool lead)
    {
        var table = enc.Scheme.ToString().ToLowerInvariant() switch
        {
            "unit" or "regiment" or "navy" => Service,
            "experimental" => Test,
            _ => Free,
        };
        // Every squadron leans toward one kind of its own.
        string house = table[Hash("house|" + enc.SquadronName) % (uint)Mathf.Min(5, table.Length)].name;
        float Weight((string name, float weight) t) => t.weight * (t.name == house ? 2.5f : 1f) *
            (lead ? t.name switch { "veteran" => 2f, "professional" => 1.5f, "nervous" => 0.05f, _ => 1f } : 1f);
        float at = Share(who) * table.Sum(Weight);
        foreach (var t in table) { at -= Weight(t); if (at <= 0f) return t.name; }
        return table[0].name;
    }
}
