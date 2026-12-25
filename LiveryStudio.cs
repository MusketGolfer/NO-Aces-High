using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Rendering.Universal;

namespace NOAcesHigh;

/// <summary>
/// An aircraft on its own in an empty room: the skin and structure of a prefab copied into plain renderers (no physics,
/// no pilot, no scripts), with its own lights and camera. The livery tools look at aircraft here, so no live aircraft is
/// ever moved for a picture. Materials are copies too: nothing the game owns is changed.
/// </summary>
internal sealed class LiveryStudio : IDisposable
{
    private const int Layer = 1; // the game's renderer leaves transparent things on unused layers undrawn
    private static readonly int LiveryId = Shader.PropertyToID("_Livery");

    public readonly GameObject Root;
    public readonly Dictionary<int, Transform> Hosts = new(); // LiverySurface renderer index -> its copy here
    public readonly LiverySurface Surface;
    private readonly Camera _cam;
    private readonly Light _key, _fill;
    private readonly List<UnityEngine.Object> _owned = new();
    private readonly List<Material> _skins = new();

    internal LiveryStudio(GameObject prefab, LiverySurface surface)
    {
        Surface = surface;
        Root = new GameObject("NOAH livery studio") { hideFlags = HideFlags.DontSave };
        Root.transform.position = new Vector3(0f, 3000f, 0f);
        var pose = new LiverySurface.FlightPose(prefab);
        var left = surface.Renderers.Select((r, i) => (r, i)).ToList();
        foreach (var (r, isSkin) in LiverySurface.Shown(prefab))
        {
            var go = new GameObject(r.name) { layer = Layer };
            go.transform.SetParent(Root.transform, false);
            Matrix4x4 m = pose.ToAircraft(r.transform);
            Place(go.transform, m);
            go.AddComponent<MeshFilter>().sharedMesh = r.GetComponent<MeshFilter>().sharedMesh;
            var mr = go.AddComponent<MeshRenderer>();
            var mats = r.sharedMaterials.Select(x => x == null ? null : new Material(x)).ToArray();
            foreach (var x in mats)
            {
                if (x == null) continue;
                _owned.Add(x);
                if (x.HasProperty(LiveryId)) _skins.Add(x);
                if (x.HasProperty("_HitPoints")) x.SetFloat("_HitPoints", 100f);
            }
            mr.sharedMaterials = mats;
            if (!isSkin) continue;
            int at = left.FindIndex(k => k.r.Name == r.name && k.r.MeshName == r.GetComponent<MeshFilter>().sharedMesh.name && Close(k.r.ToAircraft, m));
            if (at >= 0) { Hosts[left[at].i] = go.transform; left.RemoveAt(at); }
        }
        var camGo = new GameObject("NOAH studio camera") { hideFlags = HideFlags.DontSave };
        camGo.transform.SetParent(Root.transform, false);
        _cam = camGo.AddComponent<Camera>();
        _cam.enabled = false;
        _cam.cullingMask = 1 << Layer;
        _cam.clearFlags = CameraClearFlags.SolidColor;
        _cam.backgroundColor = new Color(0.36f, 0.42f, 0.5f);
        _cam.nearClipPlane = 0.1f; _cam.farClipPlane = 600f; _cam.fieldOfView = 24f;
        _cam.allowMSAA = true;
        var extra = _cam.GetUniversalAdditionalCameraData();
        extra.renderPostProcessing = false;
        extra.renderShadows = false;
        _key = Lamp("key", new Vector3(38f, -35f, 0f), 1.5f);
        _fill = Lamp("fill", new Vector3(-25f, 145f, 0f), 0.55f);
        Root.SetActive(false); // only there while a picture is taken
    }

    private static bool Close(Matrix4x4 a, Matrix4x4 b) { for (int i = 0; i < 16; i++) if (Mathf.Abs(a[i] - b[i]) > 0.002f) return false; return true; }

    /// <summary>A transform from a matrix (parts here are moved, turned and scaled, never sheared by more than a hair).</summary>
    private static void Place(Transform t, Matrix4x4 m)
    {
        t.localPosition = m.GetColumn(3);
        Vector3 x = m.GetColumn(0), y = m.GetColumn(1), z = m.GetColumn(2);
        // Many right-hand parts are left-hand ones mirrored; a turn alone cannot say that, so one axis is counted backwards.
        t.localRotation = Quaternion.LookRotation(z, y);
        t.localScale = new Vector3(Vector3.Dot(Vector3.Cross(y, z), x) < 0f ? -x.magnitude : x.magnitude, y.magnitude, z.magnitude);
    }

