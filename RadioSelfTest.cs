using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// Developer tool, started with -noahRadioTest [-noahOut folder]: runs the radio through made-up situations on its own clock, in a
/// few seconds and without a mission, writes what was said and whether it was right to radio-test.txt, writes the
/// guide's tables from RadioCatalog to radio-tables.md, and quits. What needs a real flight is not tested here.
/// </summary>
internal static class RadioSelfTest
{
    internal static bool Requested => Environment.GetCommandLineArgs().Any(a => a.Equals("-noahRadioTest", StringComparison.OrdinalIgnoreCase));

    private static readonly StringBuilder Log = new();
    private static int _passed, _failed;

    private sealed class Bench
    {
        public readonly RadioBench.Clock Clock = new();
        public readonly RadioDirector Radio;
        public readonly List<RadioTransmission> Heard = new();
        public Bench(int seed = 7) { Radio = new RadioDirector(Clock, Heard.Add, seed) { Sandbox = true }; }
        public ActiveEncounter Up(ActiveEncounter e) { _ = RadioState.Of(e, Clock.Now).Strength; return e; }
        public void Run(float seconds, float scale = 1f) { for (float t = 0f; t < seconds; t += 0.05f) { Clock.Step(0.05f, scale); Radio.Tick(); } }
        public void Break(ActiveEncounter e) { e.FormationHeld = false; Radio.CombatStarted(e); }
        public string Text(int from = 0) => string.Join("\n", Heard.Skip(from).Select(t => $"      {t.Time - 100f,6:0.0}  [{t.Key}] {t.Speaker}: {t.Text}"));
        public void Say(ActiveEncounter e, string key, AceMember m = null, float delay = 0f) => Radio.Request(e, key, m, delay);
    }

    internal static void Start(MonoBehaviour host) => host.StartCoroutine(Run());

    private static IEnumerator Run()
    {
        yield return new WaitForSecondsRealtime(3f);
        string dir = Environment.GetCommandLineArgs().SkipWhile(a => a != "-noahOut").Skip(1).FirstOrDefault() ?? Path.Combine(BepInEx.Paths.GameRootPath, "NOAcesHigh-recordings");
        Directory.CreateDirectory(dir);
        foreach (var (name, test) in Tests())
        {
            Log.AppendLine($"\n== {name}");
            int before = _failed;
            try { test(); }
            catch (Exception ex) { Check(false, "ran without an error: " + ex); }
            Plugin.Log.LogInfo($"Radio test: {name}: {(_failed == before ? "ok" : "FAILED")}");
            yield return null;
        }
        Log.AppendLine($"\n{_passed} checks passed, {_failed} failed.");
        File.WriteAllText(Path.Combine(dir, "radio-test.txt"), Log.ToString());
        File.WriteAllText(Path.Combine(dir, "radio-tables.md"), Tables());
        Plugin.Log.LogInfo($"Radio test finished: {_passed} passed, {_failed} failed.");
        Application.Quit();
    }

    private static void Check(bool ok, string what)
    {
        if (ok) _passed++; else _failed++;
        Log.AppendLine($"  {(ok ? "ok    " : "FAILED")} {what}");
    }

    private static void Show(Bench b) => Log.AppendLine(b.Heard.Count > 0 ? b.Text() : "      (silence)");

    private static SquadronDef Def(string json, List<string> problems = null)
    {
        var raw = JObject.Parse(json);
        var def = raw.ToObject<SquadronDef>();
        def.Handmade = true;
        RadioScript.Read(def, problems ?? new List<string>());
        return def;
    }

    private static SquadronDef Shipped(string name) => Squadrons.Handmade.FirstOrDefault(d => d.Squadron == name) ?? throw new Exception($"{name} is not installed");
    private static AceMember M(ActiveEncounter e, int i) => e.Members[i];
    private static readonly HashSet<string> BuiltIn = new(RandomNames.DefaultLines.Values.SelectMany(x => x).Concat(Factions.Lines.Values.SelectMany(d => d.Values).SelectMany(x => x)));

