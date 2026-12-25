using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace NOAcesHigh;

/// <summary>
/// Where every point of an aircraft's livery texture sits on the aircraft: position, facing and region per texel, drawn
/// from the model's triangles, a strip of the texture at a time. Also reads meshes back from the GPU (most of the game's
/// are not readable).
/// </summary>
internal sealed class LiveryMap
{
    public int Rows;
    public bool[] Covered;
    public Vector3[] Position, Normal;    // aircraft frame, metres
    public LiverySurface.Region[] Region;
    // Texels the model uses in more than one place: the paint there shows on all of them. Many jets reuse one patch
    // of texture for both wings, or for a wing's top and bottom skin, so a pattern must be symmetric across the
    // centreline and top-versus-belly effects must stay off texels shared between the two.
    public const byte SharedLeftRight = 1, SharedTopBottom = 2;
    public byte[] Shared;
    private sbyte[] _side;

    // ---- reading meshes back from the GPU ---------------------------------------------------------------

    internal sealed class MeshData
    {
        public Vector3[] Positions, Normals;
        public Vector2[] Uv0, Uv1;
        public int[][] SubmeshTriangles; // per submesh, vertex indices (baseVertex applied)
        public string Error;
    }

    private static readonly Dictionary<Mesh, MeshData> MeshCache = new();

    /// <summary>Lets go of the meshes read so far (tens of megabytes for a big jet).</summary>
    internal static void ForgetMeshes() => MeshCache.Clear();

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

        // The layout is asked for here; the numbers are unpacked on a worker thread.
        Layout Of(VertexAttribute which)
        {
            var d = attrs.FirstOrDefault(a => a.attribute == which);
            return d.dimension == 0 || !attrs.Any(a => a.attribute == which) ? default
                : new Layout { Dimension = d.dimension, Format = d.format, Stride = mesh.GetVertexBufferStride(d.stream), Offset = mesh.GetVertexAttributeOffset(which), Bytes = streamBytes[d.stream] };
        }
        Layout position = Of(VertexAttribute.Position), normal = Of(VertexAttribute.Normal), uv0 = Of(VertexAttribute.TexCoord0), uv1 = Of(VertexAttribute.TexCoord1);
        bool wide = mesh.indexFormat == IndexFormat.UInt32;
        var subs = Enumerable.Range(0, mesh.subMeshCount).Select(mesh.GetSubMesh).ToArray();
        var job = System.Threading.Tasks.Task.Run(() =>
        {
            data.Positions = Read3(position, n);
            data.Normals = Read3(normal, n);
            data.Uv0 = Read2(uv0, n);
            data.Uv1 = Read2(uv1, n);
            data.SubmeshTriangles = new int[subs.Length][];
            for (int s = 0; s < subs.Length; s++)
            {
                var sm = subs[s];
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
        });
        while (!job.IsCompleted) yield return null;
        if (job.IsFaulted) data.Error = "parse: " + job.Exception.GetBaseException().Message;
        MeshCache[mesh] = data;
        done(data);
    }

    /// <summary>Reads many meshes, a few at a time, into the cache ReadMesh looks in.</summary>
    internal static IEnumerator ReadAll(IEnumerable<Mesh> meshes)
    {
        const int together = 8;
        var waiting = new Queue<Mesh>(meshes.Where(m => m != null).Distinct());
        var running = new List<IEnumerator>();
        while (waiting.Count > 0 || running.Count > 0)
        {
            while (running.Count < together && waiting.Count > 0) running.Add(ReadMesh(waiting.Dequeue(), _ => { }));
            running.RemoveAll(r => !r.MoveNext());
            if (running.Count > 0) yield return null;
        }
    }

    private struct Layout { public int Dimension, Stride, Offset; public VertexAttributeFormat Format; public byte[] Bytes; }

    private static Vector3[] Read3(Layout l, int n)
    {
        if (l.Bytes == null) return null;
        int size = FormatSize(l.Format);
        var result = new Vector3[n];
        for (int v = 0; v < n; v++)
        {
            int at = v * l.Stride + l.Offset;
            result[v] = new Vector3(ReadComponent(l.Bytes, at, l.Format), l.Dimension > 1 ? ReadComponent(l.Bytes, at + size, l.Format) : 0f, l.Dimension > 2 ? ReadComponent(l.Bytes, at + 2 * size, l.Format) : 0f);
        }
        return result;
    }

