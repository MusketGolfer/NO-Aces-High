using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace NOAcesHigh;

/// <summary>
/// The livery map of an airframe: for each texel of its livery texture, where that texel sits on the aircraft.
///
/// The livery is one texture every skinned part samples, but the game's meshes are not CPU-readable, so nothing knew
/// which texels are the fin, the belly or a wingtip. The mesh data is still on the GPU: each part's vertex and index
/// buffers are read back (AsyncGPUReadback, no stall), parsed with the mesh's own vertex layout, and every triangle
/// that samples the livery is drawn into the texture's UV space on the CPU. Each covered texel then knows its part,
/// its position in the aircraft's frame (x right, y up, z forward) and which way it faces.
/// </summary>
internal sealed class LiveryMap
{
    public int Size;
    public int UvChannel;                 // which UV set the livery is drawn with (0 or 1)
    public string[] Parts;                // part names, index = Part[] value - 1
    public ushort[] Part;                 // 0 = no skin here
    public Vector3[] Position;            // aircraft frame, metres
    public Vector3[] Normal;              // aircraft frame
    // Texels the model uses in more than one place: the paint there shows on all of them. Many jets reuse one patch
    // of texture for both wings, or for a wing's top and bottom skin, so a pattern must be symmetric across the
    // centreline and top-versus-belly effects must stay off texels shared between the two.
    public const byte SharedLeftRight = 1, SharedTopBottom = 2, SharedParts = 4;
    public byte[] Shared;
    public Bounds Bounds;                 // of everything covered
    public float Coverage;                // share of texels covered

    // ---- reading meshes back from the GPU ---------------------------------------------------------------

    internal sealed class MeshData
    {
        public Vector3[] Positions, Normals;
        public Vector2[] Uv0, Uv1;
        public int[][] SubmeshTriangles; // per submesh, vertex indices (baseVertex applied)
        public string Error;
    }

    private static readonly Dictionary<Mesh, MeshData> MeshCache = new();

