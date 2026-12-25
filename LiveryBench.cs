using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>Whose livery is being looked at: a squadron from a file, or a made-up one from a seed.</summary>
internal sealed class LiverySubject
{
    public string Name;
    public Color Colour;
    public int Tier = 2;
    public string LegacyStyle;
    public LiverySpec Spec;
    public Emblem Emblem;
    public List<LiveryPilot> Pilots = new();
    public string[] Roster;

    public bool Written, OwnEmblem;
    public EmblemShape Shape = EmblemShape.Shield;
    internal static bool NoCrests; // for checks that go through hundreds of squadrons
    private string[] _crew;
    private int _lead;
    private Dictionary<string, int> _known;

    internal static LiverySubject Of(SquadronDef def)
    {
        var s = new LiverySubject { Name = def.Squadron ?? def.Key, Tier = Mathf.Clamp(def.Tier ?? 2, 1, 4), LegacyStyle = def.LiveryStyle, Written = LiveryForge.Written(def), Picture = def.LoadedEmblem != null ? def.EmblemFile : null, Emblem = def.LoadedEmblem, OwnEmblem = def.LoadedEmblem != null };
        s.Colour = !string.IsNullOrWhiteSpace(def.Color) && !Variants.IsRandom(def.Color) && ColorUtility.TryParseHtmlString(def.Color, out var c) ? c : Hue(Emblem.Seed(s.Name));
        if (Variants.TryParse(def.EmblemShape, out EmblemShape sh) && sh != EmblemShape.Match) s.Shape = sh;
        var written = def.Members?.Where(m => !string.IsNullOrWhiteSpace(m?.Callsign)).ToList();
        s.Roster = written is { Count: > 0 } ? written.Select(m => m.Callsign).ToArray() : null;
        s._known = written?.Where(m => m.Number != null).GroupBy(m => m.Callsign).ToDictionary(g => g.Key, g => g.First().Number.Value);
        s.Crew(s.Roster ?? Enumerable.Range(1, 4).Select(i => "Ace " + i).ToArray(), written?.FindIndex(m => m.Lead == true) ?? 0);
        s.Wear(LiveryLooks.Saved(s.Name) ?? def.GeneratedLivery);
        return s;
    }

    /// <summary>A squadron the player has met, as it would come back.</summary>
    internal static LiverySubject Of(Rivals.Rival rival)
    {
        var s = new LiverySubject { Name = rival.Name, Colour = ColorUtility.TryParseHtmlString(rival.Colour ?? "", out var c) ? c : Hue(Emblem.Seed(rival.Name)) };
        if (Enum.TryParse(rival.Shape, true, out EmblemShape sh) && sh != EmblemShape.Match) s.Shape = sh;
        var crew = rival.Survivors?.Where(p => p.Callsign != null).ToList() ?? new();
        s._known = Rivals.NumbersOf(rival.Name);
        s.Crew(crew.Count > 0 ? crew.Select(p => p.Callsign).ToArray() : new[] { "Ace 1", "Ace 2" }, crew.FindIndex(p => p.Lead));
        s.Wear(LiveryLooks.Saved(s.Name) ?? Rivals.LookOf(s.Name));
        return s;
    }

    private static readonly string[] Callsigns = { "Viper", "Saker", "Harrow", "Lantern", "Moth", "Quill", "Tundra", "Brass", "Osprey", "Cinder" };

    internal static LiverySubject Of(int seed)
    {
        var rnd = new LiveryRandom(seed, "bench");
        var s = new LiverySubject { Name = "Seed " + seed, Colour = Hue(seed), Tier = 1 + rnd.Next(3) };
        var old = (EmblemShape)(1 + rnd.Next(Enum.GetValues(typeof(EmblemShape)).Length - 2));
        s.Shape = Emblem.Seed("crest?" + s.Name) % 100 < 65 ? EmblemShape.Composed : old;
        s.Crew(Callsigns.Skip(rnd.Next(5)).Take(6).ToArray(), 0);
        s.Wear(LiveryLooks.Saved(s.Name) ?? new LiverySpec { Seed = seed });
        return s;
    }

    private static Color Hue(int seed) { var r = new LiveryRandom(seed, "hue"); return Color.HSVToRGB(r.Next(), 0.5f + 0.35f * r.Next(), 0.7f + 0.3f * r.Next()); }

    private void Crew(string[] names, int lead) { _crew = names.Distinct().ToArray(); _lead = Mathf.Max(lead, 0); }

    /// <summary>Gives the squadron a look: its crest and numbers follow.</summary>
    internal void Wear(LiverySpec spec)
    {
        Spec = spec;
        if (!OwnEmblem && !NoCrests) Emblem = Emblem.Generate(Name, Colour, Shape, Side.Unknown, spec ?? new LiverySpec());
        var numbers = Recipe().NumberAll(_crew, Roster, spec?.NumberStart != null ? null : _known);
        Pilots = _crew.Select((n, i) => new LiveryPilot { Callsign = n, Number = numbers[n], Lead = i == _lead }).ToList();
    }

    internal string Picture;               // the emblem's file, if it has one
    internal bool Composed => !OwnEmblem && (Shape == EmblemShape.Composed || Spec?.Crest != null);

    internal LiveryRecipe Recipe()
    {
        var r = LiveryRecipe.For(Name, Colour, LegacyStyle, Spec, written: Written).Wearing(Picture);
        return Composed ? r.WithCrest(Spec) : r;
    }
}

/// <summary>One aircraft in the studio wearing one design. The Liveries page and the tests both work through this.</summary>
internal sealed class LiveryBench : IDisposable
{
    internal enum Look { Painted, Original, Surfaces, Bare }

    public AircraftDefinition Def;
    public LiveryAirframe Airframe;
    public LiveryStudio Studio;
    public LiveryDesign Design;
    public LiveryAtlas Atlas;
    public LiverySubject Subject;
    public string Trouble;
    public long ReadMs, BuildMs, UploadMs;
    private Texture2D _skin, _marks, _flat;
    private Material _markMat, _flatMat;
    private Texture _stock;
    private Action _release;
    private readonly List<GameObject> _hung = new();
    private readonly List<GameObject> _regions = new();