    private Light Lamp(string name, Vector3 turn, float power)
    {
        var go = new GameObject("NOAH studio " + name) { hideFlags = HideFlags.DontSave };
        go.transform.SetParent(Root.transform, false);
        go.transform.localEulerAngles = turn;
        var l = go.AddComponent<Light>();
        l.type = LightType.Directional; l.intensity = power; l.color = Color.white; l.shadows = LightShadows.None; l.enabled = false;
        return l;
    }

    internal void Wear(Texture livery) { foreach (var m in _skins) m.SetTexture(LiveryId, livery); }

    internal Texture Worn => _skins.Count > 0 ? _skins[0].GetTexture(LiveryId) : null;

    internal Material SkinMaterial => _skins.FirstOrDefault();

    /// <summary>Hangs a patch on its part. The studio owns the mesh.</summary>
    internal GameObject Attach(LiveryPatch p, Material mat)
    {
        if (!Hosts.TryGetValue(p.Rend, out var host)) return null;
        var mesh = LiveryDecals.ToMesh(p, "studio mark");
        _owned.Add(mesh);
        var go = new GameObject("mark") { layer = Layer };
        go.transform.SetParent(host, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go;
    }

    /// <summary>Lines in the aircraft's own frame (pairs of points).</summary>
    internal GameObject Lines(List<Vector3> points, Vector2 uv, Material mat)
    {
        var mesh = new Mesh { name = "studio lines", hideFlags = HideFlags.DontSave };
        mesh.SetVertices(points);
        mesh.SetNormals(points.Select(_ => Vector3.up).ToList());
        mesh.SetUVs(0, points.Select(_ => uv).ToList());
        mesh.SetIndices(Enumerable.Range(0, points.Count).ToArray(), MeshTopology.Lines, 0);
        _owned.Add(mesh);
        var go = new GameObject("lines") { layer = Layer };
        go.transform.SetParent(Root.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        return go;
    }

    /// <summary>Removes something Attach or Lines made, with its mesh.</summary>
    internal void Remove(GameObject go)
    {
        if (go == null) return;
        var mesh = go.GetComponent<MeshFilter>()?.sharedMesh;
        if (mesh != null) { _owned.Remove(mesh); UnityEngine.Object.Destroy(mesh); }
        go.transform.SetParent(null); go.SetActive(false);
        UnityEngine.Object.Destroy(go);
    }

    internal void Own(UnityEngine.Object o) => _owned.Add(o);

    /// <summary>The size Shoot needs for all of a box to be in the picture, whatever its shape and wherever it is seen from.</summary>
    internal static float Fit(Bounds b, Vector3 from, Vector3 up, float aspect)
    {
        from = from.normalized;
        var turn = Quaternion.LookRotation(-from, Mathf.Abs(Vector3.Dot(from, up)) > 0.98f ? Vector3.forward : up);
        float tan = Mathf.Tan(12f * Mathf.Deg2Rad), away = 0f;
        for (int i = 0; i < 8; i++)
        {
            Vector3 c = Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1));
            float near = Vector3.Dot(c, from), x = Mathf.Abs(Vector3.Dot(c, turn * Vector3.right)) / aspect, y = Mathf.Abs(Vector3.Dot(c, turn * Vector3.up));
            away = Mathf.Max(away, near + Mathf.Max(x, y) / tan);
        }
        return 2f * tan * away * 1.02f;
    }

