using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace NOAcesHigh;

/// <summary>
/// Generated liveries (GeneratedLiveries): paint, crest and numbers for a squadron without a livery of its own.
///
/// The aircraft's shape is read once from its prefab and kept on disk (LiveryAirframe). A squadron's look (LiveryRecipe)
/// is painted onto that shape on a worker thread (LiveryDesign): the base coat goes into one texture for the game's own
/// livery slot, and the crest and numbers are thin patches of the aircraft's own skin that move, and fall off, with the
/// part they are on. Nothing the game owns is changed: the game gives every aircraft its own materials, and only an ace's
/// are touched.
///
/// Every player makes the same livery from the squadron's name, colour, emblem and callsigns, which are already shared;
/// nothing is sent. An aircraft spawns at once in the game's paint and is dressed when its livery is ready.
/// </summary>
internal static class LiveryForge
{
    private static readonly int LiveryId = Shader.PropertyToID("_Livery"), BaseId = Shader.PropertyToID("_Basecolor"), GlossId = Shader.PropertyToID("_Glossiness");
    internal const string MarkName = "NOAH mark";
    private const int KeepAirframes = 6, KeepDesigns = 10;

    /// <summary>A design with its Unity objects.</summary>
    private sealed class Made
    {
        public LiveryDesign Design;
        public HashSet<string> SkinNames;
        public Texture2D Skin;
        public readonly List<(LiveryAtlas atlas, Texture2D texture, Material material)> Sheets = new();
        public readonly Dictionary<string, List<(LiveryPatch patch, Mesh mesh)>> Meshes = new(); // by pilot
        public readonly HashSet<Aircraft> Wearing = new();
        public float LastUsed;
        public bool Busy, Failed;
    }

    private static readonly Dictionary<Aircraft, Made> Dressed = new();
    private static readonly HashSet<Aircraft> Seen = new();
    private static readonly HashSet<Aircraft> Done = new(); // dressed, or nothing to be done about it
    private static readonly Dictionary<string, Made> Designs = new();
    private static readonly Dictionary<string, LiveryAirframe> Airframes = new();
    private static readonly List<string> AirframeOrder = new(); // least recently used first
    private static readonly HashSet<string> Reading = new();
    private static readonly HashSet<string> Unreadable = new();
    private static readonly SemaphoreSlim Gate = new(1); // one heavy job at a time
    private static int _epoch; // goes up on a mission reset: work begun before it is thrown away
    private static float _nextScan;

    internal static void Reset()
    {
        _epoch++;
        Seen.Clear();
        Done.Clear();
        Dressed.Clear();
        foreach (var m in Designs.Values) Free(m);
        Designs.Clear();
        Reading.Clear();
        Unreadable.Clear(); // a mod may have been put right
    }

    private static void Free(Made m)
    {
        if (m.Skin != null) UnityEngine.Object.Destroy(m.Skin);
        foreach (var s in m.Sheets) { UnityEngine.Object.Destroy(s.texture); UnityEngine.Object.Destroy(s.material); }
        foreach (var x in m.Meshes.Values.SelectMany(x => x)) UnityEngine.Object.Destroy(x.mesh);
        m.Sheets.Clear(); m.Meshes.Clear(); m.Skin = null;
    }

    /// <summary>What is held at the moment, for the tests.</summary>
    internal static string Holdings()
    {
        long tex = Designs.Values.Sum(m => (m.Skin != null ? (long)m.Skin.width * m.Skin.height * 2 / 3 : 0) + m.Sheets.Sum(s => (long)s.texture.width * s.texture.height * 16 / 3));
        return $"{Designs.Count} design(s), {Dressed.Count(d => d.Key != null)} aircraft dressed, {Designs.Values.Sum(m => m.Sheets.Count)} mark sheet(s), {Designs.Values.Sum(m => m.Meshes.Values.Sum(x => x.Count))} mark mesh(es), " +
               $"{tex / 1048576} MB of textures, {Airframes.Count} aircraft shape(s) in memory";
    }