    internal IEnumerator Load(AircraftDefinition def, bool fresh = false, Action<string> log = null)
    {
        DropAircraft();
        Def = def;
        Trouble = null;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        LiveryAirframe got = null;
        yield return LiveryForge.GetAirframe(def, a => got = a, log, fresh);
        ReadMs = sw.ElapsedMilliseconds;
        if (Def != def) yield break; // another was asked for meanwhile
        if (got == null) { Trouble = def.unitName + " has no skin that can be read, so nothing is painted on it."; yield break; }
        Texture stock = null; Action release = null;
        yield return LiveryStudio.Stock(def, 0, (t, r) => { stock = t; release = r; });
        if (Def != def) { release?.Invoke(); yield break; }
        Airframe = got;
        Studio = new LiveryStudio(def.unitPrefab, got.Surface);
        _stock = stock != null ? stock : Studio.Worn;
        _release = release;
        if (stock != null) Studio.Wear(stock);
    }

    internal IEnumerator Build(LiverySubject subject, LiveryRecipe recipe)
    {
        if (Airframe == null) yield break;
        var frame = Airframe;
        Subject = subject;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        LiveryImage crest = null;
        yield return LiveryForge.ReadCrest(subject.Emblem, x => crest = x);
        var profiles = LiveryProfiles.For(AirframeChecklist.Key(Def));
        var pilots = subject.Pilots;
        var job = Task.Run(() => { var d = LiveryDesign.Build(frame, recipe, crest, profiles, pilots.Select(p => p.Callsign)); return (d, d.Draw(pilots)); });
        while (!job.IsCompleted) yield return null;
        BuildMs = sw.ElapsedMilliseconds;
        if (frame != Airframe || subject != Subject) yield break;
        if (job.IsFaulted) { Trouble = job.Exception.GetBaseException().ToString(); yield break; }
        DropDesign();
        Trouble = null;
        (Design, Atlas) = job.Result;
        sw.Restart();
        if (Design.Skin != null) { _skin = LiveryImage.Upload(Design.Skin, Design.SkinSize, Design.SkinSize, "bench livery"); Design.Skin = null; }
        _marks = LiveryImage.Upload(Atlas.Mips, Atlas.Image.W, Atlas.Image.H, "bench marks", sharp: true);
        _markMat = LiveryForge.MarkMaterial(_marks);
        UploadMs = sw.ElapsedMilliseconds;
    }

    internal Texture2D MarkSheet => _marks;
    internal Texture2D Skin => _skin;
    internal Texture Stock => _stock;
    internal Material MarkMaterial => _markMat;

    // The flat colours of the "surfaces" look: fin, wing, body, barred; then lines and the chosen line.
    private static readonly Color32[] Flat = { new(240, 140, 40, 255), new(80, 165, 240, 255), new(140, 190, 115, 255), new(190, 50, 60, 255), new(250, 250, 250, 255), new(255, 225, 40, 255) };
    private static Vector2 FlatAt(int i) => new((i + 0.5f) / 8f, 0.5f);

