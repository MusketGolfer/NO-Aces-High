using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// An airframe's outside as the livery tools see it, read from its prefab (never from a live aircraft, whose rudders are
/// deflected and whose parts may have left the hierarchy): every triangle that wears the livery, every other visible
/// triangle (canopy, sensors, structure) that can hide it, and a ray tree over both. Everything is in the aircraft's
/// frame: metres, x right, y up, z forward.
/// </summary>
internal sealed class LiverySurface
{
    /// <summary>What a skin triangle belongs to. Protected skin is never marked.</summary>
    internal enum Region : byte { Fuselage, Fin, Wing, Protected }

    internal sealed class Rend
    {
        public string Name, Part, MeshName;
        public int Vertices;
        public bool Protected;         // a door, a wheel, a rotor: it moves or it is not there in flight
        public string Rule = "";       // the word in its name that says so
        public Matrix4x4 ToAircraft;   // the renderer's mesh space to the aircraft's frame, as it flies
        public Matrix4x4 InPart;       // the same to the frame of the part it belongs to: tells renderers of one name apart
        private Matrix4x4? _from;
        public Matrix4x4 FromAircraft => _from ??= ToAircraft.inverse;
        public bool Mirrored => ToAircraft.determinant < 0f;
    }

    public Rend[] Renderers;
    public List<LiveryMap.Tri> Skin;      // wears the livery
    public Region[] Regions;              // per skin triangle
    public List<Vector3> Hides;           // three corners per triangle: visible, but not livery skin
    public Bounds Bounds;                 // of the skin
    public string Fingerprint;            // the layout: renderer names, mesh sizes and where they sit
    public bool FixedPaint;               // no livery slot: it can take marks, but no paint
    private Tree _tree;

    /// <summary>The ray tree over skin (ids 0..Skin.Count-1) and everything else (after it). Built on first use; call from a worker.</summary>
    internal Tree Rays
    {
        get
        {
            if (_tree != null) return _tree;
            lock (this) return _tree ??= new Tree(Skin, Hides);
        }
    }

    internal bool IsSkin(int id) => id >= 0 && id < Skin.Count;

    // ---- reading it from the prefab (main thread, spread over frames) ------------------------------------

    private static readonly int LiveryId = Shader.PropertyToID("_Livery");
    private static readonly string[] ProtectedWords = { "gear", "door", "wheel", "strut", "nozzle", "rotor", "blade", "prop", "fan", "hub", "pylon", "glass", "canopy", "sensor", "turret", "gun", "cannon", "pitot", "probe", "antenna", "light", "ladder", "hook", "exhaust", "petal", "bayframe", "swash" };
    private static readonly string[] WeakWords = { "light", "fan", "prop", "hub", "gun", "cannon", "probe", "hook", "rotor", "blade", "sensor", "turret" };
    private static readonly string[] SkipShaders = { "/lod", "afterburner", "lasercone", "particle", "trail", "unlit", "sprite" };