    /// <summary>Once a second: aces of the live encounters (host) or their copies (client) that have not been looked at yet.</summary>
    internal static void Tick()
    {
        if (!Plugin.GeneratedLiveries.Value || Time.unscaledTime < _nextScan) return;
        _nextScan = Time.unscaledTime + 1f;
        var flights = Encounters.Live.ToList();
        if (flights.Count == 0) flights.AddRange(NetSync.AllMirrors);
        foreach (var enc in flights)
            foreach (var m in enc.Members.ToList())
            {
                var a = m.Aircraft;
                if (a == null || a.disabled || a.definition == null || !Seen.Add(a)) continue;
                if (!Wanted(enc, m, a.definition)) continue;
                Plugin.Instance.StartCoroutine(DressThenNote(a, enc, m));
            }
        Prune();
    }

    private static IEnumerator DressThenNote(Aircraft a, ActiveEncounter enc, AceMember m)
    {
        int epoch = _epoch;
        yield return Dress(a, enc, m);
        if (epoch == _epoch && a != null) Done.Add(a);
    }

    /// <summary>Whether some of a squadron's aircraft still wait for their paint.</summary>
    internal static bool Painting(ActiveEncounter enc) =>
        Plugin.GeneratedLiveries.Value && enc.Members.Any(m => m.Alive && m.Aircraft != null && !m.Aircraft.disabled && !Done.Contains(m.Aircraft) && Wanted(enc, m, m.Aircraft.definition));

    /// <summary>
    /// Whether this ace gets a generated livery. A livery the author chose is never painted over: neither the pilot's own
    /// nor the squadron's. If the file also has a "generatedLivery", that covers what the chosen ones do not: jets with
    /// no entry, and Workshop liveries that are not installed.
    /// </summary>
    internal static bool Wanted(ActiveEncounter enc, AceMember m, AircraftDefinition jet)
    {
        if (enc.Def is { NotHere: true }) return false; // a host's squadron file we lack: it may well have a livery of its own
        var own = m.Def?.Livery ?? enc.Def?.Members?.FirstOrDefault(x => x != null && x.Callsign == m.Callsign)?.Livery;
        if (own == null && enc.Def?.Livery == null) return true;
        if (enc.Def?.GeneratedLivery == null) return false;
        var entry = Liveries.For(own, jet) ?? Liveries.For(enc.Def.Livery, jet);
        if (entry == null) return true;
        if (!entry.TryGetValue("workshop", out var ws)) return false;
        Liveries.WorkshopAircraft(ws.ToString(), out bool installed);
        return !installed;
    }

    // ---- shapes ----------------------------------------------------------------------------------------------

    /// <summary>An aircraft type's shape: from memory, from disk, or read from its prefab now. Null if it has no skin to work on.</summary>
    internal static IEnumerator GetAirframe(AircraftDefinition def, Action<LiveryAirframe> done, Action<string> log = null, bool fresh = false)
    {
        log ??= _ => { };
        string jet = AirframeChecklist.Key(def), print = LiverySurface.Print(def.unitPrefab), key = jet + "-" + print;
        while (Reading.Contains(key)) yield return null;
        if (Unreadable.Contains(key)) { done(null); yield break; }
        if (fresh) Airframes.Remove(key);
        if (Airframes.TryGetValue(key, out var known)) { AirframeOrder.Remove(key); AirframeOrder.Add(key); done(known); yield break; }
        Reading.Add(key);
        string path = LiveryAirframe.PathFor(jet, print);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        LiveryAirframe got = null;
        if (!fresh)
        {
            var load = Task.Run(() => { try { return LiveryAirframe.Load(path); } catch (Exception ex) { Plugin.Log.LogInfo($"Livery shape {path}: {ex.Message}; reading the aircraft again."); return null; } });
            while (!load.IsCompleted) yield return null;
            got = load.Result;
            if (got != null) log($"{def.unitName}: shape from disk in {clock.ElapsedMilliseconds} ms");
        }
        if (got == null)
        {
            LiverySurface surface = null;
            int problems = 0;
            yield return LiverySurface.Read(def.unitPrefab, s => surface = s, line => { problems++; log(line); });
            long read = clock.ElapsedMilliseconds;
            // The unpainted skin has the panel lines without the stock livery's insignia.
            byte[] detail = null;
            int size = 0;
            Texture source = surface == null || surface.FixedPaint ? null : BareSkin(def.unitPrefab);
            if (source != null)
            {
                size = Mathf.Clamp(Mathf.ClosestPowerOfTwo(source.width), 512, 2048);
                Color32[] px = null;
                yield return ReadBack(source, size, size, p => px = p);
                if (px != null) { var job = Task.Run(() => LiveryPaint.Detail(px, size)); while (!job.IsCompleted) yield return null; if (!job.IsFaulted) detail = job.Result; }
            }
            if (surface != null)
            {
                got = new LiveryAirframe { Surface = surface, Detail = detail, DetailSize = size };
                var a = got;
                var job = Task.Run(() =>
                {
                    Gate.Wait();
                    try { a.Surface.Classify(); } finally { Gate.Release(); }
                    try { a.Save(path); } catch (Exception ex) { Plugin.Log.LogInfo($"Livery shape: could not save {path}: {ex.Message}"); }
                });
                while (!job.IsCompleted) yield return null;
                if (job.IsFaulted) { Plugin.Log.LogWarning($"Generated livery: could not work out the shape of {def.unitName}: {job.Exception.GetBaseException().Message}"); got = null; }
                else Plugin.Log.LogInfo($"Generated livery: read the shape of {def.unitName} ({surface.Skin.Count} triangles{(surface.FixedPaint ? "; its paint is fixed, so it gets marks only" : "")}{(problems > 0 ? $", {problems} meshes could not be read" : "")}) in {read} + {clock.ElapsedMilliseconds - read} ms; saved for next time.");
            }
            else Plugin.Log.LogInfo($"Generated livery: {def.unitName} has no skin that can be read; it keeps its own paint.");
        }
        Reading.Remove(key);
        if (got == null) Unreadable.Add(key);
        else
        {
            Airframes[key] = got;
            AirframeOrder.Remove(key); AirframeOrder.Add(key);
            while (AirframeOrder.Count > KeepAirframes) { Airframes.Remove(AirframeOrder[0]); AirframeOrder.RemoveAt(0); }
        }
        done(got);
    }