    /// <summary>Reads a mesh's positions, normals, UV0/UV1 and triangles from the GPU; result through done (Error set on failure).</summary>
    internal static IEnumerator ReadMesh(Mesh mesh, Action<MeshData> done)
    {
        if (MeshCache.TryGetValue(mesh, out var cached)) { done(cached); yield break; }
        var data = new MeshData();
        // The buffers are read as they are: switching a non-readable mesh's buffers to raw access cannot re-upload
        // them (no CPU copy), which leaves its index buffer null.

        int n = mesh.vertexCount;
        var attrs = mesh.GetVertexAttributes();
        var streams = attrs.Select(a => a.stream).Distinct().ToList();
        var streamBytes = new Dictionary<int, byte[]>();
        foreach (int stream in streams)
        {
            GraphicsBuffer vb = null;
            try { vb = mesh.GetVertexBuffer(stream); }
            catch (Exception ex) { data.Error = $"vertex buffer {stream}: {ex.Message}"; }
            if (vb == null) { data.Error ??= $"vertex buffer {stream}: none"; done(data); yield break; }
            var req = AsyncGPUReadback.Request(vb);
            while (!req.done) yield return null;
            if (req.hasError) { vb.Dispose(); data.Error = $"vertex readback {stream} failed"; done(data); yield break; }
            streamBytes[stream] = req.GetData<byte>().ToArray();
            vb.Dispose();
        }

        GraphicsBuffer ib = null;
        try { ib = mesh.GetIndexBuffer(); }
        catch (Exception ex) { data.Error = "index buffer: " + ex.Message; }
        if (ib == null) { data.Error ??= "index buffer: none"; done(data); yield break; }
        var ireq = AsyncGPUReadback.Request(ib);
        while (!ireq.done) yield return null;
        if (ireq.hasError) { ib.Dispose(); data.Error = "index readback failed"; done(data); yield break; }
        byte[] indexBytes = ireq.GetData<byte>().ToArray();
        ib.Dispose();

        try
        {
            data.Positions = ReadAttribute(mesh, attrs, streamBytes, VertexAttribute.Position, n, 3)?.Select(v => new Vector3(v[0], v[1], v[2])).ToArray();
            data.Normals = ReadAttribute(mesh, attrs, streamBytes, VertexAttribute.Normal, n, 3)?.Select(v => new Vector3(v[0], v[1], v[2])).ToArray();
            data.Uv0 = ReadAttribute(mesh, attrs, streamBytes, VertexAttribute.TexCoord0, n, 2)?.Select(v => new Vector2(v[0], v[1])).ToArray();
            data.Uv1 = ReadAttribute(mesh, attrs, streamBytes, VertexAttribute.TexCoord1, n, 2)?.Select(v => new Vector2(v[0], v[1])).ToArray();
            bool wide = mesh.indexFormat == IndexFormat.UInt32;
            data.SubmeshTriangles = new int[mesh.subMeshCount][];
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var sm = mesh.GetSubMesh(s);
                if (sm.topology != MeshTopology.Triangles) { data.SubmeshTriangles[s] = Array.Empty<int>(); continue; }
                var tris = new int[sm.indexCount];
                for (int k = 0; k < sm.indexCount; k++)
                {
                    int at = sm.indexStart + k;
                    int idx = wide ? BitConverter.ToInt32(indexBytes, at * 4) : BitConverter.ToUInt16(indexBytes, at * 2);
                    tris[k] = idx + sm.baseVertex;
                }
                data.SubmeshTriangles[s] = tris;
            }
            if (data.Positions == null) data.Error = "no positions";
        }
        catch (Exception ex) { data.Error = "parse: " + ex.Message; }
        MeshCache[mesh] = data;
        done(data);
    }

    /// <summary>One attribute for every vertex as floats (null if the mesh has none).</summary>
    private static float[][] ReadAttribute(Mesh mesh, VertexAttributeDescriptor[] attrs, Dictionary<int, byte[]> streams, VertexAttribute which, int n, int want)
    {
        var d = attrs.FirstOrDefault(a => a.attribute == which);
        if (d.dimension == 0 || !attrs.Any(a => a.attribute == which)) return null;
        int stride = mesh.GetVertexBufferStride(d.stream);
        int offset = mesh.GetVertexAttributeOffset(which);
        var bytes = streams[d.stream];
        int size = FormatSize(d.format);
        var result = new float[n][];
        for (int v = 0; v < n; v++)
        {
            var f = new float[want];
            for (int c = 0; c < Math.Min(want, d.dimension); c++)
                f[c] = ReadComponent(bytes, v * stride + offset + c * size, d.format);
            result[v] = f;
        }
        return result;
    }

    private static int FormatSize(VertexAttributeFormat f) => f switch
    {
        VertexAttributeFormat.Float32 or VertexAttributeFormat.UInt32 or VertexAttributeFormat.SInt32 => 4,
        VertexAttributeFormat.Float16 or VertexAttributeFormat.UNorm16 or VertexAttributeFormat.SNorm16 or VertexAttributeFormat.UInt16 or VertexAttributeFormat.SInt16 => 2,
        _ => 1,
    };

    private static float ReadComponent(byte[] b, int at, VertexAttributeFormat f) => f switch
    {
        VertexAttributeFormat.Float32 => BitConverter.ToSingle(b, at),
        VertexAttributeFormat.Float16 => Mathf.HalfToFloat(BitConverter.ToUInt16(b, at)),
        VertexAttributeFormat.UNorm16 => BitConverter.ToUInt16(b, at) / 65535f,
        VertexAttributeFormat.SNorm16 => Mathf.Max(BitConverter.ToInt16(b, at) / 32767f, -1f),
        VertexAttributeFormat.UNorm8 => b[at] / 255f,
        VertexAttributeFormat.SNorm8 => Mathf.Max((sbyte)b[at] / 127f, -1f),
        VertexAttributeFormat.UInt16 => BitConverter.ToUInt16(b, at),
        VertexAttributeFormat.SInt16 => BitConverter.ToInt16(b, at),
        VertexAttributeFormat.UInt8 => b[at],
        VertexAttributeFormat.SInt8 => (sbyte)b[at],
        VertexAttributeFormat.UInt32 => BitConverter.ToUInt32(b, at),
        VertexAttributeFormat.SInt32 => BitConverter.ToInt32(b, at),
        _ => 0f,
    };

    // ---- baking ------------------------------------------------------------------------------------------

    private static readonly int LiveryId = Shader.PropertyToID("_Livery");

    /// <summary>Every renderer of the aircraft (through its part list too: in jointed physics parts leave the hierarchy).</summary>
    internal static IEnumerable<Renderer> AllRenderers(Aircraft a)
    {
        var seen = new HashSet<Renderer>();
        foreach (var r in a.GetComponentsInChildren<Renderer>(true)) if (seen.Add(r)) yield return r;
        if (a.partLookup == null) yield break;
        foreach (var part in a.partLookup)
            if (part != null)
                foreach (var r in part.GetComponentsInChildren<Renderer>(true))
                    if (seen.Add(r)) yield return r;
    }

    internal static Texture LiveryTexture(Aircraft a)
    {
        foreach (var r in AllRenderers(a))
            foreach (var m in r.sharedMaterials)
                if (m != null && m.HasProperty(LiveryId) && m.GetTexture(LiveryId) is { } t) return t;
        return null;
    }

    /// <summary>A triangle that samples the livery, in the aircraft's frame, with both UV sets.</summary>
    internal struct Tri
    {
        public Vector3 A, B, C, Na, Nb, Nc;
        public Vector2 A0, B0, C0, A1, B1, C1;
        public ushort Part;
    }

    /// <summary>
    /// Reads every livery-sampling submesh of the aircraft (skipping LOD copies), as triangles in the aircraft frame.
    /// log gets one line per mesh that could not be read.
    /// </summary>
    internal static IEnumerator Collect(Aircraft a, List<Tri> tris, List<string> parts, Action<string> log)
    {
        Transform root = a.transform;
        foreach (var r in AllRenderers(a))
        {
            if (r is not MeshRenderer mr || !mr.enabled && !r.gameObject.activeInHierarchy) continue;
            string lname = r.name.ToLowerInvariant();
            if (lname.Contains("lod1") || lname.Contains("lod2") || lname.Contains("lod3") || lname.Contains("_lod")) continue;
            var mf = r.GetComponent<MeshFilter>();
            var mesh = mf != null ? mf.sharedMesh : null;
            if (mesh == null) continue;
            var mats = r.sharedMaterials;
            var skinned = new List<int>();
            for (int s = 0; s < mats.Length && s < mesh.subMeshCount; s++)
                if (mats[s] != null && mats[s].HasProperty(LiveryId) && mats[s].GetTexture(LiveryId) != null) skinned.Add(s);
            if (skinned.Count == 0) continue;

            MeshData md = null;
            yield return ReadMesh(mesh, x => md = x);
            if (md == null || md.Error != null) { log?.Invoke($"{r.name}: {md?.Error ?? "no data"} (readable {mesh.isReadable}, {mesh.vertexCount} vertices)"); continue; }

            string partName = r.GetComponentInParent<UnitPart>(true)?.name ?? r.name;
            int partIndex = parts.IndexOf(partName);
            if (partIndex < 0) { parts.Add(partName); partIndex = parts.Count - 1; }
            // The renderer's transform as it sits on the intact aircraft, in the aircraft's frame.
            Matrix4x4 toAircraft = root.worldToLocalMatrix * r.transform.localToWorldMatrix;
            int first = tris.Count;
            foreach (int s in skinned)
            {
                var t = md.SubmeshTriangles[s];
                for (int k = 0; k + 2 < t.Length; k += 3)
                {
                    int i0 = t[k], i1 = t[k + 1], i2 = t[k + 2];
                    var tri = new Tri
                    {
                        A = toAircraft.MultiplyPoint3x4(md.Positions[i0]),
                        B = toAircraft.MultiplyPoint3x4(md.Positions[i1]),
                        C = toAircraft.MultiplyPoint3x4(md.Positions[i2]),
                        Part = (ushort)(partIndex + 1),
                    };
                    Vector3 face = Vector3.Cross(tri.B - tri.A, tri.C - tri.A);
                    face = face.sqrMagnitude > 1e-12f ? face.normalized : Vector3.up;
                    if (md.Normals != null)
                    {
                        tri.Na = toAircraft.MultiplyVector(md.Normals[i0]).normalized;
                        tri.Nb = toAircraft.MultiplyVector(md.Normals[i1]).normalized;
                        tri.Nc = toAircraft.MultiplyVector(md.Normals[i2]).normalized;
                    }
                    else tri.Na = tri.Nb = tri.Nc = face;
                    if (md.Uv0 != null) { tri.A0 = md.Uv0[i0]; tri.B0 = md.Uv0[i1]; tri.C0 = md.Uv0[i2]; }
                    if (md.Uv1 != null) { tri.A1 = md.Uv1[i0]; tri.B1 = md.Uv1[i1]; tri.C1 = md.Uv1[i2]; }
                    tris.Add(tri);
                }
            }
            OrientOutward(tris, first, problems: log, name: r.name);
        }
    }

    /// <summary>
    /// Makes one mesh's normals point outward. Neither the stored normals nor the winding can be trusted to (the
    /// Compass and Alkyon store theirs pointing in, and the winding test flipped half the fleet), but a skin's normals,
    /// on balance, point away from the mesh's own centre: a wing's top skin sits above the wing's middle. If the
    /// area-weighted sum points inward, every normal of the mesh is flipped.
    /// </summary>
    private static void OrientOutward(List<Tri> tris, int first, Action<string> problems, string name)
    {
        if (tris.Count <= first) return;
        Vector3 centre = Vector3.zero;
        float total = 0f;
        for (int k = first; k < tris.Count; k++)
        {
            var t = tris[k];
            float area = Vector3.Cross(t.B - t.A, t.C - t.A).magnitude;
            centre += (t.A + t.B + t.C) / 3f * area;
            total += area;
        }
        if (total <= 0f) return;
        centre /= total;
        // Triangle by triangle: many models carry their skin twice, facing out and facing in (a double-sided copy
        // in the same mesh), so a vote over the whole mesh cannot settle it. Each triangle's normal is turned to
        // point away from the part's centre (a wing's top skin up, its bottom skin down).
        for (int k = first; k < tris.Count; k++)
        {
            var t = tris[k];
            Vector3 n = t.Na + t.Nb + t.Nc;
            if (Vector3.Dot(n, (t.A + t.B + t.C) / 3f - centre) >= 0f) continue;
            t.Na = -t.Na; t.Nb = -t.Nb; t.Nc = -t.Nc;
            tris[k] = t;
        }
    }

    /// <summary>Draws the triangles into UV space (one channel) at the given size. Pure CPU work: safe on a worker thread.</summary>
    internal static LiveryMap Bake(List<Tri> tris, string[] parts, int size, int channel)
    {
        var map = new LiveryMap
        {
            Size = size, UvChannel = channel, Parts = parts,
            Part = new ushort[size * size], Position = new Vector3[size * size], Normal = new Vector3[size * size], Shared = new byte[size * size],
        };
        var side = new sbyte[size * size];
        bool any = false;
        Bounds b = default;
        foreach (var t in tris)
        {
            Vector2 a = channel == 0 ? t.A0 : t.A1, bb = channel == 0 ? t.B0 : t.B1, c = channel == 0 ? t.C0 : t.C1;
            // Texel space (v up in UV is row up in the texture: row 0 is the bottom, as Texture2D stores it).
            Vector2 pa = a * size, pb = bb * size, pc = c * size;
            float area = (pb.x - pa.x) * (pc.y - pa.y) - (pc.x - pa.x) * (pb.y - pa.y);
            if (Mathf.Abs(area) < 1e-6f) continue;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.x, Mathf.Min(pb.x, pc.x)))), x1 = Mathf.Min(size - 1, Mathf.CeilToInt(Mathf.Max(pa.x, Mathf.Max(pb.x, pc.x))));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.y, Mathf.Min(pb.y, pc.y)))), y1 = Mathf.Min(size - 1, Mathf.CeilToInt(Mathf.Max(pa.y, Mathf.Max(pb.y, pc.y))));
            sbyte triSide = (sbyte)Math.Sign((t.A.x + t.B.x + t.C.x) / 3f);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float w0 = ((pb.x - px) * (pc.y - py) - (pc.x - px) * (pb.y - py)) / area;
                    float w1 = ((pc.x - px) * (pa.y - py) - (pa.x - px) * (pc.y - py)) / area;
                    float w2 = 1f - w0 - w1;
                    const float eps = -0.02f; // a hair of overlap so seams have no gaps
                    if (w0 < eps || w1 < eps || w2 < eps) continue;
                    int i = y * size + x;
                    Vector3 p = t.A * w0 + t.B * w1 + t.C * w2;
                    Vector3 n = (t.Na * w0 + t.Nb * w1 + t.Nc * w2).normalized;
                    bool write = map.Part[i] == 0;
                    if (!write)
                    {
                        if (side[i] != 0 && triSide != 0 && side[i] != triSide) map.Shared[i] |= SharedLeftRight;
                        float oy = map.Normal[i].y;
                        // Top and bottom only count as sharing a texel when they are apart: a double-sided copy of
                        // the same skin sits in the same place.
                        bool apart = (p - map.Position[i]).sqrMagnitude > 0.05f * 0.05f;
                        if (apart && (n.y > 0.35f && oy < -0.35f || n.y < -0.35f && oy > 0.35f)) map.Shared[i] |= SharedTopBottom;
                        if (map.Part[i] != t.Part) map.Shared[i] |= SharedParts;
                        // The texel keeps one place to stand for: the more upward-facing, then the right-hand one.
                        write = n.y > oy + 0.05f || Mathf.Abs(n.y - oy) <= 0.05f && p.x > map.Position[i].x;
                    }
                    if (!write) continue;
                    map.Part[i] = t.Part;
                    map.Position[i] = p;
                    map.Normal[i] = n;
                    if (triSide != 0) side[i] = triSide;
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
                }
        }
        map.Bounds = b;
        map.Coverage = map.Part.Count(x => x != 0) / (float)map.Part.Length;
        return map;
    }

    // ---- looking at it -----------------------------------------------------------------------------------

    /// <summary>Debug images: parts (a colour each), position (x,y,z in the aircraft's bounds as r,g,b), facing (normal as colour).</summary>
    internal void WriteDebug(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        var partTex = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
        var posTex = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
        var nrmTex = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
        var pp = new Color32[Size * Size];
        var ps = new Color32[Size * Size];
        var pn = new Color32[Size * Size];
        var rnd = new System.Random(7);
        var colours = Parts.Select(_ => new Color32((byte)rnd.Next(60, 255), (byte)rnd.Next(60, 255), (byte)rnd.Next(60, 255), 255)).ToArray();
        Vector3 min = Bounds.min, ext = Bounds.size;
        for (int i = 0; i < Part.Length; i++)
        {
            if (Part[i] == 0) { pp[i] = ps[i] = pn[i] = new Color32(20, 20, 20, 255); continue; }
            var c = colours[Part[i] - 1];
            pp[i] = Shared[i] != 0 ? new Color32((byte)(c.r / 2), (byte)(c.g / 2), (byte)(c.b / 2), 255) : c;
            Vector3 q = Position[i] - min;
            ps[i] = new Color32((byte)(255f * q.x / Mathf.Max(ext.x, 0.01f)), (byte)(255f * q.y / Mathf.Max(ext.y, 0.01f)), (byte)(255f * q.z / Mathf.Max(ext.z, 0.01f)), 255);
            Vector3 n = Normal[i] * 0.5f + Vector3.one * 0.5f;
            pn[i] = new Color32((byte)(255f * n.x), (byte)(255f * n.y), (byte)(255f * n.z), 255);
        }
        partTex.SetPixels32(pp); posTex.SetPixels32(ps); nrmTex.SetPixels32(pn);
        File.WriteAllBytes(Path.Combine(folder, $"{name}-uv{UvChannel}-parts.png"), partTex.EncodeToPNG());
        File.WriteAllBytes(Path.Combine(folder, $"{name}-uv{UvChannel}-position.png"), posTex.EncodeToPNG());
        File.WriteAllBytes(Path.Combine(folder, $"{name}-uv{UvChannel}-normal.png"), nrmTex.EncodeToPNG());
        UnityEngine.Object.Destroy(partTex); UnityEngine.Object.Destroy(posTex); UnityEngine.Object.Destroy(nrmTex);
    }

    /// <summary>The livery texture itself at the map's size (GPU copy), for side-by-side comparison.</summary>
    internal static void WriteLivery(Texture tex, string folder, string name, int size)
    {
        var rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Graphics.Blit(tex, rt);
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        var copy = new Texture2D(size, size, TextureFormat.RGBA32, false);
        copy.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
        copy.Apply(false);
        RenderTexture.active = prev;
        RenderTexture.ReleaseTemporary(rt);
        File.WriteAllBytes(Path.Combine(folder, $"{name}-livery.png"), copy.EncodeToPNG());
        UnityEngine.Object.Destroy(copy);
    }

    // ---- checking it on the aircraft ---------------------------------------------------------------------

    private static readonly string[] FinWords = { "vstab", "vert", "fin", "rudder", "tail" };

    /// <summary>
    /// A test paint that shows whether the map is right: top red, belly blue, left side green, right side yellow,
    /// fins white with black bands, everything darker toward the tail. Uncovered texels stay dark grey.
    /// </summary>
    internal Color32[] TestPaint()
    {
        var px = new Color32[Size * Size];
        float zMin = Bounds.min.z, zLen = Mathf.Max(Bounds.size.z, 0.1f);
        var fin = Parts.Select(p => FinWords.Any(w => p.ToLowerInvariant().Contains(w))).ToArray();
        for (int i = 0; i < px.Length; i++)
        {
            if (Part[i] == 0) { px[i] = new Color32(40, 40, 40, 255); continue; }
            Vector3 n = Normal[i], p = Position[i];
            Color c;
            if (fin[Part[i] - 1]) c = Mathf.Repeat(p.y * 2f, 1f) < 0.5f ? Color.white : Color.black;
            else if ((Shared[i] & SharedTopBottom) != 0) c = new Color(0.9f, 0.1f, 0.9f); // shared between top and bottom: magenta
            else if (n.y > 0.35f) c = new Color(0.85f, 0.1f, 0.1f);
            else if (n.y < -0.35f) c = new Color(0.1f, 0.25f, 0.9f);
            else c = p.x < 0f ? new Color(0.1f, 0.75f, 0.2f) : new Color(0.95f, 0.85f, 0.1f);
            float shade = Mathf.Lerp(0.35f, 1f, (p.z - zMin) / zLen); // bright nose, dark tail
            px[i] = (Color32)(c * shade);
        }
        Dilate(px, Part, Size, 4);
        return px;
    }

    /// <summary>Spreads painted texels into empty neighbours, passes times, so filtering at island edges finds paint, not black.</summary>
    internal static void Dilate(Color32[] px, ushort[] covered, int size, int passes)
    {
        var filled = covered.Select(x => x != 0).ToArray();
        for (int pass = 0; pass < passes; pass++)
        {
            var next = (bool[])filled.Clone();
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int i = y * size + x;
                    if (filled[i]) continue;
                    int r = 0, g = 0, b = 0, k = 0;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            if (xx < 0 || yy < 0 || xx >= size || yy >= size) continue;
                            int j = yy * size + xx;
                            if (!filled[j]) continue;
                            r += px[j].r; g += px[j].g; b += px[j].b; k++;
                        }
                    if (k == 0) continue;
                    px[i] = new Color32((byte)(r / k), (byte)(g / k), (byte)(b / k), 255);
                    next[i] = true;
                }
            filled = next;
        }
    }

    /// <summary>Puts a texture on every livery slot of the aircraft (the game instances these per part).</summary>
    internal static int SetLivery(Aircraft a, Texture tex)
    {
        int n = 0;
        foreach (var r in AllRenderers(a))
        {
            if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
            foreach (var m in r.materials)
                if (m != null && m.HasProperty(LiveryId)) { m.SetTexture(LiveryId, tex); n++; }
        }
        return n;
    }

    /// <summary>The livery texture copied off the GPU at the given size (test only: a synchronous read).</summary>
    internal static Color32[] ReadLivery(Texture tex, int size)
    {
        var rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Graphics.Blit(tex, rt);
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        var copy = new Texture2D(size, size, TextureFormat.RGBA32, false);
        copy.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
        copy.Apply(false);
        RenderTexture.active = prev;
        RenderTexture.ReleaseTemporary(rt);
        var px = copy.GetPixels32();
        UnityEngine.Object.Destroy(copy);
        return px;
    }

    /// <summary>
    /// Record mode -noahLiveryGallery: each jet (or -noahOnly) in every style, two photos each, and how long the
    /// painting took.
    /// </summary>
    internal static IEnumerator Gallery(Action<string> log, string outDir, string only)
    {
        var all = Encyclopedia.i.aircraft.Where(d => d != null && d.unitPrefab != null && !(d.unitName ?? "?").StartsWith("?") && !Helos.Is(d))
            .Where(d => only.Length == 0 || only.Split(',').Any(o => o.Trim().Length > 0 && (d.unitName ?? "").IndexOf(o.Trim(), StringComparison.OrdinalIgnoreCase) >= 0))
            .OrderBy(d => d.unitName).ToList();
        FactionHQ hq = Factions.HQFor(Side.BDF) ?? FactionRegistry.GetAllHQs().FirstOrDefault(h => h != null);
        string folder = Path.Combine(outDir, "livery-gallery");
        Directory.CreateDirectory(folder);
        string[] styles = { "ace", "split", "racer", "boss", "bold-splinter", "air-superiority", "splinter", "blotch", "digital" };
        Color[] accents = { new(0.78f, 0.06f, 0.12f), new(0.95f, 0.6f, 0.1f), new(0.1f, 0.55f, 0.9f), new(0.55f, 0.1f, 0.12f), new(0.2f, 0.7f, 0.35f),
                            new(0.85f, 0.75f, 0.2f), new(0.6f, 0.2f, 0.75f), new(0.9f, 0.25f, 0.2f), new(0.2f, 0.75f, 0.8f) };
        int i = 0;
        foreach (var def in all)
        {
            i++;
            var pos = new GlobalPosition(-12000f + (i % 4) * 3000f, 6000f, 12000f + (i / 4) * 3000f);
            var a = AceSpawner.SpawnPlain(def, hq, pos, Quaternion.identity, 200f, "Gallery");
            if (a == null) { log($"livery gallery: {def.unitName}: spawn failed"); continue; }
            float waited = 0f;
            var lb = a.GetComponentInChildren<LiveryBehaviour>(true);
            while (waited < 8f && (lb == null || lb.IsLoading || LiveryTexture(a) == null)) { waited += Time.unscaledDeltaTime; yield return null; }
            var tex = LiveryTexture(a);
            var tris = new List<Tri>();
            var parts = new List<string>();
            yield return Collect(a, tris, parts, null);
            if (tris.Count == 0 || tex == null) { log($"livery gallery: {def.unitName}: nothing to paint"); continue; }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var map = Bake(tris, parts.ToArray(), 1024, 0);
            long bake = sw.ElapsedMilliseconds;
            var basePx = ReadLivery(tex, 1024);
            sw.Restart();
            var detail = LiveryPaint.Detail(basePx, 1024);
            long detailMs = sw.ElapsedMilliseconds;
            string key = AirframeChecklist.Key(def);
            var timings = new List<long>();
            for (int k = 0; k < styles.Length; k++)
            {
                var style = LiveryStyle.Pick(Emblem.Seed(def.unitName + styles[k]), accents[k], 3, styles[k]);
                sw.Restart();
                var px = LiveryPaint.Paint(map, basePx, detail, style);
                timings.Add(sw.ElapsedMilliseconds);
                var paint = new Texture2D(1024, 1024, TextureFormat.RGBA32, true);
                paint.SetPixels32(px);
                paint.Apply(true, false);
                SetLivery(a, paint);
                yield return Photograph(a, folder, $"{key}-{k}-{styles[k]}", new[] { "left", "top" });
                UnityEngine.Object.Destroy(paint);
            }
            log($"livery gallery: {def.unitName}: bake {bake} ms, detail {detailMs} ms, paint {string.Join("/", timings)} ms per style");
            try
            {
                var objects = NuclearOption.Networking.NetworkManagerNuclearOption.i?.ServerObjectManager;
                if (objects != null && a.Identity != null) objects.Destroy(a.Identity, true);
                else UnityEngine.Object.Destroy(a.gameObject);
            }
            catch { /* gone */ }
            yield return new WaitForSeconds(0.3f);
        }
    }

    /// <summary>Photos of the aircraft with the orbit camera (left, right, top, below, or the views named).</summary>
    internal static IEnumerator Photograph(Aircraft a, string folder, string name, string[] only = null)
    {
        var orbit = new LiveryProbe.OrbitCamera();
        var shot = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        float span = 15f;
        try { span = Mathf.Clamp(a.maxRadius * 2.6f, 10f, 60f); } catch { /* default */ }
        var views = new (string name, Vector3 local)[]
        {
            ("left", new Vector3(-1f, 0.15f, -0.1f)), ("right", new Vector3(1f, 0.15f, -0.1f)),
            ("top", new Vector3(0f, 1f, -0.2f)), ("below", new Vector3(-0.3f, -1f, 0.2f)),
        };
        foreach (var (view, local) in views)
        {
            if (only != null && !only.Contains(view)) continue;
            orbit.Target = a;
            orbit.Offset = local.normalized * span * 0.9f;
            for (int f = 0; f < 12; f++)
            {
                foreach (var canvas in UnityEngine.Object.FindObjectsOfType<Canvas>())
                    if (canvas != null && canvas.isRootCanvas) canvas.enabled = false;
                var cam = SceneSingleton<CameraStateManager>.i;
                if (cam != null && cam.currentState != orbit) cam.SwitchState(orbit);
                yield return null;
            }
            yield return new WaitForEndOfFrame();
            if (shot.width != Screen.width || shot.height != Screen.height) shot.Reinitialize(Screen.width, Screen.height);
            shot.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0, false);
            shot.Apply(false);
            File.WriteAllBytes(Path.Combine(folder, $"{name}-shot-{view}.jpg"), shot.EncodeToJPG(88));
        }
        UnityEngine.Object.Destroy(shot);
    }

    // ---- record mode probe -------------------------------------------------------------------------------

    /// <summary>Record mode -noahLiveryMap: for each fixed-wing airframe (or -noahOnly), read its meshes back, bake both UV sets, write the debug images.</summary>
    internal static IEnumerator Probe(Action<string> log, string outDir, string only)
    {
        var all = Encyclopedia.i.aircraft.Where(d => d != null && d.unitPrefab != null && !(d.unitName ?? "?").StartsWith("?") && !Helos.Is(d))
            .Where(d => only.Length == 0 || only.Split(',').Any(o => o.Trim().Length > 0 && (d.unitName ?? "").IndexOf(o.Trim(), StringComparison.OrdinalIgnoreCase) >= 0))
            .OrderBy(d => d.unitName).ToList();
        FactionHQ hq = Factions.HQFor(Side.BDF) ?? FactionRegistry.GetAllHQs().FirstOrDefault(h => h != null);
        string folder = Path.Combine(outDir, "livery-maps");
        int i = 0;
        foreach (var def in all)
        {
            i++;
            var pos = new GlobalPosition(-12000f + (i % 4) * 3000f, 6000f, 12000f + (i / 4) * 3000f);
            var a = AceSpawner.SpawnPlain(def, hq, pos, Quaternion.identity, 200f, "Map");
            if (a == null) { log($"livery map: {def.unitName}: spawn failed"); continue; }
            float waited = 0f;
            var lb = a.GetComponentInChildren<LiveryBehaviour>(true);
            while (waited < 8f && (lb == null || lb.IsLoading || LiveryTexture(a) == null)) { waited += Time.unscaledDeltaTime; yield return null; }
            var tex = LiveryTexture(a);
            var tris = new List<Tri>();
            var parts = new List<string>();
            var problems = new List<string>();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            yield return Collect(a, tris, parts, problems.Add);
            long readMs = sw.ElapsedMilliseconds;
            string key = AirframeChecklist.Key(def);
            if (tris.Count == 0)
                log($"livery map: {def.unitName}: no livery triangles read; {problems.Count} mesh problem(s): {string.Join("; ", problems.Take(4))}");
            else
            {
                sw.Restart();
                var m0 = Bake(tris, parts.ToArray(), 512, 0);
                var m1 = Bake(tris, parts.ToArray(), 512, 1);
                long bakeMs = sw.ElapsedMilliseconds;
                log($"livery map: {def.unitName}: {tris.Count} triangles on {parts.Count} part(s) read in {readMs} ms, baked both UV sets in {bakeMs} ms; " +
                    $"coverage uv0 {m0.Coverage:P0}, uv1 {m1.Coverage:P0}; shared left/right {m0.Shared.Count(x => (x & SharedLeftRight) != 0) / (float)Math.Max(1, m0.Part.Count(x => x != 0)):P0}, top/bottom {m0.Shared.Count(x => (x & SharedTopBottom) != 0) / (float)Math.Max(1, m0.Part.Count(x => x != 0)):P0} of the skin; " +
                    $"bounds {m0.Bounds.size.x:0.0} x {m0.Bounds.size.y:0.0} x {m0.Bounds.size.z:0.0} m; problems {problems.Count}" +
                    (problems.Count > 0 ? $" ({string.Join("; ", problems.Take(3))})" : "") + $"; parts: {string.Join(", ", parts.Take(30))}");
                try
                {
                    m0.WriteDebug(folder, key);
                    m1.WriteDebug(folder, key);
                    if (tex != null) WriteLivery(tex, folder, key, 512);
                }
                catch (Exception ex) { log($"livery map: {def.unitName}: images failed: {ex.Message}"); }

                // On the aircraft: the test paint from a 1024 map, photographed.
                var big = Bake(tris, parts.ToArray(), 1024, m1.Coverage > m0.Coverage ? 1 : 0);
                var paint = new Texture2D(1024, 1024, TextureFormat.RGBA32, true);
                paint.SetPixels32(big.TestPaint());
                paint.Apply(true, false);
                log($"livery map: {def.unitName}: test paint on {SetLivery(a, paint)} material(s), uv{big.UvChannel}");
                yield return Photograph(a, folder, key);
                UnityEngine.Object.Destroy(paint);
            }
            try
            {
                var objects = NuclearOption.Networking.NetworkManagerNuclearOption.i?.ServerObjectManager;
                if (objects != null && a.Identity != null) objects.Destroy(a.Identity, true);
                else UnityEngine.Object.Destroy(a.gameObject);
            }
            catch { /* gone */ }
            yield return new WaitForSeconds(0.3f);
        }
    }
}