    /// <summary>The prefab's renderers that show in flight.</summary>
    private static IEnumerable<MeshRenderer> Visible(GameObject prefab)
    {
        var lowDetail = new HashSet<Renderer>();
        foreach (var group in prefab.GetComponentsInChildren<LODGroup>(true))
        {
            var lods = group.GetLODs();
            for (int i = 1; i < lods.Length; i++)
                foreach (var r in lods[i].renderers)
                    if (r != null && !lods[0].renderers.Contains(r)) lowDetail.Add(r);
        }
        foreach (var r in prefab.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!r.enabled || lowDetail.Contains(r)) continue;
            string n = r.name.ToLowerInvariant();
            if (n.Contains("lod1") || n.Contains("lod2") || n.Contains("lod3") || n.EndsWith("_lod")) continue;
            bool on = true;
            for (Transform t = r.transform; t != null && t != prefab.transform; t = t.parent) if (!t.gameObject.activeSelf) { on = false; break; }
            if (on) yield return r;
        }
    }

    // Without a livery slot, the skin is whatever solid textured surface is not one of these.
    private static readonly string[] NotSkin = { "mechanical", "cockpit", "interior", "seat", "hotas", "tire", "wheel", "gear", "ground", "glass", "canopy", "nozzle", "metal", "screen", "pylon", "pilot", "gauge", "stick", "throttle", "weapon", "cannon", "structure", "honeycomb", "light" };

    private static bool HasLivery(Material m) => m != null && m.HasProperty(LiveryId) && m.GetTexture(LiveryId) != null;

    /// <summary>
    /// The texture the aircraft's outside is painted with, null if its paint is fixed. Some add-on aircraft use the same
    /// kind of material for the cockpit, the gear and the nozzles, each with a texture laid out differently: the one on
    /// most of the model is the livery, the others are left alone.
    /// </summary>
    private static Texture MainLivery(List<MeshRenderer> visible)
    {
        // How much of the aircraft a part is, roughly: the size of the box round it.
        static float Size(MeshRenderer r) => r.GetComponent<MeshFilter>()?.sharedMesh is { } m ? Vector3.Scale(m.bounds.size, r.transform.lossyScale).sqrMagnitude : 0f;
        var best = visible.Where(r => r.GetComponentInParent<LandingGear>(true) == null).SelectMany(r => r.sharedMaterials.Where(HasLivery).Select(m => m.GetTexture(LiveryId)).Distinct().Select(tex => (tex, size: Size(r))))
            .GroupBy(x => x.tex).Select(g => (tex: g.Key, size: g.Sum(x => x.size))).OrderByDescending(g => g.size).ThenBy(g => g.tex.name, StringComparer.Ordinal).FirstOrDefault();
        // An add-on built on another aircraft may still have a few of its parts, with nothing of its own to paint.
        return best.tex != null && best.size > 0.12f * visible.Sum(Size) ? best.tex : null;
    }

    private static bool LooksLikeSkin(Renderer r, Material m) => m.renderQueue <= 2500 && m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null
        && !NotSkin.Any(w => m.name.ToLowerInvariant().Contains(w) || r.name.ToLowerInvariant().Contains(w));

    /// <summary>
    /// How the parts of a prefab sit in flight. Prefabs of aircraft with folding wings are stored folded; each such wing
    /// is turned about its hinge as the game does it (FoldingWing and AeroPart.SetHingeJoint). Swing wings are left forward.
    /// </summary>
    internal sealed class FlightPose
    {
        private static readonly System.Reflection.FieldInfo Part = HarmonyLib.AccessTools.Field(typeof(FoldingWing), "part"),
            Anchor = HarmonyLib.AccessTools.Field(typeof(FoldingWing), "anchor"), MaxAngle = HarmonyLib.AccessTools.Field(typeof(FoldingWing), "maxAngle");
        private readonly Matrix4x4 _toRoot;
        private readonly Transform _root;
        private readonly List<(Transform part, Matrix4x4 turn)> _folds = new();
        public int Folds => _folds.Count;

        internal FlightPose(GameObject prefab)
        {
            _root = prefab.transform;
            _toRoot = _root.worldToLocalMatrix;
            foreach (var f in prefab.GetComponentsInChildren<FoldingWing>(true))
            {
                var part = (Part?.GetValue(f) as Component)?.transform;
                var anchor = Anchor?.GetValue(f) as Transform;
                if (part == null || anchor == null || MaxAngle == null) continue;
                Matrix4x4 above = anchor.parent != null ? anchor.parent.localToWorldMatrix : Matrix4x4.identity;
                Matrix4x4 open = above * Matrix4x4.TRS(anchor.localPosition, Quaternion.Euler(0f, 0f, (float)MaxAngle.GetValue(f)), anchor.localScale);
                _folds.Add((part, open * anchor.worldToLocalMatrix));
            }
        }

        internal Matrix4x4 ToAircraft(Transform t)
        {
            Matrix4x4 m = t.localToWorldMatrix;
            foreach (var (part, turn) in _folds) if (t == part || t.IsChildOf(part)) m = turn * m;
            return _toRoot * m;
        }
    }

    /// <summary>The renderers a picture of the aircraft needs, and whether each wears the livery.</summary>
    internal static IEnumerable<(MeshRenderer, bool)> Shown(GameObject prefab)
    {
        var livery = MainLivery(Visible(prefab).ToList());
        bool fixedPaint = livery == null;
        foreach (var r in Visible(prefab))
        {
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            var mats = r.sharedMaterials.Where(m => m != null && m.shader != null).ToList();
            if (mats.Count == 0 || mats.Any(m => SkipShaders.Any(w => m.shader.name.ToLowerInvariant().Contains(w)) || m.name.StartsWith("GroundSupport"))) continue;
            yield return (r, mats.Any(m => fixedPaint ? LooksLikeSkin(r, m) : HasLivery(m) && m.GetTexture(LiveryId) == livery));
        }
    }

    /// <summary>Reads the prefab. The result (null if it has no readable skin) comes through done; problems go to log.</summary>
    internal static IEnumerator Read(GameObject prefab, Action<LiverySurface> done, Action<string> log)
    {
        var skin = new List<LiveryMap.Tri>();
        var hides = new List<Vector3>();
        var rends = new List<Rend>();
        var parts = new List<string>();
        var paths = new List<string>();
        var pose = new FlightPose(prefab);
        var visible = Visible(prefab).ToList();
        var livery = MainLivery(visible);
        bool fixedPaint = livery == null;
        // The gear stands where the prefab has it (down); it hides nothing in flight.
        var gear = new HashSet<Transform>(prefab.GetComponentsInChildren<LandingGear>(true).Select(g => g.transform));
        // All meshes first, several at a time: one after the other takes a frame or two each.
        yield return LiveryMap.ReadAll(visible.Where(r => r.sharedMaterials.Any(m => m != null && m.shader != null && !SkipShaders.Any(w => m.shader.name.ToLowerInvariant().Contains(w))))
            .Select(r => r.GetComponent<MeshFilter>()?.sharedMesh));
        int since = 0;
        foreach (var r in visible)
        {
            var mf = r != null ? r.GetComponent<MeshFilter>() : null;
            var mesh = mf != null ? mf.sharedMesh : null;
            if (mesh == null) continue;
            var mats = r.sharedMaterials;
            var skinned = new List<int>();
            var other = new List<int>();
            for (int s = 0; s < mats.Length && s < mesh.subMeshCount; s++)
            {
                if (mats[s] == null) continue;
                string shader = (mats[s].shader != null ? mats[s].shader.name : "").ToLowerInvariant();
                if (SkipShaders.Any(shader.EndsWith) || SkipShaders.Skip(1).Any(shader.Contains) || mats[s].name.StartsWith("GroundSupport")) continue;
                if (fixedPaint ? LooksLikeSkin(r, mats[s]) : HasLivery(mats[s]) && mats[s].GetTexture(LiveryId) == livery) skinned.Add(s); else other.Add(s);
            }
            bool onGear = false;
            string path = "";
            for (Transform t = r.transform; t != null; t = t.parent)
            {
                if (gear.Contains(t)) onGear = true;
                if (t == prefab.transform) break;
                path = t.name.ToLowerInvariant() + "/" + path;
                if (t.GetComponent<UnitPart>() != null) break; // names above the part it belongs to say nothing about it
            }
            if (onGear || skinned.Count == 0 && other.Count == 0) continue;

            LiveryMap.MeshData md = null;
            yield return LiveryMap.ReadMesh(mesh, x => md = x);
            if (r == null || prefab == null) { done(null); yield break; }
            if (md == null || md.Error != null) { log?.Invoke($"{r.name}: {md?.Error ?? "no data"}"); continue; }
            Matrix4x4 toAircraft = pose.ToAircraft(r.transform);
            if ((since += md.Positions.Length) > 12000) { since = 0; yield return null; if (r == null || prefab == null) { done(null); yield break; } }

            foreach (int s in other)
            {
                var t = md.SubmeshTriangles[s];
                for (int k = 0; k < t.Length; k++) hides.Add(toAircraft.MultiplyPoint3x4(md.Positions[t[k]]));
            }
            if (skinned.Count == 0) continue;
            var unitPart = r.GetComponentInParent<UnitPart>(true);
            string part = unitPart != null ? unitPart.name : r.name;
            int partIndex = parts.IndexOf(part);
            if (partIndex < 0) { parts.Add(part); partIndex = parts.Count - 1; }
            rends.Add(new Rend
            {
                Name = r.name, Part = part, MeshName = mesh.name, Vertices = mesh.vertexCount, ToAircraft = toAircraft,
                InPart = unitPart != null ? unitPart.transform.worldToLocalMatrix * r.transform.localToWorldMatrix : Matrix4x4.identity,
            });
            paths.Add(path);
            foreach (int s in skinned)
            {
                var t = md.SubmeshTriangles[s];
                for (int k = 0; k + 2 < t.Length; k += 3)
                {
                    int i0 = t[k], i1 = t[k + 1], i2 = t[k + 2];
                    var tri = new LiveryMap.Tri
                    {
                        A = toAircraft.MultiplyPoint3x4(md.Positions[i0]), B = toAircraft.MultiplyPoint3x4(md.Positions[i1]), C = toAircraft.MultiplyPoint3x4(md.Positions[i2]),
                        Part = (ushort)(partIndex + 1), Rend = (ushort)(rends.Count - 1),
                    };
                    Vector3 face = Vector3.Cross(tri.B - tri.A, tri.C - tri.A);
                    if (face.sqrMagnitude < 1e-14f) continue; // no area
                    if (md.Normals != null)
                    {
                        // A normal turns with the inverse transpose (parts are scaled unevenly, some are mirrored).
                        tri.Na = Normal(toAircraft, md.Normals[i0]); tri.Nb = Normal(toAircraft, md.Normals[i1]); tri.Nc = Normal(toAircraft, md.Normals[i2]);
                    }
                    else tri.Na = tri.Nb = tri.Nc = face.normalized;
                    if (md.Uv0 != null) { tri.A0 = md.Uv0[i0]; tri.B0 = md.Uv0[i1]; tri.C0 = md.Uv0[i2]; }
                    skin.Add(tri);
                }
            }
        }
        LiveryMap.ForgetMeshes();
        // A word most of the parts share is the aircraft's name, not what a part is ("LightHeli_Fuselage", "Gunship_Wing").
        var notes = new List<string>();
        var words = ProtectedWords.ToList();
        void Ignore(string w, string why) { words.Remove(w); notes.Add($"\"{w}\" in a part's name is not taken as a reason to keep off it here: {why}"); }
        foreach (var w in ProtectedWords)
        {
            int n = paths.Count(p => p.Contains(w));
            if (n > paths.Count * 0.5f) Ignore(w, $"{n} of {paths.Count} parts have it");
        }
        // Some words are a weak guess ("fan" in fantail, "gun" in gunship). One that would bar a good part of the outside is wrong.
        var size = new float[rends.Count];
        foreach (var t in skin) size[t.Rend] += Vector3.Cross(t.B - t.A, t.C - t.A).magnitude * 0.5f;
        float whole = Mathf.Max(size.Sum(), 1e-3f);
        foreach (var w in WeakWords.Where(words.Contains).ToList())
        {
            float share = Enumerable.Range(0, rends.Count).Where(i => words.First(x => paths[i].Contains(x) || x == w) == w && paths[i].Contains(w)).Sum(i => size[i]) / whole;
            if (share > 0.25f) Ignore(w, $"it would bar {share:P0} of the skin");
        }
        for (int i = 0; i < rends.Count; i++) { rends[i].Rule = words.FirstOrDefault(paths[i].Contains) ?? ""; rends[i].Protected = rends[i].Rule != ""; }
        if (skin.Count == 0)
        {
            var biggest = visible.Where(r => r != null && r.GetComponent<MeshFilter>()?.sharedMesh != null).OrderByDescending(r => r.GetComponent<MeshFilter>().sharedMesh.bounds.size.sqrMagnitude).Take(6);
            log?.Invoke($"no skin among {visible.Count} parts; livery {(livery != null ? livery.name : "none")}; the largest: " + string.Join("; ", biggest.Select(r => $"{r.name} [{string.Join(", ", r.sharedMaterials.Where(m => m != null).Select(m => $"{m.name}, {m.shader.name}, queue {m.renderQueue}, base {(m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap")?.name ?? "empty" : "no slot")}"))}]")));
            done(null);
            yield break;
        }
        var surface = new LiverySurface { Renderers = rends.ToArray(), Skin = skin, Hides = hides, Parts = parts.ToArray(), FixedPaint = fixedPaint, Notes = notes.ToArray() };
        surface.Fingerprint = Print(prefab);
        done(surface);
    }

    public string[] Parts;
    /// <summary>What was decided about names while reading, for the report.</summary>
    public string[] Notes = Array.Empty<string>();

    /// <summary>The share of the skin that takes no marks, and why: which word, on which parts, or what lies hidden.</summary>
    internal float Barred(out string why)
    {
        float all = 1e-3f, barred = 0f;
        var by = new Dictionary<string, (float area, Dictionary<string, float> on)>();
        for (int i = 0; i < Skin.Count; i++)
        {
            var t = Skin[i];
            float area = Vector3.Cross(t.B - t.A, t.C - t.A).magnitude * 0.5f;
            all += area;
            if (Regions[i] != Region.Protected) continue;
            barred += area;
            var r = Renderers[t.Rend];
            string rule = r.Protected ? $"\"{r.Rule}\" in the name" : "hidden, or closed off by a profile";
            if (!by.TryGetValue(rule, out var got)) got = (0f, new Dictionary<string, float>());
            got.on[r.Name] = (got.on.TryGetValue(r.Name, out float x) ? x : 0f) + area;
            by[rule] = (got.area + area, got.on);
        }
        float total = all;
        why = string.Join("; ", by.OrderByDescending(x => x.Value.area).Take(4).Select(x => $"{x.Key} {x.Value.area / total:P0} ({string.Join(", ", x.Value.on.OrderByDescending(o => o.Value).Take(3).Select(o => o.Key))}{(x.Value.on.Count > 3 ? $" and {x.Value.on.Count - 3} more" : "")})"));
        return barred / total;
    }

    private static Vector3 Normal(Matrix4x4 m, Vector3 n)
    {
        // Cofactor matrix: right for uneven and mirrored scales alike, without the division.
        Vector3 x = m.GetColumn(0), y = m.GetColumn(1), z = m.GetColumn(2);
        Vector3 v = Vector3.Cross(y, z) * n.x + Vector3.Cross(z, x) * n.y + Vector3.Cross(x, y) * n.z;
        return v.sqrMagnitude > 1e-20f ? v.normalized : Vector3.up;
    }

    /// <summary>
    /// A fingerprint of the layout, without reading a mesh: changes when an update moves, adds or reshapes a skinned part.
    /// </summary>
    internal static string Print(GameObject prefab)
    {
        var pose = new FlightPose(prefab);
        var all = Shown(prefab).Where(x => x.Item2).Select(x => (r: x.Item1, mesh: x.Item1.GetComponent<MeshFilter>().sharedMesh, m: pose.ToAircraft(x.Item1.transform))).ToList();
        unchecked
        {
            ulong h = 14695981039346656037UL;
            void Add(long v) { for (int i = 0; i < 8; i++) { h ^= (byte)(v >> (i * 8)); h *= 1099511628211UL; } }
            foreach (var x in all.OrderBy(x => x.r.name, StringComparer.Ordinal).ThenBy(x => x.m.m03).ThenBy(x => x.m.m13).ThenBy(x => x.m.m23))
            {
                foreach (char c in x.r.name + "/" + x.mesh.name) Add(c);
                Add(x.mesh.vertexCount);
                foreach (int k in new[] { 0, 1, 2, 4, 5, 6, 8, 9, 10, 12, 13, 14 }) Add((long)Math.Round(x.m[k] * 100.0));
            }
            return h.ToString("x16");
        }
    }

    /// <summary>The same aircraft with some skin barred from marks (a profile's exclusions). Shares everything else.</summary>
    internal LiverySurface Without(IEnumerable<LiveryProfile.Exclusion> exclusions)
    {
        var list = exclusions.Where(x => x != null).ToList();
        if (list.Count == 0) return this;
        var regions = (Region[])Regions.Clone();
        for (int i = 0; i < regions.Length; i++)
        {
            var r = Renderers[Skin[i].Rend];
            Vector3 c = (Skin[i].A + Skin[i].B + Skin[i].C) / 3f;
            foreach (var x in list)
            {
                bool named = !string.IsNullOrEmpty(x.Part) || !string.IsNullOrEmpty(x.Renderer), boxed = x.Min is { Length: 3 } && x.Max is { Length: 3 };
                if (!named && !boxed) continue;
                if (!string.IsNullOrEmpty(x.Part) && x.Part != r.Part || !string.IsNullOrEmpty(x.Renderer) && x.Renderer != r.Name) continue;
                if (boxed && (c.x < x.Min[0] || c.y < x.Min[1] || c.z < x.Min[2] || c.x > x.Max[0] || c.y > x.Max[1] || c.z > x.Max[2])) continue;
                regions[i] = Region.Protected;
                break;
            }
        }
        return new LiverySurface { Renderers = Renderers, Skin = Skin, Regions = regions, Hides = Hides, Bounds = Bounds, Fingerprint = Fingerprint, FixedPaint = FixedPaint, Parts = Parts, Notes = Notes, _tree = Rays };
    }

    /// <summary>The lowest and highest point of the fins (nothing if there are none).</summary>
    internal bool FinSpan(out float low, out float high)
    {
        low = float.MaxValue; high = float.MinValue;
        for (int i = 0; i < Skin.Count; i++)
        {
            if (Regions[i] != Region.Fin) continue;
            var t = Skin[i];
            low = Mathf.Min(low, Mathf.Min(t.A.y, Mathf.Min(t.B.y, t.C.y))); high = Mathf.Max(high, Mathf.Max(t.A.y, Mathf.Max(t.B.y, t.C.y)));
        }
        return high > low;
    }

    // ---- working out what is what (worker thread) ---------------------------------------------------------

    /// <summary>
    /// Turns every skin normal outward and sorts the triangles into fuselage, fin and wing by their shape alone: a fin
    /// is something thin that faces sideways, a wing something thin that faces up or down. Names only protect (gear doors, nozzles).
    /// </summary>
    internal void Classify()
    {
        var rays = Rays;
        int n = Skin.Count;
        var b = new Bounds(Skin[0].A, Vector3.zero);
        foreach (var t in Skin) { b.Encapsulate(t.A); b.Encapsulate(t.B); b.Encapsulate(t.C); }
        Bounds = b;
        float length = b.size.z;
        // Thin: a fin or a wing, not a fuselage. In proportion to the aircraft, so a transport's thick fin still counts.
        float thin = Mathf.Clamp(length * 0.032f, 0.22f, 1.3f);
        Regions = new Region[n];
        System.Threading.Tasks.Parallel.For(0, n, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 3 }, i =>
        {
            var t = Skin[i];
            Vector3 c = (t.A + t.B + t.C) / 3f, face = Vector3.Cross(t.B - t.A, t.C - t.A).normalized;
            Vector3 mean = t.Na + t.Nb + t.Nc;
            if (Vector3.Dot(face, mean) < 0f) face = -face;
            // Outward is the way out: the side where a ray leaves without meeting anything, or meets it later.
            float ahead = rays.Cast(c, face, 0.004f, 200f, out _), behind = rays.Cast(c, -face, 0.004f, 200f, out _);
            if (behind > ahead)
            {
                face = -face;
                t.Na = -t.Na; t.Nb = -t.Nb; t.Nc = -t.Nc;
                Skin[i] = t;
                (ahead, behind) = (behind, ahead);
            }
            var rend = Renderers[t.Rend];
            Regions[i] = rend.Protected || ahead < 0.15f ? Region.Protected
                : Mathf.Abs(face.x) > 0.45f && Mathf.Abs(face.y) < 0.86f && Thin(c - face * thin, face, Vector3.ProjectOnPlane(Vector3.up, face).normalized) ? Region.Fin
                : Mathf.Abs(face.y) > 0.8f && Thin(c - face * (thin * 1.5f), face, new Vector3(c.x < 0f ? -1f : 1f, 0f, 0f)) ? Region.Wing
                : Region.Fuselage;
        });
        // A short way in from the skin, is it open air again? Then the thing is thin. (Measuring to the next surface does
        // not work: many fuselages have a second wall just inside the first.)
        bool Thin(Vector3 inside, Vector3 face, Vector3 along) =>
            rays.Cast(inside, along, 0f, 200f, out _) >= 200f || rays.Cast(inside, -along, 0f, 200f, out _) >= 200f || rays.Cast(inside, -face, 0f, 200f, out _) >= 200f;
        // Fins come in pieces of some size and stand up: scraps of thin skin (strakes, intake lips, wing roots) are not fins.
        float cell = Mathf.Clamp(length * 0.02f, 0.25f, 0.8f);
        var cells = new Dictionary<(int, int, int), List<int>>();
        for (int i = 0; i < n; i++)
        {
            if (Regions[i] != Region.Fin) continue;
            var c = Key((Skin[i].A + Skin[i].B + Skin[i].C) / 3f);
            if (!cells.TryGetValue(c, out var list)) cells[c] = list = new List<int>();
            list.Add(i);
        }
        (int, int, int) Key(Vector3 p) => (Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.y / cell), Mathf.FloorToInt(p.z / cell));
        // Large triangles have centres far apart: their cells are joined through their corners.
        var seen = new HashSet<int>();
        var byCorner = new Dictionary<(int, int, int), List<int>>();
        for (int i = 0; i < n; i++)
            if (Regions[i] == Region.Fin)
                foreach (var p in new[] { Skin[i].A, Skin[i].B, Skin[i].C })
                {
                    var k = Key(p);
                    if (!byCorner.TryGetValue(k, out var list)) byCorner[k] = list = new List<int>();
                    list.Add(i);
                }
        var stack = new Stack<int>();
        var pieces = new List<(List<int> skin, float area)>();
        for (int start = 0; start < n; start++)
        {
            if (Regions[start] != Region.Fin || !seen.Add(start)) continue;
            var piece = new List<int>();
            float area = 0f, low = float.MaxValue, high = float.MinValue;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                piece.Add(i);
                var t = Skin[i];
                area += Vector3.Cross(t.B - t.A, t.C - t.A).magnitude * 0.5f;
                foreach (var p in new[] { t.A, t.B, t.C })
                {
                    low = Mathf.Min(low, p.y); high = Mathf.Max(high, p.y);
                    var k = Key(p);
                    if (byCorner.TryGetValue(k, out var near)) foreach (int j in near) if (seen.Add(j)) stack.Push(j);
                }
            }
            pieces.Add((piece, area >= length * length * 0.0012f && high - low >= length * 0.035f ? area : 0f));
        }
        // A ridge on the back is thin and stands up too, but it is small beside the fins.
        float most = pieces.Count > 0 ? pieces.Max(p => p.area) : 0f;
        foreach (var (piece, area) in pieces)
            if (area <= 0f || area < most * 0.3f) foreach (int i in piece) Regions[i] = Region.Fuselage;
    }

    // ---- rays ------------------------------------------------------------------------------------------------

    /// <summary>A bounding volume tree over triangles. Rays meet both faces of a triangle.</summary>
    internal sealed class Tree
    {
        private readonly Vector3[] _a, _e1, _e2;
        private readonly int[] _order;
        private readonly Vector3[] _min, _max;
        private readonly int[] _left, _count; // leaf: _count > 0 and _left = first in _order; else children _left, _left + 1
        private int _used;

        internal Tree(List<LiveryMap.Tri> skin, List<Vector3> hides)
        {
            int n = skin.Count + hides.Count / 3;
            _a = new Vector3[n]; _e1 = new Vector3[n]; _e2 = new Vector3[n];
            _order = new int[n];
            var centre = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 a, b, c;
                if (i < skin.Count) { a = skin[i].A; b = skin[i].B; c = skin[i].C; }
                else { int k = (i - skin.Count) * 3; a = hides[k]; b = hides[k + 1]; c = hides[k + 2]; }
                _a[i] = a; _e1[i] = b - a; _e2[i] = c - a; centre[i] = (a + b + c) / 3f; _order[i] = i;
            }
            int max = Mathf.Max(1, n * 2);
            _min = new Vector3[max]; _max = new Vector3[max]; _left = new int[max]; _count = new int[max];
            _used = 1;
            var todo = new Stack<(int node, int first, int count)>();
            todo.Push((0, 0, n));
            while (todo.Count > 0)
            {
                var (node, first, count) = todo.Pop();
                Vector3 lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity, clo = lo, chi = hi;
                for (int k = first; k < first + count; k++)
                {
                    int i = _order[k];
                    Vector3 a = _a[i], b = a + _e1[i], c = a + _e2[i];
                    lo = Vector3.Min(lo, Vector3.Min(a, Vector3.Min(b, c))); hi = Vector3.Max(hi, Vector3.Max(a, Vector3.Max(b, c)));
                    clo = Vector3.Min(clo, centre[i]); chi = Vector3.Max(chi, centre[i]);
                }
                _min[node] = lo; _max[node] = hi;
                Vector3 span = chi - clo;
                int axis = span.x > span.y && span.x > span.z ? 0 : span.y > span.z ? 1 : 2;
                if (count <= 4 || span[axis] < 1e-6f) { _left[node] = first; _count[node] = count; continue; }
                float mid = (clo[axis] + chi[axis]) * 0.5f;
                int split = first;
                for (int k = first; k < first + count; k++)
                    if (centre[_order[k]][axis] < mid) { (_order[k], _order[split]) = (_order[split], _order[k]); split++; }
                if (split == first || split == first + count) split = first + count / 2;
                _left[node] = _used;
                _used += 2;
                todo.Push((_left[node], first, split - first));
                todo.Push((_left[node] + 1, split, first + count - split));
            }
        }

        /// <summary>The distance to the first triangle met between near and far; far (and id -1) if none.</summary>
        internal float Cast(Vector3 from, Vector3 dir, float near, float far, out int id)
        {
            id = -1;
            float best = far;
            if (_a.Length == 0) return best;
            Vector3 inv = new(1f / (Mathf.Abs(dir.x) < 1e-9f ? 1e-9f : dir.x), 1f / (Mathf.Abs(dir.y) < 1e-9f ? 1e-9f : dir.y), 1f / (Mathf.Abs(dir.z) < 1e-9f ? 1e-9f : dir.z));
            var stack = _stack ??= new int[128];
            int top = 0;
            stack[top++] = 0;
            while (top > 0)
            {
                int node = stack[--top];
                float x1 = (_min[node].x - from.x) * inv.x, x2 = (_max[node].x - from.x) * inv.x;
                float y1 = (_min[node].y - from.y) * inv.y, y2 = (_max[node].y - from.y) * inv.y;
                float z1 = (_min[node].z - from.z) * inv.z, z2 = (_max[node].z - from.z) * inv.z;
                float enter = Math.Max(Math.Max(Math.Min(x1, x2), Math.Min(y1, y2)), Math.Min(z1, z2));
                float leave = Math.Min(Math.Min(Math.Max(x1, x2), Math.Max(y1, y2)), Math.Max(z1, z2));
                if (leave < near - 1e-4f || enter > leave + 1e-4f || enter > best) continue;
                if (_count[node] == 0)
                {
                    if (top + 2 > stack.Length) continue; // deeper than any real mesh
                    stack[top++] = _left[node]; stack[top++] = _left[node] + 1;
                    continue;
                }
                for (int k = _left[node]; k < _left[node] + _count[node]; k++)
                {
                    int i = _order[k];
                    Vector3 e1 = _e1[i], e2 = _e2[i], p = Vector3.Cross(dir, e2);
                    float det = Vector3.Dot(e1, p);
                    if (det > -1e-12f && det < 1e-12f) continue;
                    float f = 1f / det;
                    Vector3 s = from - _a[i];
                    float u = Vector3.Dot(s, p) * f;
                    if (u < -1e-5f || u > 1.00001f) continue;
                    Vector3 q = Vector3.Cross(s, e1);
                    float v = Vector3.Dot(dir, q) * f;
                    if (v < -1e-5f || u + v > 1.00001f) continue;
                    float t = Vector3.Dot(e2, q) * f;
                    if (t > near && t < best) { best = t; id = i; }
                }
            }
            return best;
        }

        [ThreadStatic] private static int[] _stack;
    }
}
