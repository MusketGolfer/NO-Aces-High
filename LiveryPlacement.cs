using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>What a mark is: its shape as it shows, and how it may sit.</summary>
internal sealed class LiveryMarkShape
{
    public float Aspect = 1f;              // width over height of the visible part
    public float Scale = 1f;               // the author's wish, times the usual size for the spot
    public float Usual;                    // usual height, metres, on a 15 m aircraft (0: the place decides)
    public bool[] Mask;                    // Grid x Grid: which parts of the frame the artwork covers (null: all)
    internal const int Grid = 11;

    /// <summary>From a picture's alpha: only what shows has to lie on good skin, so a shield's empty corners may hang over.</summary>
    internal static LiveryMarkShape Of(LiveryImage img, Rect visible, float scale)
    {
        var s = new LiveryMarkShape { Aspect = visible.width * img.W / Mathf.Max(1f, visible.height * img.H), Scale = scale, Mask = new bool[Grid * Grid] };
        for (int y = 0; y < Grid; y++)
            for (int x = 0; x < Grid; x++)
                for (int j = 0; j < 4 && !s.Mask[y * Grid + x]; j++)
                    for (int i = 0; i < 4; i++)
                        if (img.At(visible.x + (x + (i + 0.5f) / 4f) / Grid * visible.width, visible.y + (y + (j + 0.5f) / 4f) / Grid * visible.height).a > 60) { s.Mask[y * Grid + x] = true; break; }
        return s;
    }

    public bool TurnedLeft, TurnedRight;   // the artwork is shown turned round on that side
    private LiveryMarkShape _turned;

    /// <summary>The shape as it is seen on one side.</summary>
    internal LiveryMarkShape On(bool left)
    {
        if (Mask == null || !(left ? TurnedLeft : TurnedRight)) return this;
        if (_turned != null) return _turned;
        var t = (LiveryMarkShape)MemberwiseClone();
        t.TurnedLeft = t.TurnedRight = false; t.Mask = new bool[Grid * Grid];
        for (int i = 0; i < Mask.Length; i++) t.Mask[i] = Mask[i / Grid * Grid + Grid - 1 - i % Grid];
        return _turned = t;
    }

    internal bool Covers(int x, int y) => Mask == null || Mask[y * Grid + x];
}

/// <summary>A place found for a mark, and why it was chosen.</summary>
internal sealed class LiverySpot
{
    public string Id;                      // fin-left, side-aft-right, wing-left...
    public LiveryFrame Frame;
    public int Rend;                       // the part under its middle
    public float Score, Fit;               // Fit: the share of the usual size it could have
    public string Source = "worked out";
}

/// <summary>One line of the placement report: a place looked at, and what came of it.</summary>
internal struct LiveryVerdict { public string Id, Why; public bool Placed; public float Score, Fit; }

/// <summary>
/// Finds places for marks on an airframe nobody has described. The aircraft is looked at from the left and from above on
/// a fine grid; each cell knows what skin it sees, how deep it is and which way it faces. Places where the whole mark
/// lies on one smooth, visible, paintable surface are ranked and then checked again with rays, exactly as the mark will
/// be cut. No part names, no texture layout: only the shape. Runs on a worker thread.
/// </summary>
internal sealed class LiveryPlacement
{
    private readonly LiverySurface _s;
    private readonly View _left, _right, _top;
    public readonly List<LiveryVerdict> Report = new();
    private readonly List<LiverySpot> _taken = new();

    /// <summary>The aircraft seen from one side.</summary>
    private sealed class View
    {
        public Vector3 Out, Up, Right, Origin; // Origin: the lower left corner, outside the aircraft
        public int W, H;
        public float Step;
        public byte[] Region;     // 255: nothing there
        public float[] Depth;     // from the picture plane
        public Vector3[] Normal;
        public int[] Hit;
        public Vector3 At(float x, float y) => Origin + Right * (x * Step) + Up * (y * Step);
    }

