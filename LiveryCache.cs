using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// What the livery generator needs from a jet, kept on disk so the meshes are read back once per install and game
/// version: its livery-sampling triangles (aircraft frame, UV0, normals turned outward) and the detail layer of its
/// stock livery (panel lines and grime). BepInEx/cache/NOAcesHigh/liveries/&lt;airframe&gt;-&lt;game version&gt;.bin, gzipped.
/// </summary>
internal sealed class LiveryShape
{
    public List<LiveryMap.Tri> Tris;
    public string[] Parts;
    public float[] Detail;   // DetailSize x DetailSize multipliers around 1
    public int DetailSize;
    public List<LiveryMarks.Spot> Spots = new(); // where the emblem goes (texel centre and radius at DetailSize)
    public bool SpotsFound;                       // found on the stock livery (else the classic insignia spots)

    private const int Version = 9;

    internal static string PathFor(string airframeKey)
    {
        string safe = string.Concat((airframeKey ?? "jet").Split(Path.GetInvalidFileNameChars()));
        string ver = string.Concat((Application.version ?? "0").Split(Path.GetInvalidFileNameChars()));
        return Path.Combine(BepInEx.Paths.CachePath, "NOAcesHigh", "liveries", $"{safe}-{ver}.bin");
    }

    /// <summary>Writes to disk (call off the main thread).</summary>
    internal void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string tmp = path + ".tmp";
        using (var fs = File.Create(tmp))
        using (var gz = new GZipStream(fs, System.IO.Compression.CompressionLevel.Fastest))
        using (var w = new BinaryWriter(gz))
        {
            w.Write(Version);
            w.Write(Parts.Length);
            foreach (var p in Parts) w.Write(p ?? "");
            w.Write(Tris.Count);
            foreach (var t in Tris)
            {
                W(w, t.A); W(w, t.B); W(w, t.C);
                W(w, t.Na); W(w, t.Nb); W(w, t.Nc);
                W(w, t.A0); W(w, t.B0); W(w, t.C0);
                w.Write(t.Part);
            }
            w.Write(DetailSize);
            for (int i = 0; i < Detail.Length; i++) w.Write((byte)Mathf.Clamp(Mathf.RoundToInt((Detail[i] - 0.5f) * 255f), 0, 255));
            w.Write(SpotsFound);
            w.Write(Spots.Count);
            foreach (var s in Spots) { w.Write(s.X); w.Write(s.Y); w.Write(s.R); }
        }
        if (File.Exists(path)) File.Delete(path);
        File.Move(tmp, path);
    }

    /// <summary>Reads from disk (call off the main thread); null if missing or from another version.</summary>
    internal static LiveryShape Load(string path)
    {
        if (!File.Exists(path)) return null;
        using var fs = File.OpenRead(path);
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        using var r = new BinaryReader(gz);
        if (r.ReadInt32() != Version) return null;
        var shape = new LiveryShape { Parts = new string[r.ReadInt32()] };
        for (int i = 0; i < shape.Parts.Length; i++) shape.Parts[i] = r.ReadString();
        int n = r.ReadInt32();
        shape.Tris = new List<LiveryMap.Tri>(n);
        for (int i = 0; i < n; i++)
        {
            var t = new LiveryMap.Tri
            {
                A = V3(r), B = V3(r), C = V3(r),
                Na = V3(r), Nb = V3(r), Nc = V3(r),
                A0 = V2(r), B0 = V2(r), C0 = V2(r),
                Part = r.ReadUInt16(),
            };
            shape.Tris.Add(t);
        }
        shape.DetailSize = r.ReadInt32();
        shape.Detail = new float[shape.DetailSize * shape.DetailSize];
        for (int i = 0; i < shape.Detail.Length; i++) shape.Detail[i] = r.ReadByte() / 255f + 0.5f;
        shape.SpotsFound = r.ReadBoolean();
        int spots = r.ReadInt32();
        for (int i = 0; i < spots; i++) shape.Spots.Add(new LiveryMarks.Spot { X = r.ReadInt32(), Y = r.ReadInt32(), R = r.ReadSingle() });
        return shape;
    }

    private static void W(BinaryWriter w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
    private static void W(BinaryWriter w, Vector2 v) { w.Write(v.x); w.Write(v.y); }
    private static Vector3 V3(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
    private static Vector2 V2(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle());
}