    /// <summary>Puts the aircraft in the look asked for. chosen: the mark whose frame is picked out.</summary>
    internal void Show(Look look, LiveryPilot pilot, string chosen = null, bool frames = false)
    {
        if (Studio == null) return;
        foreach (var g in _hung) Studio.Remove(g);
        _hung.Clear();
        if (look != Look.Surfaces) { foreach (var g in _regions) Studio.Remove(g); _regions.Clear(); }
        Studio.Wear(look is Look.Painted or Look.Bare && _skin != null ? _skin : _stock);
        if ((look == Look.Surfaces || frames) && _flatMat == null)
        {
            var px = new Color32[8 * 8];
            for (int i = 0; i < px.Length; i++) px[i] = Flat[Math.Min(i % 8, Flat.Length - 1)];
            _flat = new Texture2D(8, 8, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, hideFlags = HideFlags.DontSave };
            _flat.SetPixels32(px); _flat.Apply(false, true);
            _flatMat = LiveryForge.MarkMaterial(_flat);
        }
        if (look == Look.Surfaces && _regions.Count == 0 && _flatMat != null)
            foreach (var p in LiveryDecals.Regions(Design?.Surface ?? Airframe.Surface, r => FlatAt(r switch { LiverySurface.Region.Fin => 0, LiverySurface.Region.Wing => 1, LiverySurface.Region.Protected => 3, _ => 2 })))
                _regions.Add(Studio.Attach(p, _flatMat));
        if (Design != null && look == Look.Painted && _markMat != null)
            foreach (var p in Design.For(Atlas, pilot)) _hung.Add(Studio.Attach(p, _markMat));
        if (Design == null || !(frames || look == Look.Surfaces) || _flatMat == null) return;
        foreach (var (_, s) in Design.AllSpots())
        {
            var f = s.Frame;
            var pts = new List<Vector3>();
            foreach (float z in s.Id == chosen ? new[] { 0.02f, f.Depth, -f.Depth } : new[] { 0.02f })
            {
                var c = new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) }.Select(k => f.At + f.Right * (k.Item1 * f.Width * 0.5f) + f.Up * (k.Item2 * f.Height * 0.5f) + f.Normal * z).ToArray();
                for (int i = 0; i < 4; i++) { pts.Add(c[i]); pts.Add(c[(i + 1) % 4]); }
            }
            _hung.Add(Studio.Lines(pts, FlatAt(s.Id == chosen ? 5 : 4), _flatMat));
        }
    }

    /// <summary>What was decided, spot by spot, for people.</summary>
    internal List<string> Report()
    {
        var lines = new List<string>();
        if (Trouble != null) { lines.Add(Trouble); return lines; }
        if (Airframe == null) return lines;
        var s = Airframe.Surface;
        lines.Add($"{Def.unitName}: {s.Skin.Count} triangles of skin; " + string.Join(", ", s.Regions.GroupBy(r => r).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")) + (s.FixedPaint ? ". Its paint cannot be changed: marks only." : "."));
        if (Design == null) return lines;
        float barred = s.Barred(out string why);
        if (barred > 0.005f) lines.Add($"{barred:P0} of the skin takes no marks: {why}.{(barred > 0.4f ? " That is a lot: look at Surfaces, and tell the mod's author if it is wrong." : "")}");
        lines.AddRange(s.Notes);
        lines.Add($"Style {Design.Recipe.Style.Name}; crest {(Design.Recipe.Crest != null ? Design.Recipe.Crest + ", " + Design.Recipe.CrestColours : "as drawn")}, {Design.Recipe.Treatment}, {(Design.Recipe.Turned(true) ? "turned round on the left" : Design.Recipe.Turned(false) ? "turned round on the right" : "the same on both sides")}; numbers {(Design.Recipe.Numbers ? "on" : "off")}; leader's mark: {Design.LeaderMark}.");
        foreach (var v in Design.Report) lines.Add($"{v.Id}: {(v.Placed ? "placed, " : "left out: ")}{v.Why}");
        lines.AddRange(Design.Warnings.Select(w => "Profile: " + w));
        lines.AddRange(Design.Notes);
        return lines;
    }

    /// <summary>The texture layout: grey used once, orange shared by left and right, red shared by top and bottom.</summary>
    internal static LiveryImage Conflicts(LiverySurface s, int size, out float leftRight, out float topBottom)
    {
        var map = LiveryMap.Strip(s, size, 0, size, null);
        var img = new LiveryImage(size, size);
        int all = 0, lr = 0, tb = 0;
        for (int i = 0; i < img.Px.Length; i++)
        {
            if (!map.Covered[i]) { img.Px[i] = new Color32(24, 26, 30, 255); continue; }
            all++;
            bool t = (map.Shared[i] & LiveryMap.SharedTopBottom) != 0, l = (map.Shared[i] & LiveryMap.SharedLeftRight) != 0;
            if (t) tb++;
            if (l) lr++;
            img.Px[i] = t ? new Color32(205, 60, 60, 255) : l ? new Color32(235, 150, 50, 255) : new Color32(120, 128, 136, 255);
        }
        leftRight = all > 0 ? lr / (float)all : 0f; topBottom = all > 0 ? tb / (float)all : 0f;
        return img;
    }

    private void DropDesign()
    {
        if (Studio != null) { foreach (var g in _hung) Studio.Remove(g); foreach (var g in _regions) Studio.Remove(g); if (_stock != null) Studio.Wear(_stock); }
        _hung.Clear(); _regions.Clear();
        foreach (var o in new UnityEngine.Object[] { _skin, _marks, _markMat }) if (o != null) UnityEngine.Object.Destroy(o);
        _skin = _marks = null; _markMat = null;
        Design = null; Atlas = null;
    }

    private void DropAircraft()
    {
        DropDesign();
        Studio?.Dispose();
        Studio = null; Airframe = null; _stock = null;
        _release?.Invoke();
        _release = null;
    }

    public void Dispose()
    {
        DropAircraft();
        Def = null;
        if (_flat != null) UnityEngine.Object.Destroy(_flat);
        if (_flatMat != null) UnityEngine.Object.Destroy(_flatMat);
        _flat = null; _flatMat = null;
    }
}

/// <summary>Record mode -noahLiveryLab: pictures and figures of generated liveries, without a fight.</summary>
internal static class LiveryLab
{
    internal static AircraftDefinition Find(string name) =>
        Encyclopedia.i.aircraft.FirstOrDefault(d => d != null && d.unitPrefab != null && ((d.unitName ?? "").IndexOf(name.Trim(), StringComparison.OrdinalIgnoreCase) >= 0 || AirframeChecklist.Key(d).Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)));

    private static string Arg(string name)
    {
        var a = Environment.GetCommandLineArgs();
        int i = Array.FindIndex(a, x => x.Equals(name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 ? i + 1 < a.Length ? a[i + 1] : "" : null;
    }

    private static string Safe(string s) => string.Concat(s.Split(Path.GetInvalidFileNameChars())).Replace(' ', '-');

    /// <summary>
    /// -noahAircraft A,B: which. -noahSquads "Cathedral,seed:5": whose livery (default: two seeds). -noahContact N: one
    /// small picture for each of N seeds. -noahCompare: the ways of putting on a mark side by side. -noahFresh: read the
    /// aircraft again. -noahWing: pictures of every member instead of the leader.
    /// </summary>
    internal static IEnumerator Run(Action<string> log, string outDir, string only)
    {
        log("aircraft: " + string.Join("; ", Encyclopedia.i.aircraft.Where(d => d != null && d.unitPrefab != null).Select(d => $"{d.unitName} ({AirframeChecklist.Key(d)})")));
        var squads = (Arg("-noahSquads") ?? "seed:1,seed:2").Split(',').Select(x => x.Trim()).ToList();
        if (Arg("-noahCrests") != null) Crests(log, outDir);
        if (Arg("-noahIdentity") != null) { LiverySubject.NoCrests = true; Identity(log); LiverySubject.NoCrests = false; }
        using var bench = new LiveryBench();
        foreach (var name in only.Split(','))
        {
            var def = name == "Synthetic" ? Synthetic() : Find(name);
            if (def == null) { log("lab: no " + name); continue; }
            if (Arg("-noahPose") != null) { yield return LiveryStudio.Pose(def, log); continue; }
            yield return bench.Load(def, Arg("-noahFresh") != null, log);
            log($"lab: {def.unitName}: loaded in {bench.ReadMs} ms{(bench.Trouble != null ? "; " + bench.Trouble : "")}");
            if (bench.Studio == null) continue;
            string key = Safe(AirframeChecklist.Key(def));
            var s = bench.Airframe.Surface;
            var uv = LiveryBench.Conflicts(s, 512, out float lr, out float tb);
            log($"lab: {def.unitName}: studio hosts {bench.Studio.Hosts.Count} of {s.Renderers.Length}; texture shared left/right {lr:P0}, top/bottom {tb:P0}; print {s.Fingerprint}");
            if (Arg("-noahProfiles") is { } step) { yield return ProfileTest(bench, log, step); continue; }
            if (Arg("-noahCompare") != null) { yield return Compare(bench, log, outDir, key); continue; }
            if (Arg("-noahContact") is { } n) { var span = n.Split('-').Select(int.Parse).ToArray(); yield return Contact(bench, log, outDir, key, span[0], span[span.Length - 1]); continue; }
            foreach (var who in squads)
            {
                var subject = who.StartsWith("seed:") ? LiverySubject.Of(int.Parse(who.Substring(5))) : Squadrons.Handmade.Where(d => (d.Squadron ?? "").IndexOf(who, StringComparison.OrdinalIgnoreCase) >= 0).Select(LiverySubject.Of).FirstOrDefault();
                if (subject == null) { log("lab: no squadron " + who); continue; }
                yield return bench.Build(subject, subject.Recipe());
                foreach (var line in bench.Report()) log("lab:   " + line);
                if (bench.Design == null) continue;
                log($"lab: {def.unitName} as {subject.Name}: {bench.BuildMs} ms (paint {bench.Design.PaintMs}, marks {bench.Design.PlaceMs}), upload {bench.UploadMs} ms; {bench.Design.For(bench.Atlas, subject.Pilots[0]).Count} patches, {bench.Design.For(bench.Atlas, subject.Pilots[0]).Sum(p => p.Triangles.Count / 3)} triangles; pilots " +
                    string.Join(", ", subject.Pilots.Select(p => $"{p.Callsign}={bench.Design.Recipe.Write(p.Number)}{(p.Lead ? "*" : "")}")));
                yield return null;
                var b = s.Bounds;
                if (Arg("-noahWing") != null)
                {
                    var wing = new LiveryStudio.Sheet(640, 400, 3);
                    foreach (var p in subject.Pilots.Take(9)) { bench.Show(LiveryBench.Look.Painted, p); yield return null; wing.Add(bench.Studio, Quarter, b.center, LiveryStudio.Fit(b, Quarter, Vector3.up, 1.6f)); }
                    wing.Save(Path.Combine(outDir, $"wing-{key}-{Safe(subject.Name)}.jpg"));
                    continue;
                }
                bench.Show(LiveryBench.Look.Painted, subject.Pilots[0]);
                yield return null;
                var sheet = new LiveryStudio.Sheet(960, 540, 2);
                Views(sheet, bench.Studio, b);
                bench.Show(LiveryBench.Look.Surfaces, subject.Pilots[0]);
                yield return null;
                float across = Mathf.Max(b.size.z, b.size.x);
                sheet.Add(bench.Studio, new Vector3(-0.7f, 0.5f, 0.7f), b.center, across * 0.62f);
                sheet.Add(bench.MarkSheet);
                sheet.Save(Path.Combine(outDir, $"livery-{key}-{Safe(subject.Name)}.jpg"));
            }
        }
    }

    /// <summary>
    /// A plain made-up aircraft whose texture is reused on purpose: both sides of the body, both faces of both fins, and
    /// both faces of both wings each share one patch. No real aircraft in the game does this so thoroughly.
    /// </summary>
    private static AircraftDefinition Synthetic()
    {
        var skin = Encyclopedia.i.aircraft.Where(d => d?.unitPrefab != null).SelectMany(d => LiverySurface.Shown(d.unitPrefab)).Where(x => x.Item2).SelectMany(x => x.Item1.sharedMaterials).First(m => m != null && m.HasProperty("_Livery") && m.GetTexture("_Livery") != null);
        var root = new GameObject("NOAH synthetic") { hideFlags = HideFlags.DontSave };
        root.transform.position = new Vector3(0f, 2500f, 0f);
        root.SetActive(false);
        var mat = new Material(skin);
        foreach (var p in new[] { "_Basecolor", "_AO" }) if (mat.HasProperty(p)) mat.SetTexture(p, Texture2D.whiteTexture);
        if (mat.HasProperty("_Normal")) mat.SetTexture("_Normal", null);
        void Panel(string name, Rect uv, params (Vector3 corner, Vector3 right, Vector3 up)[] faces)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<Vector2>(); var tri = new List<int>();
            const int k = 8;
            foreach (var (corner, right, up) in faces)
            {
                int at = v.Count;
                Vector3 normal = Vector3.Cross(right, up).normalized * -1f;
                for (int y = 0; y <= k; y++) for (int x = 0; x <= k; x++) { v.Add(corner + right * (x / (float)k) + up * (y / (float)k)); n.Add(normal); t.Add(new Vector2(uv.x + uv.width * x / k, uv.y + uv.height * y / k)); }
                for (int y = 0; y < k; y++) for (int x = 0; x < k; x++) { int i = at + y * (k + 1) + x; tri.AddRange(new[] { i, i + 1, i + k + 1, i + 1, i + k + 2, i + k + 1 }); if (Vector3.Dot(Vector3.Cross(v[i + 1] - v[i], v[i + k + 1] - v[i]), normal) < 0f) { int c = tri.Count; for (int q = c - 6; q < c; q += 3) (tri[q + 1], tri[q + 2]) = (tri[q + 2], tri[q + 1]); } }
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetUVs(0, t); mesh.SetTriangles(tri, 0); mesh.RecalculateTangents(); mesh.UploadMeshData(false);
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }
        Vector3 z = new(0f, 0f, 12f), h = new(0f, 1.6f, 0f);
        // The faces' right-hand edge is written so that the normal points out: seen from outside, u runs forward on both sides.
        Panel("body", new Rect(0.02f, 0.02f, 0.96f, 0.2f), (new Vector3(-0.8f, 0f, 6f), -z, h), (new Vector3(0.8f, 0f, -6f), z, h));
        Panel("deck", new Rect(0.02f, 0.25f, 0.2f, 0.7f), (new Vector3(-0.8f, 1.6f, -6f), new Vector3(1.6f, 0f, 0f), z), (new Vector3(0.8f, 0f, -6f), new Vector3(-1.6f, 0f, 0f), z));
        foreach (float s in new[] { -1f, 1f })
        {
            Vector3 up = new(s * 0.5f, 2.4f, 0f), back = new(0f, 0f, -2.2f);
            Panel(s < 0 ? "fin_L" : "fin_R", new Rect(0.25f, 0.25f, 0.3f, 0.3f), (new Vector3(s * 0.75f, 1.6f, -3.6f), back, up), (new Vector3(s * 0.75f + 0.06f, 1.6f, -3.6f) + back, -back, up));
            Vector3 side = new(s * 5f, 0f, 0f), fore = new(0f, 0f, 3f);
            Panel(s < 0 ? "wing_L" : "wing_R", new Rect(0.6f, 0.25f, 0.38f, 0.3f), (new Vector3(s * 0.8f, 0.8f, -2f) + (s < 0 ? side : Vector3.zero), side * (s < 0 ? -1f : 1f), fore), (new Vector3(s * 0.8f, 0.72f, -2f) + (s < 0 ? Vector3.zero : side), side * (s < 0 ? 1f : -1f), fore));
        }
        var def = ScriptableObject.CreateInstance<AircraftDefinition>();
        def.name = def.jsonKey = "NOAH_Synthetic"; def.unitName = "Synthetic"; def.unitPrefab = root;
        return def;
    }

    private static readonly Vector3 Quarter = new(-0.85f, 0.42f, 0.4f);

    internal static void Views(LiveryStudio.Sheet sheet, LiveryStudio studio, Bounds b)
    {
        float len = b.size.z, across = Mathf.Max(len, b.size.x);
        sheet.Add(studio, new Vector3(-1f, 0.08f, 0f), b.center, len * 0.6f); sheet.Add(studio, new Vector3(1f, 0.08f, 0f), b.center, len * 0.6f);
        sheet.Add(studio, new Vector3(-0.7f, 0.5f, 0.7f), b.center, across * 0.6f); sheet.Add(studio, new Vector3(0f, 1f, 0f), b.center, across * 0.68f, Vector3.right);
    }

    /// <summary>
    /// -noahProfiles save: corrects one mark and switches another off. -noahProfiles check, in a new game: both still
    /// hold, then the file is spoilt in every way we could think of, and at last cleared. Uses the player's folder.
    /// </summary>
    private static IEnumerator ProfileTest(LiveryBench bench, Action<string> log, string step)
    {
        string key = AirframeChecklist.Key(bench.Def), file = LiveryProfiles.UserFile(key), note = file + ".before.txt";
        var who = LiverySubject.Of(Squadrons.Handmade.First(d => d.Squadron == "Cathedral"));
        var recipe = who.Recipe();
        void Say(bool ok, string what) => log($"profile test: {(ok ? "ok    " : "WRONG ")}{what}");
        IEnumerator Again() { LiveryProfiles.Reload(); yield return bench.Build(who, recipe); }
        LiverySpot At(string id) => bench.Design.AllSpots().FirstOrDefault(s => s.spot.Id == id).spot;
        string Where(LiverySpot s) => s == null ? "none" : string.Join(" ", new[] { s.Frame.At.x, s.Frame.At.y, s.Frame.At.z, s.Frame.Width, s.Frame.Height }.Select(v => v.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)));
        bool Near(LiverySpot s, string was) => s != null && was != "none" && Where(s).Split(' ').Zip(was.Split(' '), (a, b) => Mathf.Abs(float.Parse(a, System.Globalization.CultureInfo.InvariantCulture) - float.Parse(b, System.Globalization.CultureInfo.InvariantCulture))).All(d => d < 0.03f);
        string Warned() => bench.Design.Warnings.Count > 0 ? " (" + string.Join(" | ", bench.Design.Warnings) + ")" : " (no warning)";
        void Edit(Action<Newtonsoft.Json.Linq.JObject> how) { var j = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(file)); how(j); File.WriteAllText(file, j.ToString()); }
        Newtonsoft.Json.Linq.JToken Nose(Newtonsoft.Json.Linq.JObject j) => j["spots"].First(s => (string)s["id"] == "nose-left");
        if (step == "save")
        {
            if (File.Exists(file)) { log("profile test: there is a profile already; stopping"); yield break; }
            yield return Again();
            string nose = Where(At("nose-left")), noseRight = Where(At("nose-right")), fin = Where(At("fin-left"));
            var f = At("nose-left").Frame;
            f.At += Vector3.back * 0.6f; f.Width *= 0.8f; f.Height *= 0.8f;
            Say(bench.Design.Move("nose-left", f), "the mark can be moved");
            var moved = At("nose-left");
            log("profile test: " + LiveryProfiles.SaveSpot(bench.Def, bench.Airframe.Surface, "nose-left", moved.Frame, moved.Rend));
            log("profile test: " + LiveryProfiles.SaveSpot(bench.Def, bench.Airframe.Surface, "fin-right", null, 0));
            string want = Where(moved);
            yield return Again();
            Say(Near(At("nose-left"), want) && !Near(At("nose-left"), nose), $"after reloading, the number is where it was put: {Where(At("nose-left"))}; it was {nose}");
            Say(At("fin-right") == null, "the mark switched off is gone");
            Say(Where(At("fin-left")) == fin, "the other crest has not moved");
            log($"profile test: right-hand number {Where(At("nose-right"))}, was {noseRight}");
            File.WriteAllLines(note, new[] { nose, want, fin, noseRight });
            yield break;
        }
        var was = File.ReadAllLines(note);
        string good = File.ReadAllText(file);
        yield return Again();
        Say(Near(At("nose-left"), was[1]) && At("fin-right") == null && Where(At("fin-left")) == was[2], "after a restart: number where it was put, right crest still off, left crest untouched" + Warned());
        Edit(j => j["fingerprint"] = "0000000000000000");
        yield return Again();
        Say(Near(At("nose-left"), was[1]) && bench.Design.Warnings.Count == 1, "aircraft changed, part still there: moved with its part" + Warned());
        Edit(j => Nose(j)["renderer"] = "a part that is gone");
        yield return Again();
        Say(Near(At("nose-left"), was[0]) && bench.Design.Warnings.Count == 1, "aircraft changed, part gone: worked out afresh" + Warned());
        var twin = bench.Airframe.Surface.Renderers.GroupBy(r => (r.Part, r.Name)).FirstOrDefault(g => g.Count() > 1)?.Key;
        if (twin is { } t)
        {
            Edit(j => { Nose(j)["renderer"] = t.Name; Nose(j)["part"] = t.Part; });
            yield return Again();
            Say(Near(At("nose-left"), was[0]) && bench.Design.Warnings.Count == 1, "aircraft changed, two parts of that name: worked out afresh" + Warned());
        }
        else log("profile test: no two parts here share a name; that case not tried");
        File.WriteAllText(file, good);
        Edit(j => Nose(j)["position"] = new Newtonsoft.Json.Linq.JArray(0f, 40f, 0f));
        yield return Again();
        Say(Near(At("nose-left"), was[0]) && bench.Design.Warnings.Count == 1, "a place in thin air: passed over" + Warned());
        File.WriteAllText(file, good);
        Edit(j => { ((Newtonsoft.Json.Linq.JArray)j["spots"]).Clear(); var p = At("fin-left").Frame.At; j["exclude"] = new Newtonsoft.Json.Linq.JArray(new Newtonsoft.Json.Linq.JObject { ["min"] = new Newtonsoft.Json.Linq.JArray(-99, p.y - 0.2f, p.z - 0.2f), ["max"] = new Newtonsoft.Json.Linq.JArray(99, p.y + 0.2f, p.z + 0.2f) }); });
        yield return Again();
        Say(!Near(At("fin-left"), was[2]), $"skin barred where the crest was: crest now {Where(At("fin-left"))}{(At("fin-left") == null ? ", instead " + string.Join(", ", bench.Design.EmblemSpots.Select(s => s.Id)) : "")}");
        File.WriteAllText(file, good.Substring(0, good.Length / 2));
        yield return Again();
        Say(Near(At("nose-left"), was[0]), "half a file: ignored, all worked out");
        File.WriteAllText(file, good);
        Edit(j => j["profileVersion"] = 99);
        yield return Again();
        Say(Near(At("nose-left"), was[0]), "a file from a newer mod: ignored");
        File.WriteAllText(file, good);
        LiveryProfiles.Reload();
        string held = null;
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read)) held = LiveryProfiles.ClearSpot(key, "fin-right");
        Say(held.StartsWith("Could not") && File.ReadAllText(file) == good, "the file cannot be written: said so, and the old one is whole: " + held);
        LiveryProfiles.Reload();
        log("profile test: " + LiveryProfiles.ClearSpot(key, "nose-left"));
        yield return Again();
        Say(Near(At("nose-left"), was[0]) && At("fin-right") == null, "one mark cleared: back where the mod puts it, the other correction holds");
        LiveryProfiles.ClearSpot(key, "fin-right");
        yield return Again();
        Say(Near(At("fin-left"), was[2]) && At("fin-right") != null, "all cleared: as at the start");
        foreach (var x in new[] { file, note, file + ".tmp" }) if (File.Exists(x)) File.Delete(x);
        LiveryProfiles.Reload();
    }

    /// <summary>-noahCrests: every figure on every field at 64 and 32 pixels, and how often crests of a batch look alike.</summary>
    private static void Crests(Action<string> log, string outDir)
    {
        foreach (int size in new[] { 64, 32 })
        {
            var sheet = new LiveryStudio.Sheet(size, size, 20);
            for (int f = 0; f < CrestDesign.Figures.Length; f++)
                for (int k = 0; k < 20; k++)
                {
                    var d = CrestDesign.Parse($"{CrestDesign.Figures[f]}, {CrestDesign.Fields[k % 5]}, {CrestDesign.Frames[(k / 5 + f) % 3]}, {CrestDesign.Devices[(k + f) % 6]}", out _);
                    var px = d.Paint(Color.HSVToRGB((f * 5 + k) * 0.13f % 1f, 0.7f, 0.85f), CrestDesign.Schemes[k / 5], size);
                    var paint = k % 2 == 0 ? new Color(0.55f, 0.58f, 0.6f) : new Color(0.2f, 0.22f, 0.25f);
                    sheet.Add(px.Select(c => (Color32)Color.Lerp(paint, new Color32(c.r, c.g, c.b, 255), c.a / 255f)).ToArray());
                }
            sheet.Save(Path.Combine(outDir, $"crests-{size}.png"));
        }
        foreach (var figure0 in CrestDesign.Figures)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            new CrestDesign { Figure = figure0, Frame = "line", Device = "star" }.Paint(Color.red, "lightOnColour", 1024);
            log($"crests: {figure0} at 1024 pixels in {sw.ElapsedMilliseconds} ms");
        }
        int alike = 0, sameStyle = 0, figure = 0;
        for (int batch = 0; batch < 200; batch++)
        {
            var got = Enumerable.Range(0, 12).Select(i => batch * 12 + i + 1).Select(i => (CrestDesign.Of(Emblem.Seed("Seed " + i)), LiveryStyle.Pick(i, i, i, Color.red).Name)).ToList();
            alike += 12 - got.Select(x => x.Item1.Silhouette).Distinct().Count(); figure += 12 - got.Select(x => x.Item1.Figure).Distinct().Count(); sameStyle += 12 - got.Select(x => x.Name).Distinct().Count();
        }
        log($"crests: in batches of 12 squadrons, repeats on average: figure, field and frame {alike / 200f:0.0}; figure {figure / 200f:0.0}; paint style {sameStyle / 200f:0.0}");
    }

    /// <summary>-noahIdentity: a look survives being written down, one part can be rolled without the rest, pilots keep their numbers.</summary>
    private static void Identity(Action<string> log)
    {
        void Say(bool ok, string what) => log($"identity: {(ok ? "ok    " : "WRONG ")}{what}");
        LiverySpec Trip(LiverySpec x) => LiverySpec.Read(Newtonsoft.Json.Linq.JToken.Parse(x.ToJson().ToString()), new List<string>());
        {
            // Which way an emblem lies on each side: a picture by its file's word, a crest of the mod's own always to the nose.
            var said = new List<string>();
            var two = LiverySpec.Read(Newtonsoft.Json.Linq.JToken.Parse("{ \"emblem\": { \"orientation\": \"forward\", \"facing\": { \"a.png\": \"left\", \"b.png\": \"right\", \"other\": \"left\" } } }"), said);
            string Lie(LiveryRecipe r) => (r.Turned(true) ? "L" : "-") + (r.Turned(false) ? "R" : "-");
            LiveryRecipe With(LiverySpec x, string picture) => LiveryRecipe.For("Turn", Color.red, null, x).Wearing(picture);
            string got = $"{Lie(With(two, "a.png"))} {Lie(With(two, "B.png"))} {Lie(With(two, "c.png"))} {Lie(With(Trip(With(two, "a.png").ToSpec()), "b.png"))} {Lie(With(new LiverySpec(), "a.png"))} {Lie(With(new LiverySpec(), null).WithCrest(null))} {Lie(With(new LiverySpec { Orientation = "mirrored" }, "a.png"))}";
            Say(got == "-R L- -R L- -- L- -R" && said.Count == 0, $"emblems toward the nose, by picture, written down and read back: {got}{string.Concat(said)}");
        }
        int bad = 0; string firstBad = "";
        for (int k = 1; k <= 400; k++)
        {
            int seed = k % 2 == 0 ? k : Emblem.Seed("many " + k); // small ones, and as long as those made from names
            var who = LiverySubject.Of(seed);
            var a = who.Recipe();
            var said = new List<string>();
            var json = a.ToSpec().ToJson();
            var spec = LiverySpec.Read(k % 4 < 2 ? json : Newtonsoft.Json.Linq.JToken.Parse(json.ToString()), said); // rivals are read from memory, files from text
            var b = LiveryRecipe.For(who.Name, who.Colour, null, spec);
            if (who.Composed) b.WithCrest(spec);
            if (a.ToSpec().ToJson().ToString() != b.ToSpec().ToJson().ToString() || said.Count > 0) { bad++; if (firstBad == "") firstBad = $" seed {seed}: {string.Join(" ", said)} {a.ToSpec().ToJson()} became {b.ToSpec().ToJson()}"; }
        }
        Say(bad == 0, $"400 looks written down and read again: {bad} differ{firstBad}");
        var keys = new Dictionary<string, string[]> { ["palette"] = new[] { "palette", "seeds" }, ["pattern"] = new[] { "style", "seeds" }, ["trim"] = new[] { "trim", "leaderMarkings" }, ["crest"] = new[] { "emblem" }, ["crestColours"] = new[] { "emblem" }, ["numbers"] = new[] { "numbers", "serials", "personalMarks", "seeds" } };
        foreach (var part in LiveryOptions.Parts)
        {
            int leaked = 0, changed = 0; string what = "";
            for (int seed = 1; seed <= 60; seed++)
            {
                var who = LiverySubject.Of(seed);
                if (!who.Composed && part.StartsWith("crest")) continue;
                var from = who.Recipe().ToSpec();
                var spec = Trip(from);
                spec.Reroll(part, seed * 77 + 5);
                who.Wear(spec);
                Newtonsoft.Json.Linq.JObject x = from.ToJson(), y = who.Recipe().ToSpec().ToJson();
                var moved = x.Properties().Select(p => p.Name).Union(y.Properties().Select(p => p.Name)).Where(k => !Newtonsoft.Json.Linq.JToken.DeepEquals(x[k], y[k])).ToList();
                if (moved.Count > 0) changed++;
                var stray = moved.Except(keys[part]).ToList();
                if (stray.Count > 0) { leaked++; what = $" (seed {seed}: {string.Join(", ", stray)})"; }
            }
            Say(leaked == 0 && changed > 0, $"rolling the {part} again: changed {changed} of 60, touched something else in {leaked}{what}");
        }
        var made = LiverySubject.Of(7).Recipe();
        var all = made.NumberAll(new[] { "Fox", "Bear", "Elk" }, null);
        var kept = made.NumberAll(new[] { "Yak", "Elk", "Fox" }, null, new Dictionary<string, int> { ["Elk"] = all["Elk"], ["Fox"] = all["Fox"] });
        Say(kept["Elk"] == all["Elk"] && kept["Fox"] == all["Fox"] && kept.Values.Distinct().Count() == 3, $"a pilot replaced, the order changed: Fox {all["Fox"]} and {kept["Fox"]}, Elk {all["Elk"]} and {kept["Elk"]}, the new one {kept["Yak"]}");
        const string test = "NOAH test squadron";
        string was = made.ToSpec().ToJson().ToString();
        LiveryLooks.Save(test, made.ToSpec()); LiveryLooks.Reload();
        Say(LiveryLooks.Saved(test)?.ToJson().ToString() == was, "a look saved, all files read again: the same");
        LiveryLooks.Forget(test); LiveryLooks.Reload();
        Say(LiveryLooks.Saved(test) == null, "and forgotten");
    }

    private static IEnumerator Contact(LiveryBench bench, Action<string> log, string outDir, string key, int from, int to)
    {
        var sheet = new LiveryStudio.Sheet(640, 400, 3);
        var b = bench.Airframe.Surface.Bounds;
        var styles = new Dictionary<string, int>();
        for (int seed = from; seed <= to; seed++)
        {
            var who = LiverySubject.Of(seed);
            if (Arg("-noahStyles") != null && seed <= LiveryOptions.Styles.Length) who.Wear(new LiverySpec { Seed = seed, Style = LiveryOptions.Styles[seed - 1].Name }); // one of each
            var recipe = who.Recipe();
            yield return bench.Build(who, recipe);
            if (bench.Design == null) { log("lab: " + bench.Trouble); continue; }
            styles[recipe.Style.Name] = styles.TryGetValue(recipe.Style.Name, out int c) ? c + 1 : 1;
            log($"lab: seed {seed}: {recipe.Style.Name}, leader {bench.Design.LeaderMark}, crest {(object)recipe.Crest ?? who.Shape}, trim {string.Join("+", recipe.Style.Trim)}, {string.Join(" ", who.Pilots.Select(p => recipe.Write(p.Number)))}, {bench.BuildMs} ms {string.Join(" ", bench.Design.Notes)}");
            bench.Show(LiveryBench.Look.Painted, who.Pilots[Arg("-noahStyles") != null ? 1 : 0]);
            yield return null;
            sheet.Add(bench.Studio, Quarter, b.center, LiveryStudio.Fit(b, Quarter, Vector3.up, 1.6f));
        }
        log("lab: styles: " + string.Join(", ", styles.OrderByDescending(x => x.Value).Select(x => $"{x.Key} {x.Value}")));
        var share = new Dictionary<string, int>();
        for (int seed = 1; seed <= 4000; seed++) { string st = LiveryStyle.Pick(seed, seed, seed, Color.red).Name; share[st] = share.TryGetValue(st, out int c) ? c + 1 : 1; }
        log("lab: of 4000 seeds: " + string.Join(", ", share.OrderByDescending(x => x.Value).Select(x => $"{x.Key} {x.Value / 40f:0.0} %")));
        sheet.Save(Path.Combine(outDir, $"contact-{key}-{from}.jpg"));
    }

    /// <summary>
    /// The same artwork at the same places, put on in two ways: as a patch of the skin (what the mod does), and painted
    /// into the livery texture by where each of its pixels sits on the aircraft. First the test card, then a real crest.
    /// </summary>
    private static IEnumerator Compare(LiveryBench bench, Action<string> log, string outDir, string key)
    {
        var s = bench.Airframe.Surface;
        var b = s.Bounds;
        var crestOf = Squadrons.Handmade.FirstOrDefault(d => d.LoadedEmblem != null && (d.Squadron ?? "").Contains(Arg("-noahCompare") is { Length: > 0 } w && !w.StartsWith("-") ? w : "Cathedral"));
        LiveryImage crest = null;
        yield return LiveryForge.ReadCrest(crestOf?.LoadedEmblem, x => crest = x);
        foreach (var (label, art) in new[] { ("card", LiveryGlyphs.TestCard()), ("crest", crest) })
        {
            if (art == null) { log("lab: no crest to compare"); continue; }
            var shows = art.VisibleBounds();
            List<LiverySpot> spots = null;
            Color32[] baked = null, plain = null;
            int size = 2048;
            var job = Task.Run(() =>
            {
                var place = new LiveryPlacement(s);
                var none = new List<LiveryProfiles.Source>();
                var shape = LiveryMarkShape.Of(art, shows, 1f);
                spots = place.Put("emblem", shape, new[] { "stabilizers" }, "both", none, _ => { });
                spots.AddRange(place.Put("emblem", shape, new[] { "fuselage", "nose" }, "both", none, _ => { }));
                plain = Enumerable.Repeat(new Color32(150, 156, 162, 255), size * size).ToArray();
                var target = new LiveryImage(size, size, (Color32[])plain.Clone());
                LiveryMap map = null;
                for (int row = 0; row < size; row += 256)
                {
                    map = LiveryMap.Strip(s, size, row, 256, map);
                    for (int i = 0; i < 256 * size; i++)
                    {
                        if (!map.Covered[i]) continue;
                        foreach (var spot in spots)
                        {
                            var f = spot.Frame;
                            Vector3 d = map.Position[i] - f.At;
                            float x = Vector3.Dot(d, f.Right) / f.Width + 0.5f, y = Vector3.Dot(d, f.Up) / f.Height + 0.5f;
                            if (x < 0f || x > 1f || y < 0f || y > 1f || Mathf.Abs(Vector3.Dot(d, f.Normal)) > f.Depth || Vector3.Dot(map.Normal[i], f.Normal) < 0.5f) continue;
                            target.Over(i % size, row + i / size, art.At(shows.x + x * shows.width, shows.y + y * shows.height));
                        }
                    }
                }
                baked = target.Px;
            });
            while (!job.IsCompleted) yield return null;
            if (job.IsFaulted) { log("lab: compare failed: " + job.Exception.GetBaseException()); yield break; }
            var texPlain = LiveryImage.Upload(new LiveryImage(size, size, plain).Mips(), size, size, "plain"); var texBaked = LiveryImage.Upload(new LiveryImage(size, size, baked).Mips(), size, size, "baked");
            var texArt = LiveryImage.Upload(art.Mips(), art.W, art.H, "art", sharp: true); var mat = LiveryForge.MarkMaterial(texArt);
            foreach (var spot in spots.Where(x => x.Id.EndsWith("left") || x.Id.EndsWith("right")))
            {
                var f = spot.Frame;
                var sheet = new LiveryStudio.Sheet(480, 400, 5);
                foreach (bool patch in new[] { true, false })
                {
                    bench.Studio.Wear(patch ? texPlain : texBaked);
                    var hung = new List<GameObject>();
                    if (patch)
                        foreach (var x in spots) foreach (var p in LiveryDecals.Project(s, x.Frame, shows, new Color32(255, 255, 255, 255), out _)) hung.Add(bench.Studio.Attach(p, mat));
                    yield return null;
                    sheet.Add(bench.Studio, f.Normal, f.At, f.Height * 1.5f);                                     // broadside
                    sheet.Add(bench.Studio, f.Normal * 0.22f + Vector3.forward, f.At, f.Height * 1.8f);           // grazing
                    sheet.Add(bench.Studio, new Vector3(-f.Normal.x, f.Normal.y, f.Normal.z), f.At, f.Height * 3f); // the other side
                    sheet.Add(bench.Studio, f.Normal + f.Right * 0.15f, f.At + f.Up * f.Height * 0.2f, f.Height * 0.5f); // close
                    sheet.Add(bench.Studio, f.Normal + Vector3.up * 0.2f, b.center, b.size.z * 1.6f);              // distant
                    foreach (var g in hung) bench.Studio.Remove(g);
                }
                sheet.Save(Path.Combine(outDir, $"compare-{key}-{label}-{spot.Id}.jpg"));
                log($"lab: compared {label} at {spot.Id}: {f.Width:0.00} x {f.Height:0.00} m, facing {f.Normal}");
            }
            foreach (var o in new UnityEngine.Object[] { texPlain, texBaked, texArt, mat }) UnityEngine.Object.Destroy(o);
            bench.Studio.Wear(bench.Stock);
        }
    }
}