    internal LiveryPlacement(LiverySurface s, bool namedOnly = false)
    {
        _s = s;
        if (namedOnly) return; // only to try places somebody names
        _left = Look(Vector3.left, Vector3.up);
        _right = Look(Vector3.right, Vector3.up);
        _top = Look(Vector3.up, Vector3.forward);
    }

    private View Look(Vector3 outward, Vector3 up)
    {
        Bounds b = _s.Bounds;
        Vector3 right = Vector3.Cross(outward, up).normalized;
        float w = Mathf.Abs(Vector3.Dot(b.size, right)), h = Mathf.Abs(Vector3.Dot(b.size, up)), d = Mathf.Abs(Vector3.Dot(b.size, outward));
        float step = Mathf.Max(0.03f, Mathf.Max(w, h) / 420f);
        var v = new View { Out = outward, Up = up, Right = right, Step = step, W = Mathf.CeilToInt(w / step) + 2, H = Mathf.CeilToInt(h / step) + 2 };
        v.Origin = b.center + outward * (d * 0.5f + 0.5f) - right * (v.W * step * 0.5f) - up * (v.H * step * 0.5f);
        int n = v.W * v.H;
        v.Region = new byte[n]; v.Depth = new float[n]; v.Normal = new Vector3[n]; v.Hit = new int[n];
        var rays = _s.Rays;
        System.Threading.Tasks.Parallel.For(0, v.H, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 3 }, y =>
        {
            for (int x = 0; x < v.W; x++)
            {
                int i = y * v.W + x;
                float t = rays.Cast(v.At(x + 0.5f, y + 0.5f), -outward, 0f, d + 1f, out int id);
                v.Hit[i] = id; v.Depth[i] = t;
                if (id < 0) { v.Region[i] = 255; continue; }
                if (!_s.IsSkin(id)) { v.Region[i] = (byte)LiverySurface.Region.Protected; continue; }
                v.Region[i] = (byte)_s.Regions[id];
                v.Normal[i] = OutwardNormal(id, outward);
            }
        });
        return v;
    }

    private Vector3 OutwardNormal(int id, Vector3 seenFrom)
    {
        var t = _s.Skin[id];
        Vector3 n = Vector3.Cross(t.B - t.A, t.C - t.A).normalized;
        return Vector3.Dot(n, seenFrom) < 0f ? -n : n;
    }

    // ---- the kinds of place -----------------------------------------------------------------------------------

    private struct Kind
    {
        public string Name;
        public View View;
        public Func<Vector3, bool> Where;      // on the aircraft
        public LiverySurface.Region[] On;
        public float Usual;                    // usual height of the mark, metres
        public float MaxAngle;                 // how far the skin may turn under it
        public Func<Vector3, float> Prefer;    // 0..1, higher is better
    }

    /// <summary>
    /// The places an insignia or a number may go, by name: "stabilizers", "fuselage" (behind the wing), "nose" (ahead of
    /// it), "wings", or the start of a spot's id.
    /// </summary>
    private IEnumerable<Kind> Kinds(string where)
    {
        Bounds b = _s.Bounds;
        float len = b.size.z, half = Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x));
        float T(Vector3 p) => (p.z - b.min.z) / len; // 0 tail, 1 nose
        float big = Mathf.Pow(Mathf.Clamp(len, 6f, 60f) / 15f, 0.7f); // marks grow with the aircraft, slower than it does
        switch (where)
        {
            case "stabilizers":
                yield return new Kind { Name = "fin", View = _left, On = new[] { LiverySurface.Region.Fin }, Usual = 1.35f * big, MaxAngle = 25f, Where = p => T(p) < 0.6f, Prefer = p => Mathf.InverseLerp(b.min.y, b.max.y, p.y) };
                break;
            case "fuselage":
                yield return new Kind { Name = "side", View = _left, On = new[] { LiverySurface.Region.Fuselage }, Usual = 0.8f * big, MaxAngle = 42f, Where = p => T(p) is > 0.08f and < 0.62f, Prefer = p => 1f - Mathf.Abs(T(p) - 0.32f) * 2f };
                break;
            case "nose":
                yield return new Kind { Name = "nose", View = _left, On = new[] { LiverySurface.Region.Fuselage }, Usual = 0.62f * big, MaxAngle = 42f, Where = p => T(p) is > 0.6f and < 0.95f, Prefer = p => 1f - Mathf.Abs(T(p) - 0.78f) * 3f };
                break;
            case "wings":
                yield return new Kind { Name = "wing", View = _top, On = new[] { LiverySurface.Region.Wing, LiverySurface.Region.Fuselage }, Usual = 1.3f * big, MaxAngle = 18f, Where = p => p.x < -0.3f * half, Prefer = p => 1f - Mathf.Abs(-p.x / half - 0.6f) * 2f };
                break;
        }
    }

    private static readonly string[] EmblemOrder = { "stabilizers", "fuselage", "wings" }, NumberOrder = { "nose", "fuselage", "wings" };

    /// <summary>
    /// Places for one mark, left and right: the first of the listed places that takes it at a useful size, or none, with
    /// the reasons in the report. A profile's word on a spot goes before the mod's own search. A crest that only fits very
    /// small on the fins goes on the wings as well ("auto" only).
    /// </summary>
    internal List<LiverySpot> Put(string mark, LiveryMarkShape shape, string[] places, string sides, List<LiveryProfiles.Source> profiles, Action<string> warn)
    {
        bool auto = places.Contains("auto");
        var order = auto ? (mark == "emblem" ? EmblemOrder : NumberOrder) : places.Where(p => p != "none").ToArray();
        if (auto && mark == "emblem") return BySight(mark, shape, order, sides, profiles, warn);
        foreach (string place in order)
        {
            var got = PutAt(mark, shape, place, sides, profiles, warn);
            if (got.Count > 0) return got;
        }
        return new List<LiverySpot>();
    }

    /// <summary>
    /// The crest goes where it is seen best. Fins that take it at a good size are always that; otherwise every kind of
    /// place is tried, and the one that shows the most of it from the side, the quarters and above is kept. A crest that
    /// ends up small has the wings as well.
    /// </summary>
    private List<LiverySpot> BySight(string mark, LiveryMarkShape shape, string[] order, string sides, List<LiveryProfiles.Source> profiles, Action<string> warn)
    {
        var tried = new List<(string place, List<LiverySpot> spots, float seen)>();
        foreach (string place in order)
        {
            var got = PutAt(mark, shape, place, sides, profiles, warn);
            if (got.Count == 0) continue;
            tried.Add((place, got, Seen(got[0].Frame) * (place == "stabilizers" ? 1.3f : place == "wings" ? 0.9f : 1f)));
            if (got.Any(g => g.Fit >= 0.7f && place == "stabilizers" || g.Source.Contains("profile"))) break;
        }
        if (tried.Count == 0) return new List<LiverySpot>();
        var best = tried.FirstOrDefault(t => t.spots.Any(s => s.Source.Contains("profile")));
        if (best.spots == null) best = tried.OrderByDescending(t => t.seen).First();
        var keep = new List<LiverySpot>(best.spots);
        foreach (var t in tried)
        {
            if (t.place == best.place) { if (tried.Count > 1) Say(t.spots, true, $"chosen: {t.seen:0.00} m² of it seen from around, the most of {tried.Count} places"); continue; }
            if (t.place == "wings" && best.spots.All(g => g.Fit < 0.6f)) { keep.AddRange(t.spots); Say(t.spots, true, "as well: the other one is small"); continue; }
            if (t.place == "stabilizers" && best.place == "wings") { keep.AddRange(t.spots); Say(t.spots, true, "as well: the wings are not seen from the side"); continue; }
            foreach (var s in t.spots) _taken.Remove(s);
            Say(t.spots, false, $"not used: {t.seen:0.00} m² of it seen from around, {best.place} {best.seen:0.00}");
        }
        return keep;

        void Say(List<LiverySpot> spots, bool placed, string what)
        {
            for (int i = 0; i < Report.Count; i++)
                if (Report[i].Placed && spots.Any(s => s.Id == Report[i].Id)) { var v = Report[i]; v.Placed = placed; v.Why = placed ? v.Why + "; " + what : what; Report[i] = v; }
        }
    }

    private static readonly (Vector3 from, float weight)[] Sights =
        { (new Vector3(1f, 0f, 0f), 0.3f), (new Vector3(0.7f, 0.4f, 0.6f), 0.25f), (new Vector3(0.7f, 0.4f, -0.6f), 0.25f), (new Vector3(0f, 1f, 0f), 0.2f) };

    /// <summary>How many square metres of a frame meet the eye, on average, from the places a player looks from.</summary>
    private float Seen(LiveryFrame f)
    {
        float side = f.At.x < 0f ? -1f : 1f, sum = 0f;
        foreach (var (from, weight) in Sights)
        {
            Vector3 dir = new Vector3(from.x * side, from.y, from.z).normalized;
            float facing = Vector3.Dot(dir, f.Normal);
            if (facing <= 0.05f) continue;
            int open = 0;
            for (int y = -2; y <= 2; y++)
                for (int x = -2; x <= 2; x++)
                    if (_s.Rays.Cast(f.At + f.Right * (x * 0.2f * f.Width) + f.Up * (y * 0.2f * f.Height) + f.Normal * 0.08f, dir, 0f, 60f, out _) >= 60f) open++;
            sum += weight * facing * open / 25f;
        }
        return sum * f.Width * f.Height;
    }

    /// <summary>Clear skin wanted round a mark, as a share of its width on either side.</summary>
    private const float Clearance = 0.1f;

    private List<LiverySpot> PutAt(string mark, LiveryMarkShape shape, string place, string sides, List<LiveryProfiles.Source> profiles, Action<string> warn)
    {
        var spots = new List<LiverySpot>();
        foreach (var usual in Kinds(place))
        {
            // Fins, sides and wings are the crest's places and the nose is the number's: a mark anywhere else says what it
            // is in its id, so that a profile can speak of each by itself.
            var kind = usual;
            if (mark != (kind.Name == "nose" ? "number" : "emblem")) kind.Name = mark + "-" + kind.Name;
            LiverySpot first = null;
            string trouble = null;
            foreach (bool left in new[] { true, false })
            {
                string side = left ? "-left" : "-right", id = kind.Name + side;
                if (sides == (left ? "right" : "left")) continue;
                var said = LiveryProfiles.Find(profiles, id, mark, _s, this, out var spot, warn);
                if (said == LiveryProfiles.Answer.Off) { Report.Add(new LiveryVerdict { Id = id, Why = "switched off in a profile" }); continue; }
                if (said == LiveryProfiles.Answer.Use)
                {
                    spot.Frame = Within(spot.Frame, shape);
                    // A correction to the left side is no reason to move the right one: that still mirrors the mod's own choice.
                    if (left) first = Paired(kind, shape, side, sides, out _);
                }
                // The other side's place, mirrored, if it lies as well there; not every aircraft is the same on both.
                if (spot == null && first != null)
                {
                    var mirrored = Mirrored(first.Frame);
                    trouble = Check(mirrored, shape.On(false), kind, out int rend);
                    if (trouble == null) spot = new LiverySpot { Id = id, Frame = mirrored, Rend = rend, Score = first.Score, Fit = first.Fit, Source = "mirrored" };
                }
                if (spot == null)
                {
                    var k = kind;
                    if (!left)
                    {
                        if (kind.View == _left) k.View = _right;
                        else { k.Where = p => kind.Where(Flip(p)); k.Prefer = p => kind.Prefer(Flip(p)); }
                    }
                    spot = left ? Paired(k, shape, side, sides, out string why) : Best(k, shape.On(false), side, out why);
                    if (spot != null && trouble != null) spot.Source = $"worked out by itself, not opposite the other side ({trouble})";
                    if (spot == null) { Report.Add(new LiveryVerdict { Id = id, Why = (trouble != null ? $"mirror image: {trouble}; afresh: " : "") + why }); continue; }
                }
                if (said != LiveryProfiles.Answer.Use) first ??= spot;
                spots.Add(spot);
                _taken.Add(spot);
                Report.Add(Placed(spot));
            }
            if (spots.Count > 0) break;
        }
        return spots;
    }

    private LiveryFrame Mirrored(LiveryFrame f) => Settle(LiveryFrame.Make(Flip(f.At), Flip(f.Normal), Flip(f.Up), f.Width, f.Height, f.Depth, f.MaxAngle));

    /// <summary>
    /// The left side's place. If its mirror image would not do on the right (a gun port, a door on one side only), a place
    /// that does on both is better than two that do not match, unless the mark would shrink much for it.
    /// </summary>
    private LiverySpot Paired(Kind k, LiveryMarkShape shape, string side, string sides, out string why)
    {
        LiveryMarkShape here = shape.On(true), there = shape.On(false);
        var best = Best(k, here, side, out why);
        if (best == null || sides == "left" || Check(Mirrored(best.Frame), there, k, out _) == null) return best;
        var both = Best(k, here, side, out _, f => Check(Mirrored(f), there, k, out _));
        return both != null && both.Fit >= best.Fit * 0.6f ? both : best;
    }

    private static Vector3 Flip(Vector3 v) => new(-v.x, v.y, v.z);

    /// <summary>A profile gives the room there is; the mark keeps its own proportions in it.</summary>
    private static LiveryFrame Within(LiveryFrame f, LiveryMarkShape shape)
    {
        float h = Mathf.Min(f.Height, f.Width / shape.Aspect) * Mathf.Min(1f, shape.Scale);
        f.Height = h; f.Width = h * shape.Aspect;
        return f;
    }

    private static LiveryVerdict Placed(LiverySpot s) => new() { Id = s.Id, Placed = true, Score = s.Score, Fit = s.Fit, Why = $"{s.Frame.Width:0.00} x {s.Frame.Height:0.00} m at {s.Frame.At}, {s.Fit:P0} of the usual size, score {s.Score:0.0}, {s.Source}" };

    private struct Seed { public int X, Y; public float Height, Score; }

    private LiverySpot Best(Kind k, LiveryMarkShape shape, string side, out string why, Func<LiveryFrame, string> also = null)
    {
        var v = k.View;
        int w = v.W, h = v.H;
        // Good cells: the right kind of skin, in the right area, and not too steep to the eye.
        var good = new bool[w * h];
        int candidates = 0;
        float steepest = Mathf.Cos(62f * Mathf.Deg2Rad);
        for (int i = 0; i < good.Length; i++)
        {
            if (v.Region[i] == 255) continue;
            bool on = false;
            foreach (var r in k.On) on |= v.Region[i] == (byte)r;
            if (!on || Vector3.Dot(v.Normal[i], v.Out) < steepest) continue;
            if (!k.Where(v.At(i % w + 0.5f, i / w + 0.5f) - v.Out * v.Depth[i])) continue;
            good[i] = true; candidates++;
        }
        if (candidates < 12) { why = "no such surface"; return null; }
        // Steps between neighbours are edges: the outline of a part in front, a panel standing proud.
        float jump = v.Step * 2.2f;
        var bad = new int[(w + 1) * (h + 1)]; // running sums of cells that will not do
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                bool no = !good[i];
                if (!no && x + 1 < w && good[i + 1] && Mathf.Abs(v.Depth[i + 1] - v.Depth[i]) > jump) no = true;
                if (!no && y + 1 < h && good[i + w] && Mathf.Abs(v.Depth[i + w] - v.Depth[i]) > jump) no = true;
                bad[(y + 1) * (w + 1) + x + 1] = (no ? 1 : 0) + bad[y * (w + 1) + x + 1] + bad[(y + 1) * (w + 1) + x] - bad[y * (w + 1) + x];
            }
        int Bad(int x0, int y0, int x1, int y1) // x1, y1 exclusive
        {
            if (x0 < 0 || y0 < 0 || x1 > w || y1 > h) return int.MaxValue;
            return bad[y1 * (w + 1) + x1] - bad[y0 * (w + 1) + x1] - bad[y1 * (w + 1) + x0] + bad[y0 * (w + 1) + x0];
        }
        float usual = (shape.Usual > 0f ? shape.Usual * Mathf.Pow(Mathf.Clamp(_s.Bounds.size.z, 6f, 60f) / 15f, 0.7f) : k.Usual) * shape.Scale;
        // A wide crest is not drawn wider than one and a half times the usual height allows.
        if (shape.Aspect > 1.5f && shape.Usual <= 0f) usual *= 1.5f / shape.Aspect;
        float least = Mathf.Max(shape.Usual > 0f ? 0.1f : 0.22f, usual * 0.34f);
        var seeds = new List<Seed>();
        for (int y = 1; y < h; y += 2)
            for (int x = 1; x < w; x += 2)
            {
                int i = y * w + x;
                if (!good[i]) continue;
                // Surfaces that lean away look shorter than they are.
                Vector3 n = v.Normal[i];
                float leanUp = Mathf.Sqrt(Mathf.Clamp01(1f - Sq(Vector3.Dot(n, v.Up)))), leanSide = Mathf.Sqrt(Mathf.Clamp01(1f - Sq(Vector3.Dot(n, v.Right))));
                float lo = 0f, hi = usual;
                for (int it = 0; it < 7; it++)
                {
                    float m = it == 0 ? usual : (lo + hi) * 0.5f;
                    int rx = Mathf.CeilToInt(m * shape.Aspect * 0.5f * leanSide / v.Step), ry = Mathf.CeilToInt(m * 0.5f * leanUp / v.Step);
                    int area = (2 * rx + 1) * (2 * ry + 1);
                    // Empty corners of the artwork may hang over the edge; the exact check knows which.
                    int allowed = shape.Mask == null ? area / 22 : area / 8;
                    if (Bad(x - rx, y - ry, x + rx + 1, y + ry + 1) <= allowed) { lo = m; if (it == 0) break; } else hi = m;
                }
                if (lo < least) continue;
                Vector3 p = v.At(x + 0.5f, y + 0.5f) - v.Out * v.Depth[i];
                float fit = lo / usual;
                float score = fit * 2f + Mathf.Clamp01(k.Prefer(p)) * 0.6f + Vector3.Dot(n, v.Out) * 0.4f;
                seeds.Add(new Seed { X = x, Y = y, Height = lo, Score = score });
            }
        if (seeds.Count == 0) { why = $"no smooth area of {least * shape.Aspect:0.0} x {least:0.0} m"; return null; }
        // The middle of a good area beats its edge: scores are averaged with their neighbours'.
        var grid = seeds.ToDictionary(s => (s.X, s.Y), s => s.Score);
        int reach = Mathf.Max(2, Mathf.RoundToInt(usual * 0.3f / v.Step)) / 2 * 2;
        for (int i = 0; i < seeds.Count; i++)
        {
            var s = seeds[i];
            float sum = 0f;
            foreach (var (dx, dy) in Around) sum += grid.TryGetValue((s.X + dx * reach, s.Y + dy * reach), out float o) ? o : 0f;
            s.Score += sum / Around.Length * 0.5f;
            seeds[i] = s;
        }
        var reasons = new Dictionary<string, int>();
        int tried = 0;
        LiverySpot best = null;
        // Ties go to the lower cell, so every computer picks the same one.
        foreach (var s in seeds.OrderByDescending(s => Mathf.Round(s.Score * 500f)).ThenBy(s => s.Y).ThenBy(s => s.X))
        {
            if (best != null && s.Score <= best.Score || ++tried > 500) break; // the rest cannot do better
            Vector3 p = v.At(s.X + 0.5f, s.Y + 0.5f) - v.Out * v.Depth[s.Y * w + s.X];
            for (float height = s.Height; height >= least; height *= 0.86f)
            {
                Vector3 n = MeanNormal(p, v.Normal[s.Y * w + s.X], height * shape.Aspect * 0.4f, height * 0.4f, v.Up);
                var f = Settle(LiveryFrame.Make(p, n, v.Up, height * shape.Aspect, height, 0f, k.MaxAngle + 20f));
                string trouble = Check(f, shape, k, out int rend) ?? also?.Invoke(f);
                if (trouble == null)
                {
                    float score = s.Score - (s.Height - height) / usual * 2.6f;
                    if (best == null || score > best.Score) best = new LiverySpot { Id = k.Name + side, Frame = f, Rend = rend, Score = score, Fit = height / usual };
                    break;
                }
                reasons[trouble] = reasons.TryGetValue(trouble, out int c) ? c + 1 : 1;
                if (trouble == Occupied) break;
            }
        }
        if (best != null) { why = null; return best; }
        why = $"{Math.Min(tried, 500)} places tried: " + string.Join(", ", reasons.OrderByDescending(r => r.Value).Take(3).Select(r => $"{r.Key} {r.Value}"));
        return null;
    }

    private static readonly (int, int)[] Around = { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1) };
    private static float Sq(float x) => x * x;
    private const string Occupied = "another mark is there";

    /// <summary>The way the skin faces on the whole, over the mark's area.</summary>
    private Vector3 MeanNormal(Vector3 p, Vector3 n, float rx, float ry, Vector3 up)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            var f = LiveryFrame.Make(p, n, up, 1f, 1f);
            Vector3 sum = Vector3.zero;
            for (int y = -2; y <= 2; y++)
                for (int x = -2; x <= 2; x++)
                {
                    Vector3 q = p + f.Right * (rx * x * 0.5f) + f.Up * (ry * y * 0.5f) + n * 1.2f;
                    _s.Rays.Cast(q, -n, 0f, 2.4f, out int id);
                    if (_s.IsSkin(id)) sum += OutwardNormal(id, n);
                }
            if (sum.sqrMagnitude > 1e-4f) n = sum.normalized;
        }
        return n;
    }

    /// <summary>Puts the frame's middle on the skin.</summary>
    private LiveryFrame Settle(LiveryFrame f)
    {
        float d = _s.Rays.Cast(f.At + f.Normal * 1.2f, -f.Normal, 0f, 2.4f, out int id);
        if (id >= 0) f.At += f.Normal * (1.2f - d);
        return f;
    }

    /// <summary>
    /// Whether the mark would lie well here: every part of the artwork on paintable skin of the right kind that shows
    /// from outside, turned less than the limit, without a step, and clear of other marks. Null if so, else what is wrong.
    /// </summary>
    private string Check(LiveryFrame f, LiveryMarkShape shape, Kind k, out int rend)
    {
        rend = -1;
        foreach (var t in _taken)
        {
            Vector3 d = t.Frame.At - f.At;
            if (Vector3.Dot(t.Frame.Normal, f.Normal) < 0.2f) continue;
            float gapX = Mathf.Abs(Vector3.Dot(d, f.Right)) - (t.Frame.Width + f.Width) * 0.53f, gapY = Mathf.Abs(Vector3.Dot(d, f.Up)) - (t.Frame.Height + f.Height) * 0.53f;
            if (gapX < 0f && gapY < 0f) return Occupied;
        }
        const int g = LiveryMarkShape.Grid;
        const float outside = 1.2f;
        float cos = Mathf.Cos(k.MaxAngle * Mathf.Deg2Rad), margin = 1f + 2f * Clearance;
        var depth = new float[g * g];
        // Paint goes round a hinge or a small light. A few such cells do no harm if they are flush and not in the middle.
        int covered = 0, small = 0;
        for (int i = 0; i < g * g; i++) if (shape.Covers(i % g, i / g)) covered++;
        bool Small(int x, int y, float d) => Mathf.Abs(d) < 0.12f && Mathf.Abs(x - g / 2) + Mathf.Abs(y - g / 2) > 2 && ++small <= covered * 0.05f;
        for (int y = 0; y < g; y++)
            for (int x = 0; x < g; x++)
            {
                int i = y * g + x;
                depth[i] = float.NaN;
                if (!shape.Covers(x, y)) continue;
                Vector3 p = f.At + f.Right * (((x + 0.5f) / g - 0.5f) * f.Width * margin) + f.Up * (((y + 0.5f) / g - 0.5f) * f.Height * margin) + f.Normal * outside;
                float t = _s.Rays.Cast(p, -f.Normal, 0f, outside + f.Depth + 0.5f, out int id);
                if (id < 0) return "hangs over an edge";
                if (!_s.IsSkin(id)) { if (Small(x, y, t - outside)) continue; return "glass or equipment in the way"; }
                var region = _s.Regions[id];
                if (region == LiverySurface.Region.Protected) { if (Small(x, y, t - outside)) continue; return "a door, nozzle or other protected part"; }
                if (Array.IndexOf(k.On, region) < 0) return "crosses onto another surface";
                depth[i] = t - outside;
                if (Mathf.Abs(depth[i]) > f.Depth) return "the skin falls away";
                if (Vector3.Dot(OutwardNormal(id, f.Normal), f.Normal) < cos) return "the skin turns away";
                if (x == g / 2 && y == g / 2) rend = _s.Skin[id].Rend;
                // Between neighbours the skin may slope, not step.
                float dx = f.Width * margin / g, dy = f.Height * margin / g, slope = Mathf.Tan(k.MaxAngle * Mathf.Deg2Rad);
                if (x > 0 && !float.IsNaN(depth[i - 1]) && Mathf.Abs(depth[i] - depth[i - 1]) > dx * slope + 0.02f) return "a step in the skin";
                if (y > 0 && !float.IsNaN(depth[i - g]) && Mathf.Abs(depth[i] - depth[i - g]) > dy * slope + 0.02f) return "a step in the skin";
            }
        if (rend < 0)
        {
            _s.Rays.Cast(f.At + f.Normal * outside, -f.Normal, 0f, outside + 1f, out int id);
            rend = _s.IsSkin(id) ? _s.Skin[id].Rend : 0;
        }
        return null;
    }

    /// <summary>For a spot from a profile: whether it still lies on paintable skin at all (its author chose the rest).</summary>
    internal bool Stands(ref LiveryFrame f, out int rend)
    {
        rend = -1;
        float d = _s.Rays.Cast(f.At + f.Normal * 0.6f, -f.Normal, 0f, 1.2f, out int id);
        if (!_s.IsSkin(id)) return false;
        rend = _s.Skin[id].Rend;
        f.At += f.Normal * (0.6f - d);
        return Vector3.Dot(OutwardNormal(id, f.Normal), f.Normal) > 0.45f;
    }

    // ---- pictures for the report ------------------------------------------------------------------------------

    /// <summary>What each part of the aircraft was taken for, from the left or from above, with the chosen spots outlined.</summary>
    internal LiveryImage Picture(bool top)
    {
        var v = top ? _top : _left;
        var img = new LiveryImage(v.W, v.H);
        for (int i = 0; i < img.Px.Length; i++)
        {
            if (v.Region[i] == 255) { img.Px[i] = new Color32(28, 30, 36, 255); continue; }
            var c = v.Region[i] switch { 1 => new Color(0.95f, 0.55f, 0.15f), 2 => new Color(0.3f, 0.65f, 0.95f), 0 => new Color(0.55f, 0.75f, 0.45f), _ => new Color(0.75f, 0.2f, 0.25f) };
            img.Px[i] = c * (0.45f + 0.55f * Mathf.Abs(Vector3.Dot(v.Normal[i] == Vector3.zero ? v.Out : v.Normal[i], v.Out)));
            img.Px[i].a = 255;
        }
        foreach (var t in _taken)
        {
            if (Vector3.Dot(t.Frame.Normal, v.Out) < 0.3f) continue;
            var corners = new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }.Select(c => t.Frame.At + t.Frame.Right * (c.Item1 * t.Frame.Width * 0.5f) + t.Frame.Up * (c.Item2 * t.Frame.Height * 0.5f) - v.Origin)
                .Select(p => new Vector2(Vector3.Dot(p, v.Right) / v.Step, Vector3.Dot(p, v.Up) / v.Step)).ToArray();
            for (int i = 0; i < 4; i++) LiveryGlyphs.Stroke(img, corners[i].x, corners[i].y, corners[(i + 1) % 4].x, corners[(i + 1) % 4].y, 0.8f, new Color32(255, 255, 255, 255));
        }
        return img;
    }
}
