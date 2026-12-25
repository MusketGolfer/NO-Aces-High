using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// What the liveries need to know of an aircraft type, kept on disk so its meshes are read once per version: the shape
/// (LiverySurface, already sorted into regions) and the fine detail of its skin (panel lines, grime).
/// BepInEx/cache/NOAcesHigh/liveries/&lt;airframe&gt;-&lt;fingerprint&gt;.bin, gzipped. A changed aircraft has another
/// fingerprint, so it is read anew.
/// </summary>
internal sealed class LiveryAirframe
{
    public LiverySurface Surface;
    public byte[] Detail;    // DetailSize squared; 128 is no change (see LiveryPaint.Detail); null: no paintable skin
    public int DetailSize;

    private const int Version = 26;

    internal static string Folder => Path.Combine(BepInEx.Paths.CachePath, "NOAcesHigh", "liveries");

    internal static string PathFor(string airframeKey, string fingerprint) =>
        Path.Combine(Folder, $"{string.Concat((airframeKey ?? "jet").Split(Path.GetInvalidFileNameChars()))}-{fingerprint}.bin");

    /// <summary>Writes to disk (call off the main thread), and removes this aircraft's older files.</summary>
    internal void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string tmp = path + ".tmp";
        using (var fs = File.Create(tmp))
        using (var gz = new GZipStream(fs, System.IO.Compression.CompressionLevel.Fastest))
        using (var w = new BinaryWriter(new BufferedStream(gz, 1 << 16)))
        {
            var s = Surface;
            w.Write(Version);
            w.Write(s.Fingerprint);
            w.Write(s.FixedPaint);
            w.Write(s.Parts.Length);
            foreach (var p in s.Parts) w.Write(p ?? "");
            w.Write(s.Notes.Length);
            foreach (var p in s.Notes) w.Write(p);
            w.Write(s.Renderers.Length);
            foreach (var r in s.Renderers) { w.Write(r.Name ?? ""); w.Write(r.Part ?? ""); w.Write(r.MeshName ?? ""); w.Write(r.Vertices); w.Write(r.Protected); w.Write(r.Rule ?? ""); W(w, r.ToAircraft); W(w, r.InPart); }
            w.Write(s.Skin.Count);
            for (int i = 0; i < s.Skin.Count; i++)
            {
                var t = s.Skin[i];
                W(w, t.A); W(w, t.B); W(w, t.C);
                W(w, t.Na); W(w, t.Nb); W(w, t.Nc);
                W(w, t.A0); W(w, t.B0); W(w, t.C0);
                w.Write(t.Part); w.Write(t.Rend); w.Write((byte)s.Regions[i]);
            }
            w.Write(s.Hides.Count);
            foreach (var v in s.Hides) W(w, v);
            W(w, s.Bounds.min); W(w, s.Bounds.max);
            w.Write(Detail != null ? DetailSize : 0);
            if (Detail != null) w.Write(Detail);
        }
        if (File.Exists(path)) File.Delete(path);
        File.Move(tmp, path);
        string own = Path.GetFileNameWithoutExtension(path);
        own = own.Substring(0, own.LastIndexOf('-') + 1);
        foreach (var old in Directory.GetFiles(Path.GetDirectoryName(path), own + "*.bin"))
            if (!string.Equals(old, path, StringComparison.OrdinalIgnoreCase)) try { File.Delete(old); } catch { /* in use: next time */ }
    }

    /// <summary>Reads from disk (call off the main thread); null if missing or from another version of the mod.</summary>
    internal static LiveryAirframe Load(string path)
    {
        if (!File.Exists(path)) return null;
        using var fs = File.OpenRead(path);
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        using var r = new BinaryReader(new BufferedStream(gz, 1 << 16));
        if (r.ReadInt32() != Version) return null;
        var s = new LiverySurface { Fingerprint = r.ReadString(), FixedPaint = r.ReadBoolean() };
        s.Parts = new string[r.ReadInt32()];
        for (int i = 0; i < s.Parts.Length; i++) s.Parts[i] = r.ReadString();
        s.Notes = new string[r.ReadInt32()];
        for (int i = 0; i < s.Notes.Length; i++) s.Notes[i] = r.ReadString();
        s.Renderers = new LiverySurface.Rend[r.ReadInt32()];
        for (int i = 0; i < s.Renderers.Length; i++)
            s.Renderers[i] = new LiverySurface.Rend { Name = r.ReadString(), Part = r.ReadString(), MeshName = r.ReadString(), Vertices = r.ReadInt32(), Protected = r.ReadBoolean(), Rule = r.ReadString(), ToAircraft = M(r), InPart = M(r) };
        int n = r.ReadInt32();
        s.Skin = new List<LiveryMap.Tri>(n);
        s.Regions = new LiverySurface.Region[n];
        for (int i = 0; i < n; i++)
        {
            s.Skin.Add(new LiveryMap.Tri
            {
                A = V3(r), B = V3(r), C = V3(r),
                Na = V3(r), Nb = V3(r), Nc = V3(r),
                A0 = V2(r), B0 = V2(r), C0 = V2(r),
                Part = r.ReadUInt16(), Rend = r.ReadUInt16(),
            });
            s.Regions[i] = (LiverySurface.Region)r.ReadByte();
        }
        int h = r.ReadInt32();
        s.Hides = new List<Vector3>(h);
        for (int i = 0; i < h; i++) s.Hides.Add(V3(r));
        var b = new Bounds();
        b.SetMinMax(V3(r), V3(r));
        s.Bounds = b;
        var a = new LiveryAirframe { Surface = s, DetailSize = r.ReadInt32() };
        if (a.DetailSize > 0) { a.Detail = r.ReadBytes(a.DetailSize * a.DetailSize); if (a.Detail.Length != a.DetailSize * a.DetailSize) return null; }
        return a;
    }

    private static void W(BinaryWriter w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
    private static void W(BinaryWriter w, Vector2 v) { w.Write(v.x); w.Write(v.y); }
    private static void W(BinaryWriter w, Matrix4x4 m) { for (int i = 0; i < 16; i++) w.Write(m[i]); }
    private static Vector3 V3(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
    private static Vector2 V2(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle());
    private static Matrix4x4 M(BinaryReader r) { var m = new Matrix4x4(); for (int i = 0; i < 16; i++) m[i] = r.ReadSingle(); return m; }
}
