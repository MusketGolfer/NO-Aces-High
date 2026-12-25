using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>Photographs of live aces in their liveries (record mode).</summary>
internal static class LiveryProbe
{
    // ---- close-up photographs (record mode -noahLiveryFlight) ---------------------------------------------

    /// <summary>
    /// Record mode -noahLiveryFlight "Squadron,...": whole flights spawned as in a mission, dressed by the mod, with an
    /// ordinary aircraft of the same type alongside. Pictures from the side, close, far and on the move; frame times; what
    /// happens to the marks when an aircraft breaks up; and what is left when it is over.
    /// </summary>
    internal static IEnumerator Flight(Action<string> log, string outDir, string names, FactionHQ targetHQ)
    {
        var orbit = new OrbitCamera();
        var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        log($"screen: msaa {QualitySettings.antiAliasing}, texture limit {QualitySettings.globalTextureMipmapLimit}, LOD bias {QualitySettings.lodBias}");
        // Everyday frames first, for comparison.
        var plain = new List<float>();
        for (int i = 0; i < 180; i++) { plain.Add(Time.unscaledDeltaTime * 1000f); yield return null; }
        log("frames without: " + Frames(plain));
        // The same flight without generated liveries: what the spawn alone costs, and that nobody is painted.
        var first = Squadrons.Handmade.FirstOrDefault(d => (d.Squadron ?? "").IndexOf(names.Split(',')[0].Trim(), StringComparison.OrdinalIgnoreCase) >= 0);
        if (first != null)
        {
            bool was = Plugin.GeneratedLiveries.Value;
            Plugin.GeneratedLiveries.Value = false;
            var enc = Encounters.LaunchForTest(first, new GlobalPosition(-8000f, 5000f, 9000f), targetHQ, 200f);
            var ms = new List<float>();
            for (float t = 0f; t < 4f; t += Time.unscaledDeltaTime) { ms.Add(Time.unscaledDeltaTime * 1000f); yield return null; }
            log($"flight: {first.Squadron} with generated liveries off: {enc?.Members.Count(m => LiveryForge.WornBy(m.Aircraft) != null)} painted, {enc?.Members.Sum(m => Marks(m.Aircraft).Count)} marks; frames: {Frames(ms)}");
            Encounters.DespawnActiveForTest();
            Plugin.GeneratedLiveries.Value = was;
            yield return new WaitForSeconds(1f);
        }
        bool Asked(string arg) => Environment.GetCommandLineArgs().Contains(arg);
        if (!Asked("-noahNoRules")) yield return Rules(log, targetHQ);
        if (Asked("-noahThree")) { yield return Three(log, outDir, orbit, tex, targetHQ, names); names = ""; }
        long before = GC.GetTotalMemory(false);
        if (Asked("-noahTogether"))
        {
            // Every squadron named, at the same moment. Then again, with half the aircraft destroyed while the paint is being mixed.
            foreach (bool cruel in new[] { false, true })
            {
                var all = names.Split(',').Select((n, i) => Encounters.LaunchForTest(Squadrons.Handmade.First(d => (d.Squadron ?? "").IndexOf(n.Trim(), StringComparison.OrdinalIgnoreCase) >= 0), new GlobalPosition(-8000f + 3000f * i, 5000f, 9000f), targetHQ, 200f, keepOthers: true)).Where(e => e != null).ToList();
                var ms = new List<float>(); float at = Time.unscaledTime; int killed = 0;
                while (Time.unscaledTime - at < 20f && all.Any(e => e.Members.Any(m => m.Aircraft != null && !m.Aircraft.disabled && Wanted(e, m) && LiveryForge.WornBy(m.Aircraft) == null)))
                {
                    ms.Add(Time.unscaledDeltaTime * 1000f);
                    if (cruel && killed == 0 && Time.unscaledTime - at > 0.7f)
                        foreach (var e in all)
                            for (int i = 0; i < e.Members.Count; i += 2)
                                if (e.Members[i].Aircraft is { } gone && gone != null) { killed++; if (i % 4 == 0) UnityEngine.Object.Destroy(gone.gameObject); else foreach (var p in gone.partLookup.ToList()) if (p != null) p.ApplyDamage(5000f, 0f, 0f, 0f); }
                    yield return null;
                }
                log($"flight: {all.Count} squadrons together{(cruel ? $", {killed} aircraft destroyed after 0.7 s" : "")}: {all.Sum(e => e.Members.Count(m => LiveryForge.WornBy(m.Aircraft) != null))} of {all.Sum(e => e.Members.Count)} dressed after {Time.unscaledTime - at:0.0} s; frames meanwhile: {Frames(ms)}; held: {LiveryForge.Holdings()}");
                yield return new WaitForSeconds(3f); // what had been destroyed must not be dressed afterwards
                log($"flight: three seconds later: {LiveryForge.Holdings()}");
                Encounters.DespawnActiveForTest();
                yield return new WaitForSeconds(1f);
                LiveryForge.Reset();
            }
            names = "";
        }
        foreach (var name in names.Split(',').Where(n => n != ""))
        {
            var def = Squadrons.Handmade.FirstOrDefault(d => (d.Squadron ?? "").IndexOf(name.Trim(), StringComparison.OrdinalIgnoreCase) >= 0);
            if (def == null)
            {
                var frame = LiveryLab.Find(name);
                if (frame == null) { log("flight: no " + name); continue; }
                def = new SquadronDef { Squadron = "Test " + frame.unitName, Color = "#C8102E", EmblemShape = "shield", Tier = 2, Naming = "classic", Aircraft = new List<string> { AirframeChecklist.Key(frame) }, Members = new List<MemberDef> { new() { Callsign = "Paint 1", Lead = true }, new() { Callsign = "Paint 2" } } };
            }
            var enc = Encounters.LaunchForTest(def, new GlobalPosition(-8000f, 5000f, 9000f), targetHQ, 200f);
            var lead = enc?.Members.FirstOrDefault()?.Aircraft;
            if (lead == null) { log($"flight: {name}: spawn failed"); continue; }
            var beside = AceSpawner.SpawnPlain(lead.definition, targetHQ, lead.GlobalPosition() + lead.transform.right * lead.maxRadius * 4f, lead.transform.rotation, 200f, "Neighbour");
            var frames = new List<float>();
            float t0 = Time.unscaledTime;
            while (Time.unscaledTime - t0 < 25f && enc.Members.Any(m => m.Aircraft != null && !m.Aircraft.disabled && Wanted(enc, m) && LiveryForge.WornBy(m.Aircraft) == null)) { frames.Add(Time.unscaledDeltaTime * 1000f); yield return null; }
            log($"flight: {enc.SquadronName}: {enc.Members.Count(m => LiveryForge.WornBy(m.Aircraft) != null)} of {enc.Members.Count} dressed after {Time.unscaledTime - t0:0.0} s; frames meanwhile: {Frames(frames)}");
            foreach (var m in enc.Members)
                log($"flight:   {m.Callsign}{(m.Lead ? "*" : "")} {m.Aircraft?.definition.unitName}: livery '{Worn(m.Aircraft)}', {Marks(m.Aircraft).Count} mark patches, {(m.Aircraft != null ? LiveryForge.Groups(m.Aircraft).Sum(g => g.GetLODs()[0].renderers.Count(r => r != null && r.name == LiveryForge.MarkName)) : 0)} of them in the full-detail level");
            if (beside != null) log($"flight:   the neighbour: livery '{Worn(beside)}', {Marks(beside).Count} mark patches");
            log("flight: held: " + LiveryForge.Holdings());
            if (enc.Members.All(m => m.Aircraft == null || !Wanted(enc, m))) { yield return new WaitForSeconds(4f); foreach (var m in enc.Members) log($"flight:   {m.Callsign}: with its own paint, '{Worn(m.Aircraft)}', {Marks(m.Aircraft).Count} marks"); }
            string file = string.Concat(enc.SquadronName.Split(System.IO.Path.GetInvalidFileNameChars())).Replace(' ', '-');
            float r = Mathf.Clamp(lead.maxRadius, 5f, 40f);
            var shown = enc.Members.Select(m => m.Aircraft).Where(a => a != null).GroupBy(a => a.definition).Select(g => g.First()).ToList();
            foreach (var a in shown)
                foreach (var (what, dir, away) in new[] { ("left", new Vector3(-1f, 0.12f, 0.1f), 2.1f), ("right", new Vector3(1f, 0.12f, 0.1f), 2.1f), ("quarter", new Vector3(-0.7f, 0.45f, 0.6f), 2.3f) })
                { orbit.Target = a; orbit.Offset = dir.normalized * Mathf.Clamp(a.maxRadius, 5f, 40f) * away; yield return Photo(orbit, tex, $"{outDir}/flight-{file}-{AirframeChecklist.Key(a.definition)}-{what}.jpg"); }
            orbit.Target = lead;
            foreach (var (what, away) in new[] { ("flight", 9f), ("far", 30f) }) { orbit.Offset = new Vector3(-0.8f, 0.4f, 0.5f).normalized * r * away; yield return Photo(orbit, tex, $"{outDir}/flight-{file}-{what}.jpg"); log($"flight: {what}, {r * away:0} m: {Marks(lead).Count(x => x.GetComponent<Renderer>().isVisible)} of {Marks(lead).Count} patches drawn"); }
            if (beside != null) { orbit.Target = beside; orbit.Offset = new Vector3(-0.3f, 0.5f, 0.9f).normalized * r * 6f; yield return Photo(orbit, tex, $"{outDir}/flight-{file}-neighbour.jpg"); }
            // Break the leader up: the marks go with their parts.
            var marked = Marks(lead);
            var parts = marked.Select(x => x.GetComponentInParent<UnitPart>()).Where(p => p != null).Distinct().ToList();
            int attached = marked.Count(x => x != null && x.transform.parent.GetComponent<MeshRenderer>() != null);
            var victim = parts.FirstOrDefault(p => p.name.ToLowerInvariant().Contains("tail") || p.name.ToLowerInvariant().Contains("stab") || p.name.ToLowerInvariant().Contains("fin")) ?? parts.FirstOrDefault(p => p != lead.partLookup[0]);
            if (victim != null)
            {
                orbit.Target = lead; orbit.Offset = new Vector3(-0.9f, 0.3f, -0.3f).normalized * r * 2.5f;
                victim.ApplyDamage(60f, 0f, 0f, 0f);
                lead.BreakPart(victim.id, victim.rb != null ? victim.rb.velocity : Vector3.zero, victim.transform.position - lead.transform.position);
                yield return new WaitForSeconds(0.25f);
                log($"flight: broke off {victim.name}: {marked.Count(x => x != null && x.transform.parent != null)} of {attached} patches still sit on their skin; {marked.Count(x => x != null && x.GetComponentInParent<UnitPart>() == victim)} went with it");
                yield return Photo(orbit, tex, $"{outDir}/flight-{file}-broken.jpg");
            }
            if (beside != null) UnityEngine.Object.Destroy(beside.gameObject);
            Encounters.DespawnActiveForTest();
            yield return new WaitForSeconds(0.5f);
        }
        // Many in a row, some removed while their paint is still being mixed.
        var any = Asked("-noahTogether") ? null : Squadrons.Handmade.FirstOrDefault(d => d.Livery == null && d.LiveryStyle != null);
        for (int i = 0; i < 6 && any != null; i++)
        {
            Encounters.LaunchForTest(any, new GlobalPosition(-8000f, 5000f, 9000f), targetHQ, 200f);
            yield return new WaitForSeconds(i % 2 == 0 ? 0.4f : 2.5f);
            Encounters.DespawnActiveForTest();
            yield return null;
        }
        yield return new WaitForSeconds(1.5f);
        log("flight: after six more squadrons came and went: " + LiveryForge.Holdings());
        LiveryForge.Reset();
        yield return new WaitForSeconds(0.5f);
        yield return Resources.UnloadUnusedAssets();
        log($"flight: after a mission reset: {LiveryForge.Holdings()}; meshes left {Resources.FindObjectsOfTypeAll<Mesh>().Count(m => m.name == LiveryForge.MarkName)}, materials {Resources.FindObjectsOfTypeAll<Material>().Count(m => m.name == LiveryForge.MarkName)}, textures {Resources.FindObjectsOfTypeAll<Texture2D>().Count(t => t.name.EndsWith(" marks") || t.name.Contains(" livery ("))}; managed memory {(GC.GetTotalMemory(true) - before) / 1048576} MB more than at the start");
        UnityEngine.Object.Destroy(tex);
    }

    /// <summary>
    /// -noahThree, with an aircraft for its name: three made-up squadrons on it at once, photographed together and
    /// apart. Then one of them loses a pilot, is remembered, and comes back on another aircraft: paint and numbers must hold.
    /// </summary>
    private static IEnumerator Three(Action<string> log, string outDir, OrbitCamera orbit, Texture2D tex, FactionHQ targetHQ, string names)
    {
        var jets = names.Split(',').Select(LiveryLab.Find).ToArray();
        SquadronDef Make(string name, string colour) => new() { Squadron = name, Color = colour, Tier = 2, Naming = "classic", Aircraft = new List<string> { AirframeChecklist.Key(jets[0]) }, Members = Enumerable.Range(0, 4).Select(_ => new MemberDef()).ToList() };
        List<ActiveEncounter> Launch() => new[] { Make("Winter Tide", "#3F7FBF"), Make("Hollow Crown", "#C8602E"), Make("Ninth Ember", "#8E44AD") }.Select((d, i) => Encounters.LaunchForTest(d, new GlobalPosition(-8000f + 55f * i, 5000f, 9000f), targetHQ, 200f, keepOthers: true)).ToList();
        var all = Launch();
        IEnumerator Dressed(List<ActiveEncounter> encs) { for (float t = 0f; t < 40f && encs.Any(e => e.Members.Any(m => m.Aircraft != null && !m.Aircraft.disabled && LiveryForge.WornBy(m.Aircraft) == null)); t += Time.unscaledDeltaTime) yield return null; }
        yield return Dressed(all);
        // Once more with the paint ready, so that they are photographed before they part.
        Encounters.DespawnActiveForTest();
        yield return null;
        all = Launch();
        yield return Dressed(all);
        float r = Mathf.Clamp(all[1].Members[0].Aircraft.maxRadius, 5f, 40f);
        foreach (var (what, off) in new[] { ("side", new Vector3(-0.9f, 0.35f, -0.1f)), ("behind", new Vector3(0.1f, 0.35f, -0.95f)), ("above", new Vector3(-0.2f, 0.95f, 0.2f)) })
        { orbit.Target = all[1].Members[0].Aircraft; orbit.Offset = off.normalized * 120f; yield return Photo(orbit, tex, $"{outDir}/three-{what}.jpg"); }
        foreach (var e in all)
        {
            var d = LiveryForge.WornBy(e.Members[0].Aircraft);
            log($"three: {e.SquadronName}: {d?.Recipe.Style.Name}, crest {(object)d?.Recipe.Crest ?? e.Shape}, leader {d?.LeaderMark}; {string.Join(", ", e.Members.Select(m => m.Callsign + "=" + LiveryForge.NumbersOf(e)[m.Callsign ?? ""]))}");
            foreach (int i in new[] { 0, 1 }) foreach (var (what, away) in new[] { ("near", 2.6f), ("mid", 9f) })
            { orbit.Target = e.Members[i].Aircraft; orbit.Offset = new Vector3(-0.85f, 0.42f, 0.4f).normalized * r * away; yield return Photo(orbit, tex, $"{outDir}/three-{e.SquadronName.Replace(' ', '-')}-{i}-{what}.jpg"); }
        }
        var back = all[1];
        string look = LiveryForge.RecipeFor(back).ToSpec().ToJson().ToString();
        var numbers = LiveryForge.NumbersOf(back);
        var crest = back.Emblem;
        float chance = Plugin.RivalReturnChance.Value;
        back.Members[1].Alive = false;
        Rivals._testing = true; Rivals.OnEnd(back, "withdraw"); Rivals._testing = false;
        Encounters.DespawnActiveForTest();
        yield return new WaitForSeconds(1f);
        LiveryForge.Reset();
        Plugin.RivalReturnChance.Value = 1f;
        var def = Rivals.TryReturn(back.Side);
        Plugin.RivalReturnChance.Value = chance;
        if (def?.Squadron != back.SquadronName) { log($"three: WRONG: {def?.Squadron ?? "nobody"} came back"); yield break; }
        def.Aircraft = new List<string> { AirframeChecklist.Key(jets[jets.Length - 1]) };
        def.Members.Reverse(1, def.Members.Count - 1);
        var again = Encounters.LaunchForTest(def, new GlobalPosition(-8000f, 5000f, 9000f), targetHQ, 200f);
        yield return Dressed(new List<ActiveEncounter> { again });
        var now = LiveryForge.NumbersOf(again);
        bool same = LiveryForge.RecipeFor(again).ToSpec().ToJson().ToString() == look, kept = again.Members.Where(m => numbers.ContainsKey(m.Callsign ?? "")).All(m => now[m.Callsign] == numbers[m.Callsign]);
        log($"three: {(same && kept && again.Emblem == crest ? "ok" : "WRONG")}: {again.SquadronName} back on {again.Members[0].Aircraft?.definition.unitName}: same look {same}, same crest {again.Emblem == crest}, pilots keep their numbers {kept}: {string.Join(", ", numbers.Select(x => x.Key + "=" + x.Value))} then {string.Join(", ", now.Select(x => x.Key + "=" + x.Value))}");
        if (!same) log("three: was " + look.Replace("\r\n", "") + " now " + LiveryForge.RecipeFor(again).ToSpec().ToJson().ToString().Replace("\r\n", ""));
        if (again.Emblem != crest) log($"three: crest was {back.Shape} {back.Colour} {back.Side}, now {again.Shape} {again.Colour} {again.Side}");
        r = Mathf.Clamp(again.Members[0].Aircraft.maxRadius, 5f, 40f);
        orbit.Target = again.Members[0].Aircraft; orbit.Offset = new Vector3(-0.85f, 0.42f, 0.4f).normalized * r * 2.6f; yield return Photo(orbit, tex, $"{outDir}/three-returned.jpg");
        // The leader falls: nobody is repainted.
        string Coat(AceMember m) => Worn(m.Aircraft) + Marks(m.Aircraft).Count;
        var others = again.Members.Skip(1).Select(Coat).ToList();
        foreach (var p in again.Members[0].Aircraft.partLookup.ToList()) if (p != null) p.ApplyDamage(5000f, 0f, 0f, 0f);
        yield return new WaitForSeconds(4f);
        log($"three: {(again.Members.Skip(1).Select(Coat).SequenceEqual(others) ? "ok" : "WRONG")}: the leader shot down: the others' paint and marks are as they were");
        Encounters.DespawnActiveForTest();
        Rivals.Forget(back.SquadronName);
    }

    private static bool Wanted(ActiveEncounter enc, AceMember m) => LiveryForge.Wanted(enc, m, m.Aircraft.definition);

    /// <summary>Whose word counts: liveries the author chose, Workshop ones that are missing, the old and the new way to ask.</summary>
    private static IEnumerator Rules(Action<string> log, FactionHQ targetHQ)
    {
        var jet = LiveryLab.Find("Revoker");
        string key = AirframeChecklist.Key(jet);
        SquadronDef Make(string livery, string own, string style, string generated)
        {
            JToken J(string s) => s == null ? null : JToken.Parse(s);
            return new SquadronDef { Squadron = "Rule", Color = "#C8102E", EmblemShape = "shield", Tier = 2, Naming = "classic", LiveryStyle = style, Livery = J(livery), GeneratedLiveryRaw = J(generated), Aircraft = new List<string> { key },
                Members = new List<MemberDef> { new() { Callsign = "Rule 1", Lead = true, Livery = J(own) }, new() { Callsign = "Rule 2" } } };
        }
        var cases = new (string what, SquadronDef def, string want)[]
        {
            ("nothing said", Make(null, null, null, null), "painted, painted"),
            ("squadron livery", Make("{\"builtin\":0}", null, null, null), "left, left"),
            ("one pilot's livery", Make(null, "{\"builtin\":1}", null, null), "left, painted"),
            ("livery for another jet only", Make("{\"aircraft\":\"UCAV1\",\"builtin\":0}", null, null, null), "left, left"),
            ("missing Workshop livery", Make("{\"workshop\":\"1\"}", null, null, null), "left, left"),
            ("missing Workshop livery, generatedLivery given", Make("{\"workshop\":\"1\"}", null, null, "{\"style\":\"racer\"}"), "painted, painted"),
            ("squadron livery, generatedLivery given", Make("{\"builtin\":0}", null, null, "{\"style\":\"racer\"}"), "left, left"),
            ("liveryStyle", Make(null, null, "boss", null), "painted, painted"),
            ("both", Make(null, null, "boss", "{\"style\":\"ace\",\"emblem\":{\"placement\":\"wings\",\"sides\":\"left\"},\"numbers\":{\"format\":\"A-00\",\"start\":40}}"), "painted, painted"),
        };
        foreach (var (what, def, want) in cases)
        {
            var enc = Encounters.LaunchForTest(def, new GlobalPosition(-8000f, 5000f, 9000f), targetHQ, 200f);
            if (enc == null) { log("rule: no spawn"); continue; }
            for (float t = 0f; t < 6f && enc.Members.Any(m => m.Aircraft != null && Wanted(enc, m) && LiveryForge.WornBy(m.Aircraft) == null); t += Time.unscaledDeltaTime) yield return null;
            if (!enc.Members.Any(m => Wanted(enc, m))) yield return new WaitForSeconds(1.6f);
            string got = string.Join(", ", enc.Members.Select(m => LiveryForge.WornBy(m.Aircraft) != null ? "painted" : "left"));
            var d = enc.Members.Select(m => LiveryForge.WornBy(m.Aircraft)).FirstOrDefault(x => x != null);
            log($"rule: {(got == want ? "ok" : "WRONG")}: {what}: {got}{(d != null ? $"; {d.Recipe.Style.Name}, {string.Join(" ", d.AllSpots().Select(x => x.mark + "@" + x.spot.Id))}, {d.Recipe.Write(d.Recipe.NumberAll(enc.Members.Select(m => m.Callsign).ToList(), null)[enc.Members[0].Callsign])}" : "")}; {Worn(enc.Members[0].Aircraft)}");
            Encounters.DespawnActiveForTest();
            yield return null;
        }
        // The same whatever the order they come in, the game's random numbers, or who paints.
        var a = LiveryRecipe.For("Rule", Color.red, null, null); UnityEngine.Random.InitState(5);
        var b = LiveryRecipe.For("Rule", Color.red, null, null);
        var n1 = a.NumberAll(new[] { "Fox", "Bear", "Elk" }, null); var n2 = b.NumberAll(new[] { "Elk", "Fox" }, null, n1); // as a rival remembers them, and as the host sends them
        log($"rule: {(a.Print == b.Print && n1["Fox"] == n2["Fox"] && n1["Elk"] == n2["Elk"] ? "ok" : "WRONG")}: same design and numbers again: Fox {n1["Fox"]}/{n2["Fox"]}, Elk {n1["Elk"]}/{n2["Elk"]}; Copper IV is {LiveryRecipe.NumberIn("Copper IV")}, Leviathan One {LiveryRecipe.NumberIn("Leviathan One")}, Saber 12 {LiveryRecipe.NumberIn("Saber 12")}");
        var said = new List<string>();
        LiverySpec.Read(JToken.Parse("{\"style\":\"plaid\",\"palette\":{\"primary\":\"blurple\"},\"emblem\":{\"placement\":\"roof\",\"scale\":9},\"numbers\":{\"format\":\"##\"},\"colour\":1,\"individualVariation\":\"lots\"}"), said);
        foreach (var line in said) log("rule: checker says: " + line);
        LiveryAirframe frame = null;
        yield return LiveryForge.GetAirframe(jet, x => frame = x);
        ulong Sum() { var d = LiveryDesign.Build(frame, a, LiveryGlyphs.TestCard(), new(), new[] { "Fox" }); var at = d.Draw(new[] { new LiveryPilot { Callsign = "Fox", Number = 7, Lead = true } }); ulong h = 14695981039346656037UL; void Add(byte x) { h ^= x; h *= 1099511628211UL; } foreach (var p in d.Skin) Add(p); foreach (var p in at.Image.Px) { Add(p.r); Add(p.a); } foreach (var p in d.For(at, new LiveryPilot { Callsign = "Fox", Number = 7, Lead = true })) foreach (var v in p.Vertices) Add((byte)(v.x * 1000f)); return h; }
        var job = System.Threading.Tasks.Task.Run(() => (Sum(), Sum()));
        while (!job.IsCompleted) yield return null;
        log(job.IsFaulted ? "rule: WRONG: " + job.Exception.GetBaseException() : $"rule: {(job.Result.Item1 == job.Result.Item2 ? "ok" : "WRONG")}: painted twice, pixel for pixel: {job.Result.Item1:x16} {job.Result.Item2:x16}");
    }

    private static string Frames(List<float> ms)
    {
        if (ms.Count == 0) return "none";
        var o = ms.OrderBy(x => x).ToList();
        return $"{ms.Count}, middle {o[o.Count / 2]:0.0} ms, 95th {o[(int)(o.Count * 0.95f)]:0.0} ms, longest {o[o.Count - 1]:0.0} ms";
    }

    private static List<GameObject> Marks(Aircraft a) => a == null ? new() : LiveryMap.AllRenderers(a).Where(r => r != null && r.name == LiveryForge.MarkName).Select(r => r.gameObject).ToList();

    private static string Worn(Aircraft a)
    {
        if (a == null) return "-";
        return string.Join("/", LiveryMap.AllRenderers(a).SelectMany(r => r.sharedMaterials).Where(m => m != null && m.HasProperty("_Livery")).Select(m => m.GetTexture("_Livery")?.name ?? "none").GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} x{g.Count()}"));
    }

    private static IEnumerator Photo(OrbitCamera orbit, Texture2D tex, string file)
    {
        for (int f = 0; f < 10; f++)
        {
            foreach (var canvas in UnityEngine.Object.FindObjectsOfType<Canvas>())
                if (canvas != null && canvas.isRootCanvas) canvas.enabled = false;
            var cam = SceneSingleton<CameraStateManager>.i;
            if (cam != null && cam.currentState != orbit) cam.SwitchState(orbit);
            yield return null;
        }
        yield return new WaitForEndOfFrame();
        if (tex.width != Screen.width || tex.height != Screen.height) tex.Reinitialize(Screen.width, Screen.height);
        tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0, false);
        tex.Apply(false);
        System.IO.File.WriteAllBytes(file, tex.EncodeToJPG(90));
    }