    private const string Four = @"""members"": [ { ""callsign"": ""T1"", ""lead"": true }, { ""callsign"": ""T2"" }, { ""callsign"": ""T3"" }, { ""callsign"": ""T4"" } ]";
    private const string GunCamera = @"{ ""squadron"": ""Talkers"", " + Four + @", ""conversations"": { ""chatterIngress"": [ {
        ""id"": ""gun_camera"", ""roles"": { ""rookie"": ""wingman"", ""veteran"": ""otherWingman"" },
        ""turns"": [ { ""speaker"": ""rookie"", ""text"": ""Anybody seen them fly?"" }, { ""speaker"": ""veteran"", ""delay"": 1.8, ""text"": ""I saw the footage."" },
                     { ""speaker"": ""rookie"", ""delay"": 1.2, ""text"": ""And?"" }, { ""speaker"": ""veteran"", ""delay"": 2.4, ""text"": ""Keep your speed up."" } ],
        ""onSpeakerLost"": [ { ""speaker"": ""rookie"", ""text"": ""...Two?"" }, { ""speaker"": ""lead"", ""text"": ""Break! BREAK!"" } ],
        ""onCombatStarted"": [ { ""speaker"": ""lead"", ""text"": ""Later."" } ] } ] } }";

    private static IEnumerable<(string, Action)> Tests()
    {
        yield return ("1. Squadrons written before all this load and speak in their own words", () =>
        {
            foreach (var d in Squadrons.Handmade) Check(d.Problems.Count == 0, $"{d.Squadron}: nothing wrong with its file{(d.Problems.Count > 0 ? ": " + string.Join(" | ", d.Problems) : "")}");
            var old = Def(@"{ ""squadron"": ""Old"", " + Four + @", ""lines"": { ""evade"": [ ""Still here."" ], ""intro"": [ ""Hello, {target}."" ], ""wingmanDown"": [ ""{callsign} is gone."" ], ""leadDown"": [ ""{callsign} here, lead's down."" ] } }");
            var b = new Bench();
            var e = b.Up(RadioBench.Flight(old));
            b.Say(e, "intro", M(e, 0)); b.Run(8f);
            b.Break(e);
            b.Say(e, "evade", M(e, 1)); b.Run(6f);
            RadioBench.Lose(b.Radio, e, M(e, 3)); b.Run(12f);
            RadioBench.Lose(b.Radio, e, M(e, 0)); b.Run(4f);
            Show(b);
            var said = b.Heard.Select(h => h.Text).ToList();
            Check(said.Contains("Hello, the target.") && said.Contains("Still here."), "its own intro and evade lines, placeholders filled in");
            Check(said.Contains("T4 is gone."), "wingmanDown names the pilot who is gone");
            Check(b.Heard.Any(h => h.Text == $"{h.Speaker} here, lead's down."), "in leadDown, {callsign} is still the speaker");
        });

        yield return ("2. A made-up squadron's pilots each have a personality, the same every time", () =>
        {
            string Who(string name, NamingScheme s) { var e = RadioBench.Flight(null, 6, s, name); var st = RadioState.Of(e, 0f); return string.Join(", ", e.Members.Select(m => { var p = st.Persona(m); return $"{p.Profile.Name} {p.Composure:0.000}"; })); }
            Check(Who("Iron Wolves", NamingScheme.Classic) == Who("Iron Wolves", NamingScheme.Classic), "the same squadron gives the same people");
            Log.AppendLine("      " + Who("Iron Wolves", NamingScheme.Classic));
            var all = Enumerable.Range(0, 60).SelectMany(i => Who("Squad" + i, NamingScheme.Classic).Split(',').Select(x => x.Trim().Split(' ')[0])).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
            var regular = Enumerable.Range(0, 60).SelectMany(i => Who("Squad" + i, NamingScheme.Regiment).Split(',').Select(x => x.Trim().Split(' ')[0])).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
            Log.AppendLine("      360 free pilots:    " + string.Join(", ", all.OrderByDescending(x => x.Value).Select(x => $"{x.Key} {x.Value}")));
            Log.AppendLine("      360 service pilots: " + string.Join(", ", regular.OrderByDescending(x => x.Value).Select(x => $"{x.Key} {x.Value}")));
            Check(all.Count >= 8 && !all.ContainsKey("autonomous"), "all kinds turn up, machines only where a file says so");
            Check(regular.TryGetValue("professional", out int r) && all.TryGetValue("professional", out int f) && r > f * 1.5f, "service squadrons are more professional than free ones");
        });

        yield return ("3. A pilot who is down says nothing that was still waiting", () =>
        {
            var b = new Bench();
            var e = b.Up(RadioBench.Flight(null, 4, name: "Down Flight"));
            b.Break(e);
            b.Say(e, "evade", M(e, 2), 0.5f);
            b.Say(e, "snap", M(e, 2), 1.5f);
            b.Run(0.3f);
            RadioBench.Lose(b.Radio, e, M(e, 2));
            b.Run(25f);
            Show(b);
            Check(b.Heard.All(h => h.Member != M(e, 2)), "not a word from the pilot who was lost");
            Check(b.Radio.Notes.Any(n => n.Contains("is down")), "and the log says why: " + b.Radio.Notes.FirstOrDefault(n => n.Contains("is down")));
        });

        yield return ("4. A conversation breaks off when one of its pilots is lost", () =>
        {
            var b = new Bench();
            var e = b.Up(RadioBench.Flight(Def(GunCamera)));
            b.Radio.StartTalk(e, e.Def.Talks["chatterIngress"][0]);
            for (int i = 0; i < 400 && b.Heard.Count < 3; i++) b.Run(0.05f);
            var veteran = b.Heard[1].Member;
            RadioBench.Lose(b.Radio, e, veteran);
            b.Run(30f);
            Show(b);
            Check(!b.Heard.Any(h => h.Text == "Keep your speed up."), "the lost pilot does not finish the sentence");
            Check(b.Heard.Any(h => h.Text == "...Two?" && h.Member == b.Heard[0].Member), "the one they were talking to asks after them");
            Check(b.Heard.Any(h => h.Text == "Break! BREAK!"), "and the lead answers");
            Check(b.Heard.Count(h => h.Priority >= 90) == 2, "without an ordinary loss call on top");

            b = new Bench();
            e = b.Up(RadioBench.Flight(Def(GunCamera)));
            b.Radio.StartTalk(e, e.Def.Talks["chatterIngress"][0]);
            for (int i = 0; i < 400 && b.Heard.Count < 2; i++) b.Run(0.05f);
            b.Break(e);
            b.Run(15f);
            Show(b);
            Check(b.Heard.Count == 3 && b.Heard[2].Text == "Later.", "a fight that starts ends small talk, with the line written for it");
        });

        yield return ("5. Three lost at once get one call", () =>
        {
            var b = new Bench();
            var e = b.Up(RadioBench.Flight(null, 6, name: "Six Flight"));
            b.Break(e);
            RadioBench.Lose(b.Radio, e, M(e, 3)); b.Run(0.4f);
            RadioBench.Lose(b.Radio, e, M(e, 4)); b.Run(0.4f);
            RadioBench.Lose(b.Radio, e, M(e, 5)); b.Run(20f);
            Show(b);
            Check(b.Heard.Count(h => h.Priority >= 90) == 1, "one loss call");
            Check(b.Heard[0].Key == "severalDown", $"and it is about all of them ({b.Heard[0].Key})");
            b = new Bench();
            e = b.Up(RadioBench.Flight(null, 3, name: "Three Flight"));
            b.Break(e);
            foreach (var m in e.Members) { RadioBench.Lose(b.Radio, e, m); b.Run(0.2f); }
            e.Ended = true; b.Radio.Ended(e);
            b.Radio.Request(e, "defeated", null, 1f, closes: true, beaten: true);
            b.Run(20f);
            Show(b);
            Check(b.Heard.Count == 1 && b.Heard[0].Key == "defeated", "with nobody left, only the report that they are all down");
        });

        yield return ("6. Each side hears only its own radio", () =>
        {
            var a = Side_("A"); var z = Side_("B");
            var b = new Bench();
            var hostile = b.Up(RadioBench.Flight(null, 2, name: "Hostile Flight")); hostile.TargetHQ = a; hostile.EnemyHQ = z;
            var friend = b.Up(RadioBench.Flight(null, 2, name: "Friend Flight")); friend.TargetHQ = z; friend.EnemyHQ = a; friend.Supporting = hostile;
            b.Say(hostile, "awacs"); b.Say(hostile, "allied"); b.Say(friend, "allied", null, 1f); b.Say(friend, "duel", M(friend, 0), 2f); b.Say(hostile, "duel", M(hostile, 0), 3f);
            b.Run(30f);
            Show(b);
            Check(b.Heard.Where(h => h.Enc == friend).All(h => ReferenceEquals(h.Audience, a)), "the friendly flight is heard by its own side");
            Check(b.Heard.Where(h => h.Enc == hostile && h.Key != "allied").All(h => ReferenceEquals(h.Audience, a)), "the hostile one by the side it hunts");
            Check(b.Heard.Where(h => h.Enc == hostile && h.Key == "allied").All(h => ReferenceEquals(h.Audience, z)), "its command only by its own side");
            Check(b.Heard.Take(2).All(h => h.Time < 100.3f), "and one side's radio does not wait for the other's");
            Check(b.Heard.Where(h => h.Member?.Def != null && h.Enc == friend).All(h => !h.Enemy) && b.Heard.Where(h => h.Enc == hostile && h.Member != null).All(h => h.Enemy), "red chevrons for the hostile pilots only");
            UnityEngine.Object.Destroy(a.gameObject); UnityEngine.Object.Destroy(z.gameObject);
        });

        yield return ("7. A lone ace", () =>
        {
            var b = new Bench();
            var e = b.Up(RadioBench.Flight(null, 1, name: "Lone Flight"));
            for (int i = 0; i < 6; i++) { b.Radio.Ambient(e, "chatterIngress"); b.Run(25f); }
            b.Break(e);
            for (int i = 0; i < 6; i++) { b.Radio.Ambient(e, "chatterFight"); b.Run(25f); }
            Show(b);
            Check(b.Heard.Count > 0 && b.Radio.Talks.Count == 0 && b.Heard.All(h => h.Member == M(e, 0)), "talks to nobody, as there is nobody");
            Check(b.Heard.All(h => !RadioLibrary.IsToOthers(h.Line.Text)), "and says nothing meant for squadmates");
            foreach (var t in RadioLibrary.ToOthersMissing()) Check(false, "no such built-in line any more: " + t);
            Check(!e.Radio.Said.Contains("lastMan") && b.Heard.All(h => h.Key != "lastMan"), "and does not call itself the last one left");
            Check(!RadioCatalog.Conditions["lastSurvivor"].Flag(RadioContext.For(e, RadioCatalog.Events["chatter"], "chatter", M(e, 0), null, null, b.Clock.Now)), "the lastSurvivor condition is false for it");
        });

        yield return ("8. Two ships, one lost", () =>
        {
            foreach (bool lead in new[] { false, true })
            {
                var b = new Bench();
                var e = b.Up(RadioBench.Flight(null, 2, name: "Pair Flight"));
                b.Break(e);
                RadioBench.Lose(b.Radio, e, M(e, lead ? 0 : 1));
                b.Run(20f);
                Show(b);
                Check(b.Heard.Count == 1 && b.Heard[0].Member == M(e, lead ? 1 : 0), "the other one says so, once");
                Check(lead ? b.Heard[0].Key == "leadDown" : b.Heard[0].Key == "wingmanDown", $"as an ordinary loss ({b.Heard[0].Key}), and nobody takes command of nobody");
            }
        });

        yield return ("9. Cathedral never talks like people", () =>
        {
            var def = Shipped("Cathedral");
            int said = 0, foreign = 0;
            for (int seed = 0; seed < 40; seed++)
            {
                var b = new Bench(seed);
                var e = b.Up(RadioBench.Flight(def));
                if (seed % 3 == 1) e.PriorMeetings = 2;
                if (seed % 3 == 2) { e.PriorMeetings = 1; e.PriorFallen = "Cathedral Four"; }
                foreach (var ev in RadioCatalog.Events.Values.Where(x => !x.Controller && x.Category != RadioCategory.Casualty)) { b.Say(e, ev.Key, M(e, seed % 6)); b.Run(7f); }
                b.Break(e);
                for (int i = 0; i < 6; i++) { b.Radio.Ambient(e, "chatterFight"); b.Run(20f); RadioBench.Lose(b.Radio, e, M(e, (i + seed) % 6)); b.Run(20f); }
                foreach (var h in b.Heard) { said++; if (h.Line.From.StartsWith("built in") && !h.Line.From.Contains("autonomous") && !h.Text.StartsWith("AWACS")) { foreign++; Log.AppendLine($"      {h.Key}: {h.Text} [{h.Line.From}]"); } }
                var moods = e.Members.Select(m => e.Radio.Persona(m).Mood(b.Clock.Now, 500f)).ToList();
                if (seed == 0) { Show(b); Check(moods.All(m => m.Stress < 0.05f && m.Anger == 0f), "it feels nothing about its losses"); }
            }
            Check(foreign == 0, $"{said} lines over 40 fights, {foreign} of them written for people");
        });

        yield return ("10. In a conversation, everybody keeps their part", () =>
        {
            int good = 0;
            for (int seed = 0; seed < 30; seed++)
            {
                var b = new Bench(seed);
                var e = b.Up(RadioBench.Flight(Def(GunCamera)));
                b.Radio.StartTalk(e, e.Def.Talks["chatterIngress"][0]);
                b.Run(40f);
                if (seed == 0) Show(b);
                if (b.Heard.Count == 4 && b.Heard[0].Member == b.Heard[2].Member && b.Heard[1].Member == b.Heard[3].Member && b.Heard[0].Member != b.Heard[1].Member && !b.Heard[0].Member.Lead && !b.Heard[1].Member.Lead
                    && b.Heard[1].From - b.Heard[0].Ends >= 1.75f && b.Heard[1].From - b.Heard[0].Ends < 2.1f) good++;
            }
            Check(good == 30, $"{good} of 30: two different wingmen, the same two throughout, with the written pauses after each line");
        });

        yield return ("11. A pilot's own lines", () =>
        {
            var def = Def(@"{ ""squadron"": ""Own"", ""members"": [ { ""callsign"": ""T1"", ""lead"": true }, { ""callsign"": ""T2"", ""personality"": ""protective"", ""composure"": 0.85, ""lines"": { ""evade"": [ ""Mine."" ] } } ], ""lines"": { ""evade"": [ ""Ours."" ] } }");
            var b = new Bench();
            var e = b.Up(RadioBench.Flight(def));
            b.Break(e);
            b.Say(e, "evade", M(e, 1)); b.Run(10f);
            b.Say(e, "evade", M(e, 1)); b.Run(10f);
            for (int i = 0; i < 6; i++) { b.Say(e, "evade", M(e, 0)); b.Run(10f); }
            Show(b);
            Check(b.Heard.Count >= 4 && b.Heard[0].Text == "Mine." && b.Heard[1].Text == "Ours.", "go before the squadron's, whose lines join in once they are said");
            Check(b.Heard.Skip(2).All(h => h.Text == "Ours."), "and are nobody else's");
            var p = e.Radio.Persona(M(e, 1));
            Check(p.Profile.Name == "protective" && p.Composure == 0.85f, "personality and traits are taken from the file");
        });

        yield return ("12 and 13. Recordings", () =>
        {
            string folder = Path.Combine(Path.GetTempPath(), "noah-radio-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(folder, "lines"));
            foreach (var f in new[] { "a.ogg", "b.ogg", "all.ogg", "two.ogg" }) File.WriteAllText(Path.Combine(folder, "lines", f), "");
            var problems = new List<string>();
            var def = Def(@"{ ""squadron"": ""Voices"", ""members"": [ { ""callsign"": ""T1"", ""lead"": true }, { ""callsign"": ""T2"", ""lines"": { ""snap"": [ { ""id"": ""t2snap"", ""text"": ""Mine."", ""voice"": ""two.ogg"" } ] }, ""voice"": { ""evade"": [ null, ""two.ogg"" ] } } ],
                ""lines"": { ""evade"": [ ""One."", ""Two."", { ""id"": ""three"", ""text"": ""Three."" }, ""Four."" ], ""intro"": [ ""Hi."" ] },
                ""voice"": { ""file"": ""all.ogg"", ""evade"": [ ""0:02-0:09"", ""b.ogg"" ], ""intro"": [ ""missing.ogg"" ], ""byId"": { ""three"": ""a.ogg"" } } }", problems);
            def.Folder = folder;
            var read = VoiceLines.Read(def, problems);
            foreach (var r in read) Log.AppendLine($"      {r.reference} -> {Path.GetFileName(r.track.Path)}: {r.line?.Text}");
            foreach (var p in problems) Log.AppendLine("      problem: " + p);
            Check(read.Any(r => r.reference == "evade#0" && r.track.Path.EndsWith("all.ogg")) && read.Any(r => r.reference == "evade#1" && r.track.Path.EndsWith("b.ogg")), "lists by place, and parts of one file, work as before");
            Check(read.Any(r => r.reference == "three" && r.track.Path.EndsWith("a.ogg")), "a recording can go by a line's id");
            Check(read.Any(r => r.reference == "T2/evade#1") && read.Any(r => r.reference == "T2/t2snap"), "a pilot can have a voice of their own, for their own lines and the squadron's");
            Check(problems.Count == 1 && problems[0].Contains("missing.ogg"), "a missing file is reported");
            var b = new Bench();
            var e = b.Up(RadioBench.Flight(def));
            b.Say(e, "intro", M(e, 0)); b.Run(5f);
            Check(b.Heard.Count == 1 && b.Heard[0].Text == "Hi.", "and its line is still said");
            Directory.Delete(folder, true);
        });

        yield return ("14. Rematch and grudge", () =>
        {
            var b = new Bench();
            var e = b.Up(RadioBench.Flight(Shipped("Grey Wolves"))); e.PriorMeetings = 1;
            b.Say(e, "intro", M(e, 0)); b.Run(9f);
            var g = b.Up(RadioBench.Flight(Shipped("Grey Wolves"))); g.PriorMeetings = 2; g.PriorFallen = "Wolf 3"; g.PriorOutcome = "withdraw";
            b.Say(g, "intro", M(g, 0)); b.Run(9f);
            Show(b);
            Check(b.Heard[0].Text.StartsWith("Meeting number 2"), "a rematch line, with the count");
            Check(b.Heard[1].Text.Contains("Wolf 3"), "a grudge line, with the name");
            var def = Def(@"{ ""squadron"": ""G"", " + Four + @", ""lines"": { ""intro"": [ { ""text"": ""Good."", ""conditions"": { ""grudge"": true, ""lastOutcome"": ""withdraw"", ""meetingsMin"": 2 } }, { ""text"": ""Bad."", ""conditions"": { ""met"": false } } ] } }");
            var c = b.Up(RadioBench.Flight(def)); c.PriorMeetings = 0;
            b.Say(c, "intro", M(c, 0)); b.Run(9f);
            Check(b.Heard[2].Text == "Bad.", "and the same as conditions");
        });

        yield return ("15. The end of an encounter", () =>
        {
            var b = new Bench();
            var e = b.Up(RadioBench.Flight(Def(GunCamera)));
            b.Radio.StartTalk(e, e.Def.Talks["chatterIngress"][0]);
            b.Say(e, "evade", M(e, 1), 2f); b.Say(e, "split", M(e, 2), 2f);
            b.Run(0.5f);
            e.Ended = true; b.Radio.Ended(e);
            b.Radio.Request(e, "withdraw", M(e, 0), 1f, closes: true);
            Check(b.Radio.Waiting.Count == 1 && b.Radio.Talks.Count == 0, "drops everything but the closing line");
            b.Run(20f);
            Show(b);
            Check(b.Heard.Count == 2 && b.Heard[1].Request.Closes, "which goes out");
            var mute = Def(@"{ ""squadron"": ""Mute"", ""radio"": { ""fallback"": false }, " + Four + " }");
            b = new Bench();
            e = b.Up(RadioBench.Flight(mute));
            b.Radio.Request(e, "awacs", null, 0f, announce: true); b.Run(8f);
            e.Ended = true; b.Radio.Ended(e);
            b.Radio.Request(e, "withdraw", M(e, 0), 1f, closes: true); b.Run(8f);
            Show(b);
            Check(b.Heard.Count == 2 && b.Heard[0].Request.Announce && b.Heard[1].Request.Closes, "a squadron without lines or fallback is still announced and still closed (clients depend on both)");
        });

        yield return ("16. A new mission", () =>
        {
            var b = new Bench();
            var e = b.Up(RadioBench.Flight(Def(GunCamera)));
            b.Radio.StartTalk(e, e.Def.Talks["chatterIngress"][0]);
            for (int i = 0; i < 5; i++) b.Say(e, "split", M(e, i % 4), 3f);
            b.Radio.Clear();
            b.Run(20f);
            Check(b.Radio.Waiting.Count == 0 && b.Radio.Talks.Count == 0 && !b.Radio.OnAir.Any() && b.Radio.History.Count == 0 && b.Heard.Count == 1, "nothing is left of the old one");
        });

        yield return ("17. Mistakes in a file", () =>
        {
            var problems = new List<string>();
            var def = Def(@"{ ""squadron"": ""Wrong"", ""personality"": ""grumpy"", ""radio"": { ""fallbak"": false, ""ambient"": ""no"" },
                ""members"": [ { ""callsign"": ""T1"", ""lead"": true, ""composure"": 3 }, { ""callsign"": ""T2"", ""personality"": 7, ""lines"": 12 } ],
                ""lines"": { ""evade"": [ ""Fine."", 5, { ""txt"": ""x"" }, { ""text"": ""No."", ""conditions"": { ""aliveMn"": 2 } }, { ""text"": ""No."", ""conditions"": { ""aliveMin"": ""two"" } }, { ""text"": ""Hm {targt}."", ""weight"": 0 } ], ""snap"": ""Alone."" },
                ""conversations"": { ""chatterFight"": [ { ""id"": ""a"", ""turns"": [ { ""speaker"": ""nobody"", ""text"": ""x"" } ] }, { ""id"": ""b"", ""turns"": [ { ""text"": ""x"" } ] }, { ""id"": ""c"", ""turns"": [ { ""speaker"": ""lead"", ""text"": ""Good."" } ] } ] } }", problems);
            foreach (var p in problems) Log.AppendLine("      " + p);
            Check(problems.Count >= 12, $"{problems.Count} problems reported");
            Check(def.Lines["evade"].Count == 2 && def.Lines["snap"].Count == 1 && def.Talks["chatterFight"].Count(t => t.Id is "a" or "c") == 2, "what is right is kept");
            var b = new Bench();
            var e = b.Up(RadioBench.Flight(def));
            b.Say(e, "evade", M(e, 0)); b.Run(9f);
            b.Radio.StartTalk(e, def.Talks["chatterFight"].First(t => t.Id == "a")); b.Run(3f);
            b.Radio.StartTalk(e, def.Talks["chatterFight"].First(t => t.Id == "c")); b.Run(3f);
            Show(b);
            Check(b.Heard.Count == 2 && b.Heard[0].Text == "Fine." && b.Heard[1].Text == "Good.", "and used");
        });

        yield return ("18. The same thing over and over", () =>
        {
            var b = new Bench();
            var e = b.Up(RadioBench.Flight(null, 4, name: "Busy Flight"));
            b.Break(e);
            for (int i = 0; i < 600; i++) { b.Say(e, new[] { "evade", "snap", "overshoot", "split", "cover", "rifle" }[i % 6], M(e, i % 4)); b.Run(0.2f); }
            Show(b);
            float busy = b.Heard.Sum(h => h.Ends - h.From);
            Check(b.Heard.Count is > 8 and < 45, $"600 requests in two minutes: {b.Heard.Count} lines, {busy:0} s of talk");
            Check(b.Heard.Zip(b.Heard.Skip(1), (x, y) => x.Text != y.Text).All(x => x), "never the same line twice running");
            Check(b.Heard.Zip(b.Heard.Skip(1), (x, y) => y.From >= x.Ends - 0.01f).All(x => x), "one at a time");
            Check(b.Radio.Waiting.Count <= 14 && b.Radio.History.Count <= 40 && b.Radio.Notes.Count <= 60, "and nothing grows without end");
            b = new Bench();
            e = b.Up(RadioBench.Flight(null, 4, name: "Chatty Flight"));
            for (int i = 0; i < 60; i++) { b.Radio.Ambient(e, "chatterIngress"); b.Run(30f); }
            Check(b.Heard.Select(h => h.Text).Distinct().Count() == b.Heard.Count, $"half an hour of small talk: {b.Heard.Count} lines, none of them twice");
        });

        yield return ("19. Pause and slow motion", () =>
        {
            var b = new Bench();
            var e = b.Up(RadioBench.Flight(null, 4, name: "Pause Flight"));
            b.Break(e);
            b.Say(e, "split", M(e, 1)); b.Say(e, "cover", M(e, 2)); b.Say(e, "rejoin", M(e, 3));
            b.Run(0.5f);
            int before = b.Heard.Count;
            b.Run(60f, 0f);
            Check(b.Heard.Count == before, "nothing is said while the game is paused");
            b.Run(0.5f);
            Check(b.Heard.Count <= before + 1, "and nothing bursts out after it");
            b.Run(20f, 0.2f);
            Check(b.Heard.Zip(b.Heard.Skip(1), (x, y) => y.From - x.Ends >= -0.01f).All(x => x), "in slow motion lines still take as long as they take to read, one after the other");
            Show(b);
        });

        yield return ("Priorities", () =>
        {
            var b = new Bench();
            var e = b.Up(RadioBench.Flight(Def(GunCamera)));
            b.Radio.StartTalk(e, e.Def.Talks["chatterIngress"][0]);
            b.Run(0.1f);
            b.Say(e, "splitThreat", M(e, 3));
            b.Run(0.5f);
            Show(b);
            Check(b.Heard.Count == 2 && b.Heard[1].Key == "splitThreat" && b.Heard[1].Time - b.Heard[0].Time < 0.5f, "a tactical call cuts into small talk");
            b = new Bench();
            e = b.Up(RadioBench.Flight(null, 4, name: "Late Flight"));
            b.Say(e, "intro", M(e, 0)); b.Say(e, "snap", M(e, 1)); b.Run(12f);
            Check(b.Heard.All(h => h.Key != "snap") && b.Radio.Notes.Any(n => n.Contains("waited too long")), "a quick call that had to wait is dropped, not said late");
        });

        yield return ("Mood", () =>
        {
            var def = Def(@"{ ""squadron"": ""Mood"", ""personality"": ""nervous"", " + Four + @", ""radio"": { ""fallback"": false, ""personalityLines"": false }, ""lines"": { ""evade"": [ { ""id"": ""calm"", ""text"": ""Fine."", ""conditions"": { ""stressMax"": 0.6 } }, { ""id"": ""not"", ""text"": ""I can't!"", ""conditions"": { ""stressMin"": 0.6 } } ] } }");
            var b = new Bench();
            var e = b.Up(RadioBench.Flight(def));
            b.Break(e);
            b.Say(e, "evade", M(e, 1)); b.Run(5f);
            RadioBench.Lose(b.Radio, e, M(e, 2)); b.Run(4f); RadioBench.Lose(b.Radio, e, M(e, 3)); b.Run(10f);
            float high = e.Radio.Persona(M(e, 1)).Mood(b.Clock.Now, e.Radio.InFight(b.Clock.Now)).Stress;
            b.Say(e, "evade", M(e, 1)); b.Run(5f);
            Show(b);
            Check(b.Heard[0].Line.Id == "calm" && b.Heard[1].Line.Id == "not", "the same pilot sounds different after two losses");
            b.Run(180f);
            Check(e.Radio.Persona(M(e, 1)).Mood(b.Clock.Now, e.Radio.InFight(b.Clock.Now)).Stress < high - 0.2f, "and calms down in time");
        });

        yield return ("Succession", () =>
        {
            var b = new Bench();
            var e = b.Up(RadioBench.Flight(Shipped("Grey Wolves")));
            b.Break(e);
            RadioBench.Lose(b.Radio, e, M(e, 0));
            b.Run(25f);
            Show(b);
            Check(b.Heard.Any(h => h.Key == "newLead" && h.Member == M(e, 1)), "with Halden gone, Wolf 2 takes the lead");
            Check(b.Heard.All(h => h.Member != M(e, 0)), "and Halden stays silent");
        });

        yield return ("Cathedral, down to the last one", () =>
        {
            var b = new Bench(3);
            var e = b.Up(RadioBench.Flight(Shipped("Cathedral")));
            b.Break(e);
            for (int i = 0; i < 5; i++) { RadioBench.Lose(b.Radio, e, M(e, i)); b.Run(20f); }
            Show(b);
            Check(b.Heard.Count(h => h.Text == "Requesting consensus.") == 2 && b.Heard.Last().Text == "...Unanimous." && b.Heard.Last().Key == "lastMan", "it asks the others, waits, and agrees with itself");
        });

        yield return ("Leviathan keeps its business to itself", () =>
        {
            var def = Shipped("Leviathan");
            var words = new System.Text.RegularExpressions.Regex(@"\b(objective|the target area|bomb\w*|drone\w*|cargo|vehicle\w*|deliver\w*|unload\w*|landing|package|base|airbase|laser)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            int said = 0;
            var bad = new HashSet<string>();
            for (int seed = 0; seed < 60; seed++)
            {
                var b = new Bench(seed);
                var e = b.Up(RadioBench.Flight(def)); e.Mission = AceMission.Strike; e.MissionName = "OBJECTIVE";
                if (seed % 2 == 1) { e.PriorMeetings = 1; e.PriorFallen = seed % 4 == 1 ? "Siren One" : null; }
                foreach (var ev in RadioCatalog.Events.Values.Where(x => x.Category != RadioCategory.Casualty && x.Key is not ("objectiveLost" or "dronesDone" or "reinforcementArrival" or "baseLost" or "carrierLost"))) { b.Say(e, ev.Key, ev.Controller ? null : M(e, seed % e.Members.Count)); b.Run(8f); }
                b.Break(e);
                for (int i = 0; i < 5; i++) { b.Radio.Ambient(e, "chatterFight"); b.Run(15f); RadioBench.Lose(b.Radio, e, M(e, e.Members.Count - 1 - i)); b.Run(15f); }
                foreach (var h in b.Heard) { said++; if (words.IsMatch(h.Text)) bad.Add($"{h.Key}: {h.Text} [{h.Line.From}]"); }
            }
            foreach (var x in bad) Log.AppendLine("      " + x);
            Check(bad.Count == 0, $"{said} lines, {bad.Count} different ones that say what it carries or where it goes");
        });

        yield return ("Multiplayer messages", () =>
        {
            var e = RadioBench.Flight(Shipped("Cathedral")); e.NetId = 7;
            var said = NetSync.Decode(NetSync.Encode("Cathedral One", Color.red, "Sample taken.", e, 0, true, false, "Cathedral Two/snap#1", 7));
            Check(said.Speaker == "Cathedral One" && said.Text == "Sample taken." && said.Enemy && said.Encounter != null && said.Voice == "Cathedral Two/snap#1" && said.From == 7, "a line, its recording and the encounter arrive as sent");
            var end = NetSync.Decode(NetSync.Encode("AWACS", Color.blue, "Gone.", null, 7, false, true));
            Check(end.EndId == 7 && end.Beaten && end.Voice == null && end.From == 0 && end.Encounter == null, "so does the end; without a recording the message is as it was before");
            Check(NetSync.Decode("AWACS: something else") == null, "and other messages are left alone");
        });

        yield return ("Cost", () =>
        {
            var b = new Bench();
            var flights = Enumerable.Range(0, 4).Select(i => b.Up(RadioBench.Flight(i % 2 == 0 ? Shipped("Cathedral") : null, 6, name: $"Cost{i} Flight"))).ToList();
            foreach (var e in flights) b.Break(e);
            for (int i = 0; i < 300; i++) b.Say(flights[i % 4], "evade", M(flights[i % 4], i % 6)); // warm
            b.Run(5f);
            var idle = new Bench(); idle.Up(flights[1]);
            var w = Stopwatch.StartNew();
            for (int i = 0; i < 20000; i++) { idle.Clock.Step(0.016f); idle.Radio.Tick(); }
            double quiet = w.Elapsed.TotalMilliseconds * 1000 / 20000;
            long mem = GC.GetTotalMemory(false);
            w.Restart();
            for (int i = 0; i < 20000; i++) { if (i % 30 == 0) b.Say(flights[i / 30 % 4], i % 60 == 0 ? "splash" : "split", M(flights[i / 30 % 4], i % 6)); b.Clock.Step(0.016f); b.Radio.Tick(); }
            double loud = w.Elapsed.TotalMilliseconds * 1000 / 20000;
            Log.AppendLine($"      per frame: {quiet:0.00} microseconds with nothing to say, {loud:0.0} with four busy flights; {b.Heard.Count} lines in {20000 * 0.016f:0} s");
            Check(quiet < 5 && loud < 200, "far below a millisecond a frame");
        });
    }

    private static FactionHQ Side_(string name)
    {
        var go = new GameObject("radio test " + name);
        go.SetActive(false); // it never wakes up
        return go.AddComponent<FactionHQ>();
    }

    /// <summary>The guide's tables, from the same lists the parser uses.</summary>
    private static string Tables()
    {
        var sb = new StringBuilder("# Radio tables (written by the self-test from RadioCatalog)\n\n| Event | Kind | Said when | Waits up to | Not again for |\n| --- | --- | --- | --- | --- |\n");
        foreach (var e in RadioCatalog.Events.Values) sb.AppendLine($"| `{e.Key}` | {e.Category} ({RadioCatalog.Priority(e.Category)}) | {e.About} | {e.Expires:0} s | {(e.Once ? "the encounter" : e.Cooldown > 0f ? $"{e.Cooldown:0} s" : "-")} |");
        sb.AppendLine("\n| Condition | Kind | About | Values |\n| --- | --- | --- | --- |");
        foreach (var c in RadioCatalog.Conditions.Values) sb.AppendLine($"| `{c.Name}` | {c.Type} | {c.About} | {(c.Type == RadioConditionDef.Kind.Number ? $"`{c.Name}`, `{c.Name}Min`, `{c.Name}Max`" : c.Type == RadioConditionDef.Kind.Flag ? "true / false" : c.Known != null ? string.Join(", ", c.Known()) : "any text")} |");
        sb.AppendLine("\n| Speaker | Who |\n| --- | --- |");
        foreach (var (n, a) in RadioCatalog.Speakers) sb.AppendLine($"| `{n}` | {a} |");
        sb.AppendLine("\n| Placeholder | Becomes |\n| --- | --- |");
        foreach (var (n, a) in RadioCatalog.Placeholders) sb.AppendLine($"| `{{{n}}}` | {a} |");
        sb.AppendLine("\n| Personality | |\n| --- | --- |");
        foreach (var p in RadioPersonalities.All.Values) sb.AppendLine($"| `{p.Name}` | {p.About} |");
        return sb.ToString();
    }
}