    /// <summary>One picture. from is the way to the camera in the aircraft's frame, look the point looked at, size the metres across the picture's height.</summary>
    internal void Shoot(RenderTexture into, Vector3 from, Vector3 look, float size, Vector3 up)
    {
        from = from.normalized;
        float away = size * 0.5f / Mathf.Tan(_cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        var t = _cam.transform;
        t.localPosition = look + from * away;
        t.localRotation = Quaternion.LookRotation(-from, Mathf.Abs(Vector3.Dot(from, up)) > 0.98f ? Vector3.forward : up);
        _cam.nearClipPlane = Mathf.Max(0.05f, away * 0.02f); _cam.farClipPlane = away + 200f;
        // The lamps stand by the camera, so every side is lit alike. The world's own lights are off for this one picture.
        _key.transform.rotation = t.rotation * Quaternion.Euler(28f, -30f, 0f);
        _fill.transform.rotation = t.rotation * Quaternion.Euler(-20f, 40f, 0f);
        var others = UnityEngine.Object.FindObjectsOfType<Light>().Where(l => l.enabled && l != _key && l != _fill).ToList();
        var ambient = (RenderSettings.ambientMode, RenderSettings.ambientLight, RenderSettings.fog);
        foreach (var l in others) l.enabled = false;
        _key.enabled = _fill.enabled = true;
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat; RenderSettings.ambientLight = new Color(0.42f, 0.44f, 0.47f); RenderSettings.fog = false;
        try
        {
            Root.SetActive(true);
            _cam.targetTexture = into;
            _cam.Render();
        }
        finally
        {
            _cam.targetTexture = null;
            Root.SetActive(false);
            _key.enabled = _fill.enabled = false;
            foreach (var l in others) if (l != null) l.enabled = true;
            (RenderSettings.ambientMode, RenderSettings.ambientLight, RenderSettings.fog) = ambient;
        }
    }

    public void Dispose()
    {
        if (Root != null) UnityEngine.Object.Destroy(Root);
        foreach (var o in _owned) if (o != null) UnityEngine.Object.Destroy(o);
        _owned.Clear();
    }

    // ---- pictures ----------------------------------------------------------------------------------------------

    /// <summary>Several views side by side in one file.</summary>
    internal sealed class Sheet
    {
        private readonly int _w, _h, _cols;
        private readonly List<Color32[]> _cells = new();
        internal Sheet(int cellWidth, int cellHeight, int columns) { _w = cellWidth; _h = cellHeight; _cols = columns; }

        internal void Add(LiveryStudio s, Vector3 from, Vector3 look, float size, Vector3? up = null)
        {
            var rt = RenderTexture.GetTemporary(_w, _h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 4);
            s.Shoot(rt, from, look, size, up ?? Vector3.up);
            var flat = RenderTexture.GetTemporary(_w, _h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(rt, flat);
            var prev = RenderTexture.active;
            RenderTexture.active = flat;
            var tex = new Texture2D(_w, _h, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, _w, _h), 0, 0, false);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt); RenderTexture.ReleaseTemporary(flat);
            _cells.Add(tex.GetPixels32());
            UnityEngine.Object.Destroy(tex);
        }

        internal void Add(Color32[] cell) => _cells.Add(cell);

        internal void Add(Texture source)
        {
            float k = Mathf.Min(_w / (float)source.width, _h / (float)source.height);
            int w = Mathf.Max(1, (int)(source.width * k)), h = Mathf.Max(1, (int)(source.height * k));
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(source, rt);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            var px = tex.GetPixels32();
            UnityEngine.Object.Destroy(tex);
            var cell = new Color32[_w * _h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { var c = px[y * w + x]; c.a = 255; cell[(y + (_h - h) / 2) * _w + x + (_w - w) / 2] = c; }
            _cells.Add(cell);
        }

        internal void Save(string path)
        {
            if (_cells.Count == 0) return;
            int rows = (_cells.Count + _cols - 1) / _cols;
            var tex = new Texture2D(_w * _cols, _h * rows, TextureFormat.RGB24, false);
            var all = new Color32[_w * _cols * _h * rows];
            for (int i = 0; i < _cells.Count; i++)
            {
                int cx = i % _cols * _w, cy = (rows - 1 - i / _cols) * _h;
                for (int y = 0; y < _h; y++) Array.Copy(_cells[i], y * _w, all, (cy + y) * _w * _cols + cx, _w);
            }
            tex.SetPixels32(all);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, path.EndsWith(".png") ? tex.EncodeToPNG() : tex.EncodeToJPG(90));
            UnityEngine.Object.Destroy(tex);
        }
    }

    // ---- the aircraft's own paint -----------------------------------------------------------------------------

    /// <summary>One of the aircraft's stock liveries, through the game's asset system; release with the returned action.</summary>
    internal static IEnumerator Stock(AircraftDefinition def, int index, Action<Texture, Action> done)
    {
        var list = def.aircraftParameters != null ? def.aircraftParameters.liveries : null;
        if (list == null || index < 0 || index >= list.Count || list[index].assetReference == null) { done(null, null); yield break; }
        UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle<LiveryData> h;
        try { h = Addressables.LoadAssetAsync<LiveryData>(list[index].assetReference.RuntimeKey); }
        catch (Exception ex) { Plugin.Log.LogInfo($"Stock livery {index} of {def.unitName}: {ex.Message}"); done(null, null); yield break; }
        while (!h.IsDone) yield return null;
        if (h.Status != UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationStatus.Succeeded || h.Result == null) { done(null, null); yield break; }
        done(h.Result.Texture, () => Addressables.Release(h));
    }