    private static Texture BareSkin(GameObject prefab)
    {
        var mats = LiverySurface.Shown(prefab).Where(x => x.Item2).SelectMany(x => x.Item1.sharedMaterials).Where(m => m != null && m.HasProperty(LiveryId)).ToList();
        return mats.Where(m => m.HasProperty(BaseId)).Select(m => m.GetTexture(BaseId)).FirstOrDefault(t => t != null && t.width >= 512)
            ?? mats.Select(m => m.GetTexture(LiveryId)).FirstOrDefault(t => t != null);
    }

    /// <summary>A texture's pixels at the given size, without holding up the frame (compressed and unreadable textures too).</summary>
    internal static IEnumerator ReadBack(Texture source, int w, int h, Action<Color32[]> done)
    {
        var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Graphics.Blit(source, rt);
        var req = AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32);
        while (!req.done) yield return null;
        RenderTexture.ReleaseTemporary(rt);
        done(req.hasError ? null : req.GetData<Color32>().ToArray());
    }

    /// <summary>The emblem as a picture in memory: one frame of an animated one, at a sensible size.</summary>
    internal static IEnumerator ReadCrest(Emblem emblem, Action<LiveryImage> done)
    {
        // Generated emblems are painted in the background: wait for the real one, not the placeholder.
        for (float t = 0f; emblem != null && (emblem.FrameAt(0f)?.width ?? 0) < 64 && t < 6f; t += Time.unscaledDeltaTime) yield return null;
        var tex = emblem?.FrameAt(0f);
        if (tex == null || tex.width <= 8) { done(null); yield break; }
        float k = 512f / Mathf.Max(tex.width, tex.height);
        int w = Mathf.Max(16, Mathf.RoundToInt(tex.width * k)), h = Mathf.Max(16, Mathf.RoundToInt(tex.height * k));
        Color32[] px = null;
        yield return ReadBack(tex, w, h, p => px = p);
        done(px == null ? null : new LiveryImage(w, h, px));
    }

    // ---- dressing an aircraft ----------------------------------------------------------------------------------

    internal static LiveryRecipe RecipeFor(ActiveEncounter enc)
    {
        var look = LiveryLooks.For(enc);
        var r = LiveryRecipe.For(enc.SquadronName, enc.Colour, enc.Def?.LiveryStyle, look, written: Written(enc.Def));
        if (enc.Def?.LoadedEmblem != null) r.Wearing(enc.Def.EmblemFile);
        return enc.Def?.LoadedEmblem == null && (enc.Shape == EmblemShape.Composed || look?.Crest != null) ? r.WithCrest(look) : r;
    }

    /// <summary>Whether a squadron has a roster somebody wrote.</summary>
    internal static bool Written(SquadronDef def) => def is { Handmade: true } && def.Members?.Any(x => !string.IsNullOrWhiteSpace(x?.Callsign)) == true;

    /// <summary>Numbers that are not worked out: given in the file, sent by the host, or worn before by a pilot who is back.</summary>
    internal static Dictionary<string, int> KnownNumbers(ActiveEncounter enc)
    {
        if (enc.FromHost && enc.Numbers is { Count: > 0 }) return enc.Numbers;
        var known = enc.FromHost || LiveryLooks.For(enc)?.NumberStart != null ? new Dictionary<string, int>() : Rivals.NumbersOf(enc.SquadronName);
        foreach (var m in enc.Def?.Members ?? new List<MemberDef>()) if (m?.Number is { } n && !string.IsNullOrWhiteSpace(m.Callsign)) known[m.Callsign] = n;
        return known;
    }

    /// <summary>Everybody's number, by callsign.</summary>
    internal static Dictionary<string, int> NumbersOf(ActiveEncounter enc, LiveryRecipe recipe = null)
    {
        var roster = Written(enc.Def) ? enc.Def.Members.Where(x => !string.IsNullOrWhiteSpace(x?.Callsign)).Select(x => x.Callsign).ToList() : null;
        return (recipe ?? RecipeFor(enc)).NumberAll(enc.Members.Select(m => m.Callsign ?? "").ToList(), roster, KnownNumbers(enc));
    }

    private static List<LiveryPilot> Pilots(ActiveEncounter enc, LiveryRecipe recipe)
    {
        var numbers = NumbersOf(enc, recipe);
        return enc.Members.Select(m => new LiveryPilot { Callsign = m.Callsign ?? "", Number = numbers[m.Callsign ?? ""], Lead = m.Lead }).ToList();
    }

    private static IEnumerator Dress(Aircraft a, ActiveEncounter enc, AceMember m)
    {
        int epoch = _epoch;
        bool Gone() => epoch != _epoch || a == null || a.disabled;
        // The game puts its own livery on first; the flight's other pilots join in the same moments.
        float waited = 0f;
        var behaviour = a.GetComponentInChildren<LiveryBehaviour>(true);
        while (!Gone() && waited < 15f && (behaviour != null && behaviour.IsLoading || !enc.Announced && waited < 4f && enc.PendingSpawns.Count > 0)) { waited += Time.unscaledDeltaTime; yield return null; }
        if (Gone()) yield break;

        LiveryAirframe airframe = null;
        yield return GetAirframe(a.definition, x => airframe = x);
        if (Gone() || airframe == null) yield break;

        var recipe = RecipeFor(enc);
        string key = $"{AirframeChecklist.Key(a.definition)}|{airframe.Surface.Fingerprint}|{recipe.Print}|{(enc.Emblem != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(enc.Emblem) : 0)}|{LiveryProfiles.Revision}";
        if (!Designs.TryGetValue(key, out var made))
        {
            Designs[key] = made = new Made { Busy = true };
            made.LastUsed = Time.unscaledTime;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            LiveryImage crest = null;
            yield return ReadCrest(enc.Emblem, x => crest = x);
            var profiles = LiveryProfiles.For(AirframeChecklist.Key(a != null ? a.definition : m.Aircraft?.definition));
            var callsigns = enc.Members.Select(x => x.Callsign ?? "").ToList();
            var job = Task.Run(() => { Gate.Wait(); try { return LiveryDesign.Build(airframe, recipe, crest, profiles, callsigns); } finally { Gate.Release(); } });
            while (!job.IsCompleted) yield return null;
            made.Busy = false;
            if (epoch != _epoch) yield break;
            if (job.IsFaulted) { made.Failed = true; Plugin.Log.LogWarning($"Generated livery for {enc.SquadronName} failed: {job.Exception.GetBaseException()}"); yield break; }
            made.Design = job.Result;
            var upload = System.Diagnostics.Stopwatch.StartNew();
            if (made.Design.Skin != null)
            {
                made.Skin = LiveryImage.Upload(made.Design.Skin, made.Design.SkinSize, made.Design.SkinSize, $"{enc.SquadronName} livery ({recipe.Style.Name})");
                made.Design.Skin = null;
            }
            foreach (var w in made.Design.Warnings) Plugin.Log.LogWarning("Livery profile: " + w);
            if (made.Design.Surface.Barred(out string barred) > 0.4f) Plugin.Log.LogWarning($"Generated livery: much of the skin is kept free of marks on {AirframeChecklist.Key(a != null ? a.definition : m.Aircraft?.definition)}: {barred}");
            Plugin.Log.LogInfo($"Generated livery: {enc.SquadronName}, {recipe.Style.Name}, on {(a != null ? a.definition.unitName : "?")}: {clock.ElapsedMilliseconds} ms in the background (paint {made.Design.PaintMs}, marks {made.Design.PlaceMs}), {upload.ElapsedMilliseconds} ms to upload. " +
                               string.Join("; ", made.Design.Report.Select(v => $"{v.Id}: {(v.Placed ? "" : "left out, ")}{v.Why}")));
        }
        while (made.Busy) { if (epoch != _epoch) yield break; yield return null; }
        if (Gone() || made.Failed || made.Design == null) yield break;

        // The sheet with this pilot's number: the flight's, or a new one for somebody who joined later.
        var pilots = Pilots(enc, recipe);
        var pilot = pilots.FirstOrDefault(p => p.Callsign == (m.Callsign ?? ""));
        (LiveryAtlas atlas, Texture2D texture, Material material) sheet = made.Sheets.FirstOrDefault(s => s.atlas.Cells.ContainsKey(pilot.Callsign ?? ""));
        if (sheet.atlas == null)
        {
            made.Busy = true;
            var missing = pilots.Where(p => made.Sheets.All(s => !s.atlas.Cells.ContainsKey(p.Callsign))).ToList();
            var job = Task.Run(() => made.Design.Draw(missing));
            while (!job.IsCompleted) yield return null;
            made.Busy = false;
            if (epoch != _epoch) yield break;
            if (job.IsFaulted) { Plugin.Log.LogWarning("Generated livery: marks failed: " + job.Exception.GetBaseException()); yield break; }
            var tex = LiveryImage.Upload(job.Result.Mips, job.Result.Image.W, job.Result.Image.H, enc.SquadronName + " marks", sharp: true);
            job.Result.Image = null; job.Result.Mips = null;
            sheet = (job.Result, tex, MarkMaterial(tex));
            made.Sheets.Add(sheet);
        }
        if (Gone()) yield break;
        if (!made.Meshes.TryGetValue(pilot.Callsign ?? "", out var meshes))
            made.Meshes[pilot.Callsign ?? ""] = meshes = made.Design.For(sheet.atlas, pilot).Select(p => (p, LiveryDecals.ToMesh(p, MarkName))).ToList();
        made.LastUsed = Time.unscaledTime;
        made.Wearing.Add(a);
        Dressed[a] = made;
        try
        {
            if (made.Skin != null) Cover(LiveryMap.AllRenderers(a), made);
            Vary(a, made, recipe, pilot);
            int hung = Hang(a, made.Design.Surface, meshes, sheet.material);
            if (hung < meshes.Count) Plugin.Log.LogInfo($"Generated livery: {meshes.Count - hung} of {meshes.Count} mark patches on {a.definition.unitName} found no part to sit on.");
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"Generated livery on {a.definition?.unitName}: {ex}"); }
    }

    /// <summary>Solid paint with cut-out edges: sorts, fogs and fades like the skin under it. Null if the game has no such shader.</summary>
    internal static Material MarkMaterial(Texture tex)
    {
        var lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null) return null;
        var m = new Material(lit) { name = MarkName, hideFlags = HideFlags.DontSave };
        m.SetTexture("_BaseMap", tex); m.SetColor("_BaseColor", Color.white); m.SetFloat("_Smoothness", 0.3f); m.SetFloat("_Metallic", 0f);
        m.SetFloat("_AlphaClip", 1f); m.SetFloat("_Cutoff", 0.5f); m.EnableKeyword("_ALPHATEST_ON"); m.SetOverrideTag("RenderType", "TransparentCutout"); m.renderQueue = 2460;
        m.SetFloat("_AlphaToMask", 1f); // soft edges when the game smooths its edges (MSAA)
        return m;
    }

    /// <summary>Hangs the patches on the live aircraft's own renderers, and on its full-detail level only.</summary>
    private static int Hang(Aircraft a, LiverySurface s, List<(LiveryPatch patch, Mesh mesh)> meshes, Material material)
    {
        if (material == null || meshes.Count == 0) return 0;
        var live = LiveryMap.AllRenderers(a).OfType<MeshRenderer>().Where(r => r.name != MarkName).GroupBy(r => r.name).ToDictionary(g => g.Key, g => g.ToList());
        var marks = new List<Renderer>();
        foreach (var (patch, mesh) in meshes)
        {
            var want = s.Renderers[patch.Rend];
            if (!live.TryGetValue(want.Name, out var named)) continue;
            MeshRenderer host = null;
            float nearest = 0.05f; // several of one name: the one that sits on its part as in the prefab
            foreach (var r in named)
            {
                var m = r.GetComponent<MeshFilter>()?.sharedMesh;
                if (m == null || m.name.Replace(" Instance", "") != want.MeshName.Replace(" Instance", "")) continue;
                var part = r.GetComponentInParent<UnitPart>(true);
                if (part != null && part.name != want.Part) continue;
                if (named.Count == 1) { host = r; break; }
                Matrix4x4 at = part != null ? part.transform.worldToLocalMatrix * r.transform.localToWorldMatrix : want.InPart;
                float off = ((Vector3)(at.GetColumn(3) - want.InPart.GetColumn(3))).magnitude;
                if (off < nearest) { nearest = off; host = r; }
            }
            if (host == null) continue;
            var go = new GameObject(MarkName) { layer = host.gameObject.layer };
            go.transform.SetParent(host.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = material;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.enabled = host.enabled;
            marks.Add(mr);
            // The skin scorches as its part is shot up; the marks darken with it.
            var on = host.GetComponentInParent<UnitPart>(true);
            if (on != null)
                on.onApplyDamage += e =>
                {
                    if (mr == null) return;
                    float left = Mathf.Clamp01(e.hitPoints / 100f);
                    var block = new MaterialPropertyBlock();
                    block.SetColor("_BaseColor", Color.Lerp(new Color(0.16f, 0.15f, 0.14f), Color.white, left));
                    mr.SetPropertyBlock(block);
                };
        }
        // Far away the game draws a simpler model without livery; the marks belong to the full one.
        foreach (var group in Groups(a))
        {
            var lods = group.GetLODs();
            if (lods.Length == 0) continue;
            var full = new HashSet<Renderer>(lods[0].renderers);
            var here = marks.Where(m => full.Contains(m.transform.parent.GetComponent<Renderer>())).ToList();
            if (here.Count == 0) continue;
            lods[0].renderers = lods[0].renderers.Concat(here).ToArray();
            group.SetLODs(lods);
        }
        return marks.Count;
    }

    /// <summary>An aircraft's level-of-detail groups, on parts that fly as bodies of their own too.</summary>
    internal static IEnumerable<LODGroup> Groups(Aircraft a) =>
        a.GetComponentsInChildren<LODGroup>(true).Concat((a.partLookup ?? new List<UnitPart>()).Where(p => p != null).SelectMany(p => p.GetComponentsInChildren<LODGroup>(true))).Distinct();

    /// <summary>No two of a flight are kept quite alike: a little more or less shine.</summary>
    private static void Vary(Aircraft a, Made made, LiveryRecipe recipe, LiveryPilot p)
    {
        if (recipe.Variation <= 0f) return;
        float shine = (new LiveryRandom(recipe.Seed, "pilot/" + p.Callsign).Next() - 0.35f) * recipe.Variation * 0.8f;
        foreach (var r in LiveryMap.AllRenderers(a))
            if (r is MeshRenderer && IsSkin(made, r) && r.sharedMaterials.Any(m => m != null && m.HasProperty(LiveryId)))
                foreach (var m in r.materials)
                    if (m != null && m.HasProperty(LiveryId) && m.HasProperty(GlossId)) m.SetFloat(GlossId, Mathf.Clamp01(m.GetFloat(GlossId) + shine));
    }

    /// <summary>The aircraft's own skin, not something it carries: a drone under a wing has a texture layout of its own.</summary>
    private static bool IsSkin(Made made, Renderer r)
    {
        made.SkinNames ??= new HashSet<string>(made.Design.Surface.Renderers.Select(x => x.Name + "/" + x.MeshName));
        var mesh = r.GetComponent<MeshFilter>()?.sharedMesh;
        return mesh != null && made.SkinNames.Contains(r.name + "/" + mesh.name.Replace(" Instance", ""));
    }

    /// <summary>
    /// Puts the livery on the hull and on what is painted from the same texture: turrets and housings fitted to it.
    /// </summary>
    private static void Cover(IEnumerable<Renderer> renderers, Made made)
    {
        var all = renderers.Where(r => r is MeshRenderer or SkinnedMeshRenderer).ToList();
        var hull = all.Where(r => IsSkin(made, r)).Select(Livery).Where(t => t != null && t != made.Skin).GroupBy(t => t).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
        Wear(all.Where(r => IsSkin(made, r) || hull != null && Livery(r) == hull).ToList(), made.Skin);
    }

    private static Texture Livery(Renderer r)
    {
        foreach (var m in r.sharedMaterials) if (m != null && m.HasProperty(LiveryId)) return m.GetTexture(LiveryId);
        return null;
    }

    private static int Wear(IEnumerable<Renderer> renderers, Texture2D livery)
    {
        int n = 0;
        foreach (var r in renderers)
        {
            if (r is not (MeshRenderer or SkinnedMeshRenderer) || !r.sharedMaterials.Any(m => m != null && m.HasProperty(LiveryId))) continue;
            foreach (var m in r.materials) // the game already gives every part its own (UnitPart.SetLivery)
                if (m != null && m.HasProperty(LiveryId)) { m.SetTexture(LiveryId, livery); n++; }
        }
        return n;
    }

    /// <summary>
    /// The game paints each part through UnitPart.SetLivery, and can do it more than once on a fresh aircraft (a
    /// fallback livery, then the real one), so a dressed ace gets its generated livery back after every such call.
    /// </summary>
    internal static void ApplyPatch(HarmonyLib.Harmony harmony)
    {
        Patches.Patch(harmony, "generated liveries: keep them on",
            HarmonyLib.AccessTools.Method(typeof(UnitPart), nameof(UnitPart.SetLivery)),
            postfix: nameof(SetLiveryPostfix), owner: typeof(LiveryForge));
    }

    private static void SetLiveryPostfix(UnitPart __instance)
    {
        if (Dressed.Count == 0 || __instance == null) return;
        try
        {
            var a = __instance.parentUnit as Aircraft ?? __instance.GetComponentInParent<Aircraft>(); // parts are separate bodies in full physics
            if (a == null || !Dressed.TryGetValue(a, out var made) || made.Skin == null) return;
            Cover(__instance.GetComponentsInChildren<Renderer>(true), made);
        }
        catch { /* the part is going away */ }
    }

    /// <summary>Lets go of designs nobody wears any more, oldest first, once there are more than a few.</summary>
    private static void Prune()
    {
        Seen.RemoveWhere(a => a == null);
        foreach (var a in Dressed.Keys.Where(a => a == null).ToList()) Dressed.Remove(a);
        if (Designs.Count <= KeepDesigns) return;
        foreach (var m in Designs.Values) m.Wearing.RemoveWhere(a => a == null);
        // Wreckage keeps its paint for a while after the aircraft is gone.
        foreach (var pair in Designs.Where(d => !d.Value.Busy && d.Value.Wearing.Count == 0 && Time.unscaledTime - d.Value.LastUsed > 180f).OrderBy(d => d.Value.LastUsed).Take(Designs.Count - KeepDesigns).ToList())
        {
            Free(pair.Value);
            Designs.Remove(pair.Key);
        }
    }

    /// <summary>For the tests and the Liveries page: the design an aircraft wears.</summary>
    internal static LiveryDesign WornBy(Aircraft a) => a != null && Dressed.TryGetValue(a, out var m) ? m.Design : null;

    /// <summary>Forgets shapes in memory and on disk; everything is read again when next needed.</summary>
    internal static string ClearCache()
    {
        Airframes.Clear(); AirframeOrder.Clear(); Unreadable.Clear();
        int n = 0;
        try { if (Directory.Exists(LiveryAirframe.Folder)) foreach (var f in Directory.GetFiles(LiveryAirframe.Folder, "*.bin")) { File.Delete(f); n++; } }
        catch (Exception ex) { return "Could not clear everything: " + ex.Message; }
        return $"Removed {n} stored shape(s).";
    }
}