    /// <summary>Holds the camera at an offset in the aircraft's own frame, looking at it.</summary>
    internal sealed class OrbitCamera : CameraBaseState
    {
        public Aircraft Target;
        public Vector3 Offset;

        public override void EnterState(CameraStateManager cam)
        {
            CameraStateManager.cameraMode = CameraMode.free; // no 3D cockpit HUD in the picture
            cam.cameraPivot.SetParent(Datum.origin);
            cam.transform.SetParent(cam.cameraPivot);
            cam.transform.localPosition = Vector3.zero;
            cam.mainCamera.nearClipPlane = 0.3f;
        }

        public override void LeaveState(CameraStateManager cam) { }

        public override void FixedUpdateState(CameraStateManager cam) { }
        public override void ChangeState(CameraStateManager cam) { } // the switch-view key: this camera ignores it

        public override void UpdateState(CameraStateManager cam)
        {
            if (Target == null) return;
            Vector3 world = Target.transform.TransformDirection(Offset);
            cam.cameraPivot.localPosition = (Target.transform.position + world).ToGlobalPosition().AsVector3();
            cam.transform.localPosition = Vector3.zero;
            cam.transform.rotation = Quaternion.LookRotation(-world.normalized, Target.transform.up);
            cam.mainCamera.fieldOfView = 50f;
        }
    }
}