    /// <summary>-noahPose: which parts of a flying aircraft sit otherwise than in its prefab, what moves them, and what it is painted with.</summary>
    internal static IEnumerator Pose(AircraftDefinition def, Action<string> log)
    {
        var prefab = def.unitPrefab;
        foreach (var mb in prefab.GetComponentsInChildren<MonoBehaviour>(true))
        {
            string n = mb != null ? mb.GetType().Name : "";
            if (n.Contains("Wing") || n.Contains("Fold") || n.Contains("Swing") || n.Contains("Livery")) log($"pose: {def.unitName}: {n} on {mb.name}: {JsonUtility.ToJson(mb).Substring(0, Math.Min(700, JsonUtility.ToJson(mb).Length))}");
        }
        foreach (var g in prefab.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.GetComponent<MeshFilter>()?.sharedMesh != null).SelectMany(r => r.sharedMaterials.Select(m => (r, m))).Where(x => x.m != null).GroupBy(x => x.m))
            log($"paint: {def.unitName}: {g.Key.name} [{g.Key.shader.name}] queue {g.Key.renderQueue} on {g.Count()} ({string.Join(",", g.Take(4).Select(x => x.r.name))}) {g.Sum(x => x.r.GetComponent<MeshFilter>().sharedMesh.vertexCount)} vertices; main {(g.Key.mainTexture != null ? g.Key.mainTexture.name + " " + g.Key.mainTexture.width : "-")}; livery {(g.Key.HasProperty(LiveryId) ? (g.Key.GetTexture(LiveryId)?.name ?? "empty") : "no slot")}");
        log($"paint: {def.unitName}: LOD groups {prefab.GetComponentsInChildren<LODGroup>(true).Length}, liveries {def.aircraftParameters?.liveries?.Count}");
        var groups = prefab.GetComponentsInChildren<LODGroup>(true).Select(g => g.GetLODs()).ToList();
        foreach (var g in prefab.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.GetComponent<MeshFilter>()?.sharedMesh != null).GroupBy(r =>
            $"{(r.enabled ? "on" : "off")}, {(r.gameObject.activeInHierarchy ? "active" : "inactive")}, levels {string.Join("+", groups.SelectMany(l => l.Select((x, i) => (x, i))).Where(x => x.x.renderers.Contains(r)).Select(x => x.i))}"))
            log($"shown: {def.unitName}: {g.Key}: {g.Count()} ({string.Join(",", g.OrderByDescending(r => r.GetComponent<MeshFilter>().sharedMesh.vertexCount).Take(5).Select(r => r.name))})");
        if (Environment.GetCommandLineArgs().Contains("-noahPrefabOnly")) yield break;
        FactionHQ hq = Factions.HQFor(Side.BDF) ?? FactionRegistry.GetAllHQs().FirstOrDefault(h => h != null);
        var a = AceSpawner.SpawnPlain(def, hq, new GlobalPosition(-12000f, 6000f, 12000f), Quaternion.identity, 200f, "Pose");
        if (a == null) { log("pose: no spawn"); yield break; }
        yield return new WaitForSecondsRealtime(7f);
        var was = prefab.GetComponentsInChildren<UnitPart>(true).GroupBy(x => x.name).ToDictionary(g => g.Key, g => g.First());
        Transform root = a.partLookup[0].transform, proot = was.TryGetValue(a.partLookup[0].name, out var pr) ? pr.transform : prefab.transform;
        foreach (var part in a.partLookup)
        {
            if (part == null || !was.TryGetValue(part.name, out var w)) continue;
            var d = Quaternion.Inverse(Quaternion.Inverse(proot.rotation) * w.transform.rotation) * (Quaternion.Inverse(root.rotation) * part.transform.rotation);
            d.ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 180f) angle = 360f - angle;
            if (angle > 3f) log($"pose: {def.unitName}: {part.name} turned {angle:0.0} deg about its {axis}, moved {(root.InverseTransformPoint(part.transform.position) - proot.InverseTransformPoint(w.transform.position)).magnitude:0.00} m");
        }
        log($"pose: {def.unitName}: {a.partLookup.Count} parts, gear down {a.gearDeployed}");
    }
}
