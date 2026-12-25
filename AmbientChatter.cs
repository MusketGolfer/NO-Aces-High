using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// Radio banter not tied to any action: every so often (a random gap between ChatterMinSeconds and ChatterMaxSeconds,
/// then a ChatterChance roll) one of the aces says something, or two of them talk. On the way in the line comes from
/// "chatterIngress", once the fight is on from "chatterFight"; a squadron can also give a plain "chatter" list for both. Never
/// during the intro, never close to another radio line, and hardly at all while the fighting has something to say.
/// Every flight up keeps its own clock (a friendly flight talks on its own side's radio).
/// </summary>
internal static class AmbientChatter
{
    private const float QuietInCombat = 10f;
    private static readonly Dictionary<ActiveEncounter, float> Next = new();
    private static readonly System.Random Rng = new(); // not the game's dice

    private static float Range(float a, float b) => a + (float)Rng.NextDouble() * (b - a);

    internal static void Reset() => Next.Clear();

    internal static void Tick(ActiveEncounter enc, Aircraft target)
    {
        if (!Plugin.ChatterEnabled.Value || enc == null || enc.Ended) return;
        float now = Time.time;
        bool known = Next.TryGetValue(enc, out float next);
        if (known && now < next) return;
        if (IntroDirector.Playing || IntroDirector.Pending(enc)) return;
        float min = Mathf.Max(5f, Plugin.ChatterMinSeconds.Value), max = Mathf.Max(min, Plugin.ChatterMaxSeconds.Value);
        if (!known)
        {
            foreach (var e in Next.Keys.Where(e => e.Ended).ToList()) Next.Remove(e);
            Next[enc] = now + Range(min * 0.4f, min); // first line soon after the intro
            return;
        }
        Next[enc] = now + Range(min, max);
        if (now - RadioState.Of(enc, now).CombatAt < QuietInCombat || Rng.NextDouble() > Plugin.ChatterChance.Value) return;

        // On the way in: still in formation, or (a lone ace) well short of the target.
        bool ingress = enc.FormationHeld;
        if (!ingress && target != null && enc.AliveCount == 1 && RadioCast.CurrentLead(enc) is { Aircraft: not null } alone)
            ingress = Vector3.Distance(alone.Aircraft.transform.position, target.transform.position) > 15000f;
        RadioDirector.Main.Ambient(enc, ingress ? "chatterIngress" : "chatterFight");
    }
}