    private static Vector2[] Read2(Layout l, int n)
    {
        if (l.Bytes == null) return null;
        int size = FormatSize(l.Format);
        var result = new Vector2[n];
        for (int v = 0; v < n; v++)
        {
            int at = v * l.Stride + l.Offset;
            result[v] = new Vector2(ReadComponent(l.Bytes, at, l.Format), l.Dimension > 1 ? ReadComponent(l.Bytes, at + size, l.Format) : 0f);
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

    // ---- mapping -----------------------------------------------------------------------------------------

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

    /// <summary>A triangle that samples the livery, in the aircraft's frame, with both UV sets.</summary>
    internal struct Tri
    {
        public Vector3 A, B, C, Na, Nb, Nc;
        public Vector2 A0, B0, C0, A1, B1, C1;
        public ushort Part;
        public ushort Rend; // which renderer (LiverySurface.Renderers)
    }

    /// <summary>Draws the skin into UV space for a strip of rows. Pure CPU work: safe on a worker thread. Reuses the last strip's memory.</summary>
    internal static LiveryMap Strip(LiverySurface surface, int size, int fromRow, int rows, LiveryMap map)
    {
        int cells = size * rows;
        if (map == null || map.Covered.Length < cells)
            map = new LiveryMap { Covered = new bool[cells], Position = new Vector3[cells], Normal = new Vector3[cells], Region = new LiverySurface.Region[cells], Shared = new byte[cells], _side = new sbyte[cells] };
        else { Array.Clear(map.Covered, 0, cells); Array.Clear(map.Shared, 0, cells); Array.Clear(map._side, 0, cells); }
        map.Rows = rows;
        for (int ti = 0; ti < surface.Skin.Count; ti++)
        {
            var t = surface.Skin[ti];
            // Texel space (v up in UV is row up in the texture: row 0 is the bottom, as Texture2D stores it).
            Vector2 pa = t.A0 * size, pb = t.B0 * size, pc = t.C0 * size;
            float low = Mathf.Min(pa.y, Mathf.Min(pb.y, pc.y)), high = Mathf.Max(pa.y, Mathf.Max(pb.y, pc.y));
            if (high < fromRow - 1 || low > fromRow + rows + 1) continue;
            float area = (pb.x - pa.x) * (pc.y - pa.y) - (pc.x - pa.x) * (pb.y - pa.y);
            if (Mathf.Abs(area) < 1e-6f) continue;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.x, Mathf.Min(pb.x, pc.x)))), x1 = Mathf.Min(size - 1, Mathf.CeilToInt(Mathf.Max(pa.x, Mathf.Max(pb.x, pc.x))));
            int y0 = Mathf.Max(fromRow, Mathf.FloorToInt(low)), y1 = Mathf.Min(fromRow + rows - 1, Mathf.CeilToInt(high));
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
                    int i = (y - fromRow) * size + x;
                    Vector3 p = t.A * w0 + t.B * w1 + t.C * w2;
                    Vector3 n = (t.Na * w0 + t.Nb * w1 + t.Nc * w2).normalized;
                    bool write = !map.Covered[i];
                    if (!write)
                    {
                        if (map._side[i] != 0 && triSide != 0 && map._side[i] != triSide) map.Shared[i] |= SharedLeftRight;
                        float oy = map.Normal[i].y;
                        // Top and bottom only count as sharing a texel when they are apart: a double-sided copy of
                        // the same skin sits in the same place.
                        bool apart = (p - map.Position[i]).sqrMagnitude > 0.05f * 0.05f;
                        if (apart && (n.y > 0.35f && oy < -0.35f || n.y < -0.35f && oy > 0.35f)) map.Shared[i] |= SharedTopBottom;
                        // The texel keeps one place to stand for: the more upward-facing, then the right-hand one.
                        write = n.y > oy + 0.05f || Mathf.Abs(n.y - oy) <= 0.05f && p.x > map.Position[i].x;
                    }
                    if (!write) continue;
                    map.Covered[i] = true;
                    map.Position[i] = p;
                    map.Normal[i] = n;
                    map.Region[i] = surface.Regions[ti];
                    if (triSide != 0) map._side[i] = triSide;
                }
        }
        return map;
    }

    /// <summary>Spreads painted texels into empty neighbours, passes times, so filtering at island edges finds paint, not black.</summary>
    internal static void Dilate(Color32[] px, bool[] covered, int size, int passes)
    {
        var filled = (bool[])covered.Clone();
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
}
