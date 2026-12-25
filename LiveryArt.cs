using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>A picture in memory (row 0 at the bottom, as Unity keeps textures). All of it runs on any thread.</summary>
internal sealed class LiveryImage
{
    public int W, H;
    public Color32[] Px;

    internal LiveryImage(int w, int h, Color32[] px) { W = w; H = h; Px = px; }
    internal LiveryImage(int w, int h) { W = w; H = h; Px = new Color32[w * h]; }

    internal Color32 At(float u, float v)
    {
        float x = Mathf.Clamp(u * W - 0.5f, 0f, W - 1f), y = Mathf.Clamp(v * H - 0.5f, 0f, H - 1f);
        int x0 = (int)x, y0 = (int)y, x1 = Math.Min(x0 + 1, W - 1), y1 = Math.Min(y0 + 1, H - 1);
        float fx = x - x0, fy = y - y0;
        // Weighted by alpha, so transparent pixels lend no colour to the edge.
        float r = 0f, g = 0f, b = 0f, a = 0f;
        void Add(Color32 c, float w) { float k = w * c.a; r += c.r * k; g += c.g * k; b += c.b * k; a += k; }
        Add(Px[y0 * W + x0], (1f - fx) * (1f - fy)); Add(Px[y0 * W + x1], fx * (1f - fy)); Add(Px[y1 * W + x0], (1f - fx) * fy); Add(Px[y1 * W + x1], fx * fy);
        return a < 0.5f ? new Color32(0, 0, 0, 0) : new Color32((byte)(r / a), (byte)(g / a), (byte)(b / a), (byte)Mathf.Clamp(a, 0f, 255f));
    }

    /// <summary>The part of the picture that shows (alpha over a tenth): x, y, width and height in 0..1. Everything if nothing shows.</summary>
    internal Rect VisibleBounds()
    {
        int x0 = W, y0 = H, x1 = -1, y1 = -1;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                if (Px[y * W + x].a > 26) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
        return x1 < 0 ? new Rect(0f, 0f, 1f, 1f) : new Rect(x0 / (float)W, y0 / (float)H, (x1 - x0 + 1) / (float)W, (y1 - y0 + 1) / (float)H);
    }

    /// <summary>Draws a part of another picture into this one (mirrored left to right if asked), shrinking smoothly.</summary>
    internal void Draw(LiveryImage src, Rect from, RectInt to, bool mirror = false, Func<Color32, Color32> treat = null)
    {
        float sx = from.width * src.W / to.width, sy = from.height * src.H / to.height;
        int n = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(sx, sy)), 1, 8);
        for (int y = 0; y < to.height; y++)
            for (int x = 0; x < to.width; x++)
            {
                float r = 0f, g = 0f, b = 0f, a = 0f;
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        float u = (x + (i + 0.5f) / n) / to.width, v = (y + (j + 0.5f) / n) / to.height;
                        if (mirror) u = 1f - u;
                        var c = src.At(from.x + u * from.width, from.y + v * from.height);
                        r += c.r * c.a; g += c.g * c.a; b += c.b * c.a; a += c.a;
                    }
                if (a < 1f) continue;
                var p = new Color32((byte)(r / a), (byte)(g / a), (byte)(b / a), (byte)(a / (n * n)));
                Over(to.x + x, to.y + y, treat != null ? treat(p) : p);
            }
    }

    /// <summary>Lays a colour over a pixel.</summary>
    internal void Over(int x, int y, Color32 c)
    {
        if (x < 0 || y < 0 || x >= W || y >= H || c.a == 0) return;
        ref var o = ref Px[y * W + x];
        float a = c.a / 255f, oa = o.a / 255f, sum = a + oa * (1f - a);
        byte Mix(byte n, byte old) => (byte)Mathf.Clamp((n * a + old * oa * (1f - a)) / sum + 0.5f, 0f, 255f);
        o = new Color32(Mix(c.r, o.r), Mix(c.g, o.g), Mix(c.b, o.b), (byte)Mathf.Clamp(sum * 255f + 0.5f, 0f, 255f));
    }

    /// <summary>An outline of the given width behind everything drawn in the cell.</summary>
    internal void Outline(RectInt cell, float width, Color32 colour)
    {
        int w = cell.width, h = cell.height, r = Mathf.CeilToInt(width);
        var alpha = new byte[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) alpha[y * w + x] = Px[(cell.y + y) * W + cell.x + x].a;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (alpha[y * w + x] == 255) continue;
                float best = 0f;
                for (int dy = -r; dy <= r && best < 1f; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        int xx = x + dx, yy = y + dy;
                        if (xx < 0 || yy < 0 || xx >= w || yy >= h || alpha[yy * w + xx] < 128) continue;
                        best = Mathf.Max(best, Mathf.Clamp01(width + 0.5f - Mathf.Sqrt(dx * dx + dy * dy)));
                    }
                if (best <= 0f) continue;
                ref var o = ref Px[(cell.y + y) * W + cell.x + x];
                float over = o.a / 255f, under = best * (colour.a / 255f) * (1f - over), sum = over + under;
                o = new Color32((byte)((o.r * over + colour.r * under) / sum), (byte)((o.g * over + colour.g * under) / sum), (byte)((o.b * over + colour.b * under) / sum), (byte)(sum * 255f));
            }
    }

    /// <summary>Smaller and smaller copies for the texture. Colours are averaged by how much they show, and spread into empty pixels.</summary>
    internal List<Color32[]> Mips()
    {
        var levels = new List<Color32[]>();
        var cur = (Color32[])Px.Clone();
        int w = W, h = H;
        while (true)
        {
            levels.Add(cur);
            if (w == 1 && h == 1) break;
            int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2);
            var next = new Color32[nw * nh];
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                {
                    float r = 0f, g = 0f, b = 0f, a = 0f;
                    for (int k = 0; k < 4; k++)
                    {
                        var c = cur[Math.Min(y * 2 + (k >> 1), h - 1) * w + Math.Min(x * 2 + (k & 1), w - 1)];
                        r += c.r * c.a; g += c.g * c.a; b += c.b * c.a; a += c.a;
                    }
                    next[y * nw + x] = a < 1f ? new Color32(0, 0, 0, 0) : new Color32((byte)(r / a), (byte)(g / a), (byte)(b / a), (byte)(a * 0.25f));
                }
            cur = next; w = nw; h = nh;
        }
        // From the small copies up: an empty pixel takes the colour its area averages to, so filtering finds no black.
        int lw = 1, lh = 1;
        for (int l = levels.Count - 2; l >= 0; l--)
        {
            int bw = Math.Max(1, W >> l), bh = Math.Max(1, H >> l);
            lw = Math.Max(1, W >> (l + 1)); lh = Math.Max(1, H >> (l + 1));
            var big = levels[l]; var small = levels[l + 1];
            for (int y = 0; y < bh; y++)
                for (int x = 0; x < bw; x++)
                    if (big[y * bw + x].a == 0) { var c = small[Math.Min(y / 2, lh - 1) * lw + Math.Min(x / 2, lw - 1)]; c.a = 0; big[y * bw + x] = c; }
        }
        return levels;
    }

    /// <summary>
    /// The picture packed for the graphics card (BC1, an eighth of the size), smaller copies after one another. Opaque
    /// pictures with sides divisible by four. Runs on any thread.
    /// </summary>
    internal static byte[] Pack(List<Color32[]> mips, int w, int h)
    {
        int total = 0;
        for (int m = 0; m < mips.Count; m++) total += Math.Max(1, ((w >> m) + 3) / 4) * Math.Max(1, ((h >> m) + 3) / 4) * 8;
        var data = new byte[total];
        int at = 0;
        for (int m = 0; m < mips.Count; m++)
        {
            int mw = Math.Max(1, w >> m), mh = Math.Max(1, h >> m), bw = Math.Max(1, (mw + 3) / 4), bh = Math.Max(1, (mh + 3) / 4), start = at;
            var px = mips[m];
            System.Threading.Tasks.Parallel.For(0, bh, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 3 }, by =>
            {
                for (int bx = 0; bx < bw; bx++) Block(px, mw, mh, bx * 4, by * 4, data, start + (by * bw + bx) * 8);
            });
            at += bw * bh * 8;
        }
        return data;
    }

    private static void Block(Color32[] px, int w, int h, int x0, int y0, byte[] to, int at)
    {
        int r0 = 255, g0 = 255, b0 = 255, r1 = 0, g1 = 0, b1 = 0, rs = 0, gs = 0, bs = 0;
        for (int i = 0; i < 16; i++)
        {
            var c = px[Math.Min(y0 + (i >> 2), h - 1) * w + Math.Min(x0 + (i & 3), w - 1)];
            r0 = Math.Min(r0, c.r); g0 = Math.Min(g0, c.g); b0 = Math.Min(b0, c.b); r1 = Math.Max(r1, c.r); g1 = Math.Max(g1, c.g); b1 = Math.Max(b1, c.b);
            rs += c.r; gs += c.g; bs += c.b;
        }
        // Which corners of the colour box the block runs between: a channel that falls while green rises swaps its ends.
        int rg = 0, bg = 0;
        for (int i = 0; i < 16; i++)
        {
            var c = px[Math.Min(y0 + (i >> 2), h - 1) * w + Math.Min(x0 + (i & 3), w - 1)];
            int dg = c.g * 16 - gs;
            rg += (c.r * 16 - rs) / 16 * dg / 16; bg += (c.b * 16 - bs) / 16 * dg / 16;
        }
        if (rg < 0) (r0, r1) = (r1, r0);
        if (bg < 0) (b0, b1) = (b1, b0);
        static int To565(int r, int g, int b) => (r * 31 + 127) / 255 << 11 | (g * 63 + 127) / 255 << 5 | (b * 31 + 127) / 255;
        int hi = To565(r1, g1, b1), lo = To565(r0, g0, b0);
        bool swap = hi < lo;
        if (swap) (hi, lo) = (lo, hi);
        to[at] = (byte)hi; to[at + 1] = (byte)(hi >> 8); to[at + 2] = (byte)lo; to[at + 3] = (byte)(lo >> 8);
        if (hi == lo) return; // one colour: all indices nought
        static void From565(int c, out int r, out int g, out int b) { r = (c >> 11) * 255 / 31; g = (c >> 5 & 63) * 255 / 63; b = (c & 31) * 255 / 31; }
        From565(hi, out int hr, out int hg, out int hb); From565(lo, out int lr, out int lg, out int lb);
        int dr = lr - hr, dgg = lg - hg, db = lb - hb, len = dr * dr + dgg * dgg + db * db;
        for (int i = 0; i < 16; i++)
        {
            var c = px[Math.Min(y0 + (i >> 2), h - 1) * w + Math.Min(x0 + (i & 3), w - 1)];
            int t = ((c.r - hr) * dr + (c.g - hg) * dgg + (c.b - hb) * db) * 6; // 0 at hi, 6 len at lo
            int index = t < len ? 0 : t < 3 * len ? 2 : t < 5 * len ? 3 : 1;
            to[at + 4 + (i >> 2)] |= (byte)(index << (i & 3) * 2);
        }
    }

    internal static Texture2D Upload(byte[] packed, int w, int h, string name)
    {
        int mips = 1;
        while (w >> mips > 0 || h >> mips > 0) mips++;
        var tex = new Texture2D(w, h, TextureFormat.DXT1, mips, false) { name = name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4, hideFlags = HideFlags.DontSave };
        tex.LoadRawTextureData(packed);
        tex.Apply(false, true);
        return tex;
    }

    /// <summary>The picture as a texture (main thread).</summary>
    internal static Texture2D Upload(List<Color32[]> mips, int w, int h, string name, bool sharp = false)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, mips.Count, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 8, hideFlags = HideFlags.DontSave };
        tex.ignoreMipmapLimit = sharp; // small lettering has nothing to spare for a low texture setting
        for (int m = 0; m < mips.Count; m++) tex.SetPixelData(mips[m], m);
        tex.Apply(false, true);
        return tex;
    }
}

/// <summary>The mod's own block lettering for numbers and callsigns: strokes on a 4 by 6 grid with cut corners.</summary>
internal static class LiveryGlyphs
{
    // Runs of grid points, x then y.
    private static readonly Dictionary<char, float[][]> Shapes = new()
    {
        ['0'] = new[] { P(1,0, 3,0, 4,1, 4,5, 3,6, 1,6, 0,5, 0,1, 1,0) },
        ['1'] = new[] { P(0.8f,4.8f, 2.2f,6, 2.2f,0), P(0.8f,0, 3.6f,0) },
        ['2'] = new[] { P(0,4.8f, 0,5, 1,6, 3,6, 4,5, 4,3.8f, 0,0.6f, 0,0, 4,0) },
        ['3'] = new[] { P(0,5, 1,6, 3,6, 4,5, 4,4, 3,3.1f, 1.4f,3.1f), P(3,3.1f, 4,2.2f, 4,1, 3,0, 1,0, 0,1) },
        ['4'] = new[] { P(3.1f,0, 3.1f,6, 0,1.9f, 4.2f,1.9f) },
        ['5'] = new[] { P(4,6, 0.2f,6, 0.2f,3.4f, 3,3.4f, 4,2.5f, 4,1, 3,0, 1,0, 0,1) },
        ['6'] = new[] { P(3.8f,5.2f, 3,6, 1,6, 0,5, 0,1, 1,0, 3,0, 4,1, 4,2.4f, 3,3.3f, 0,3.3f) },
        ['7'] = new[] { P(0,6, 4,6, 4,5.4f, 1.5f,0) },
        ['8'] = new[] { P(1,3.1f, 0,4, 0,5, 1,6, 3,6, 4,5, 4,4, 3,3.1f, 1,3.1f, 0,2.2f, 0,1, 1,0, 3,0, 4,1, 4,2.2f, 3,3.1f) },
        ['9'] = new[] { P(0.2f,0.8f, 1,0, 3,0, 4,1, 4,5, 3,6, 1,6, 0,5, 0,3.6f, 1,2.7f, 4,2.7f) },
        ['A'] = new[] { P(0,0, 0,4.6f, 1.4f,6, 2.6f,6, 4,4.6f, 4,0), P(0,2.4f, 4,2.4f) },
        ['B'] = new[] { P(0,0, 0,6, 3,6, 4,5.2f, 4,4, 3,3.1f, 0,3.1f), P(3,3.1f, 4,2.2f, 4,0.9f, 3,0, 0,0) },
        ['C'] = new[] { P(4,4.9f, 3,6, 1,6, 0,5, 0,1, 1,0, 3,0, 4,1.1f) },
        ['D'] = new[] { P(0,0, 0,6, 2.7f,6, 4,4.7f, 4,1.3f, 2.7f,0, 0,0) },
        ['E'] = new[] { P(4,6, 0,6, 0,0, 4,0), P(0,3.1f, 3.2f,3.1f) },
        ['F'] = new[] { P(4,6, 0,6, 0,0), P(0,3.1f, 3.2f,3.1f) },
        ['G'] = new[] { P(4,4.9f, 3,6, 1,6, 0,5, 0,1, 1,0, 3,0, 4,1, 4,2.8f, 2.2f,2.8f) },
        ['H'] = new[] { P(0,0, 0,6), P(4,0, 4,6), P(0,3.1f, 4,3.1f) },
        ['I'] = new[] { P(0.8f,6, 3.2f,6), P(2,6, 2,0), P(0.8f,0, 3.2f,0) },
        ['J'] = new[] { P(4,6, 4,1, 3,0, 1,0, 0,1, 0,1.8f) },
        ['K'] = new[] { P(0,0, 0,6), P(4,6, 0,2.6f), P(1.4f,3.7f, 4,0) },
        ['L'] = new[] { P(0,6, 0,0, 4,0) },
        ['M'] = new[] { P(0,0, 0,6, 2,3.4f, 4,6, 4,0) },
        ['N'] = new[] { P(0,0, 0,6, 4,0, 4,6) },
        ['O'] = new[] { P(1,0, 3,0, 4,1, 4,5, 3,6, 1,6, 0,5, 0,1, 1,0) },
        ['P'] = new[] { P(0,0, 0,6, 3,6, 4,5, 4,3.7f, 3,2.8f, 0,2.8f) },
        ['Q'] = new[] { P(1,0, 3,0, 4,1, 4,5, 3,6, 1,6, 0,5, 0,1, 1,0), P(2.4f,1.8f, 4.2f,-0.3f) },
        ['R'] = new[] { P(0,0, 0,6, 3,6, 4,5, 4,3.8f, 3,2.9f, 0,2.9f), P(2.2f,2.9f, 4,0) },
        ['S'] = new[] { P(4,5, 3,6, 1,6, 0,5, 0,4, 1,3.1f, 3,3.1f, 4,2.2f, 4,1, 3,0, 1,0, 0,1) },
        ['T'] = new[] { P(0,6, 4,6), P(2,6, 2,0) },
        ['U'] = new[] { P(0,6, 0,1, 1,0, 3,0, 4,1, 4,6) },
        ['V'] = new[] { P(0,6, 2,0, 4,6) },
        ['W'] = new[] { P(0,6, 0.8f,0, 2,3, 3.2f,0, 4,6) },
        ['X'] = new[] { P(0,0, 4,6), P(0,6, 4,0) },
        ['Y'] = new[] { P(0,6, 2,3.1f, 4,6), P(2,3.1f, 2,0) },
        ['Z'] = new[] { P(0,6, 4,6, 0,0, 4,0) },
        ['-'] = new[] { P(0.7f,3, 3.3f,3) },
        [' '] = Array.Empty<float[]>(),
    };

    private static float[] P(params float[] xy) => xy;

    internal static string Clean(string text) => new((text ?? "").ToUpperInvariant().Where(Shapes.ContainsKey).ToArray());

    /// <summary>Width over height of a piece of text.</summary>
    internal static float Aspect(string text) => text.Length == 0 ? 1f : (text.Length * 5.9f - 0.4f) / 7.5f;

    /// <summary>Draws text to fill the cell.</summary>
    internal static void Draw(LiveryImage into, RectInt cell, string text, Color32 colour, float weight = 0.72f)
    {
        text = Clean(text);
        if (text.Length == 0) return;
        float wide = text.Length * 5.9f - 0.4f, high = 7.5f, unit = Mathf.Min(cell.width / wide, cell.height / high);
        float left = cell.x + (cell.width - wide * unit) * 0.5f, low = cell.y + (cell.height - high * unit) * 0.5f;
        for (int k = 0; k < text.Length; k++)
        {
            float ox = left + (k * 5.9f + 0.75f) * unit, oy = low + 0.75f * unit;
            foreach (var run in Shapes[text[k]])
                for (int i = 0; i + 3 < run.Length; i += 2)
                    Stroke(into, ox + run[i] * unit, oy + run[i + 1] * unit, ox + run[i + 2] * unit, oy + run[i + 3] * unit, weight * unit, colour);
        }
    }

    /// <summary>A line with square ends.</summary>
    internal static void Stroke(LiveryImage into, float x0, float y0, float x1, float y1, float half, Color32 colour)
    {
        float dx = x1 - x0, dy = y1 - y0, len = Mathf.Sqrt(dx * dx + dy * dy);
        if (len < 1e-3f) return;
        dx /= len; dy /= len;
        float reach = half * 1.5f + 1f;
        for (int y = Mathf.FloorToInt(Mathf.Min(y0, y1) - reach); y <= Mathf.Max(y0, y1) + reach; y++)
            for (int x = Mathf.FloorToInt(Mathf.Min(x0, x1) - reach); x <= Mathf.Max(x0, x1) + reach; x++)
            {
                float px = x + 0.5f - x0, py = y + 0.5f - y0;
                float along = px * dx + py * dy, off = Mathf.Abs(px * dy - py * dx);
                float past = Mathf.Max(-along, along - len); // beyond the ends
                float d = Mathf.Max(off - half, past - half * 0.75f);
                // Cut the corners of the ends.
                d = Mathf.Max(d, (off + Mathf.Max(past, 0f) - half * 1.35f) * 0.7071f);
                float a = Mathf.Clamp01(0.5f - d);
                if (a <= 0f || x < 0 || y < 0 || x >= into.W || y >= into.H) continue;
                ref var o = ref into.Px[y * into.W + x];
                byte na = (byte)(a * colour.a);
                if (na > o.a) o = new Color32(colour.r, colour.g, colour.b, na); else into.Over(x, y, new Color32(colour.r, colour.g, colour.b, na));
            }
    }

    /// <summary>The test card: unmistakable top edge, an arrow that points to the viewer's right, a readable number.</summary>
    internal static LiveryImage TestCard(int size = 512)
    {
        var img = new LiveryImage(size, size);
        float s = size / 512f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                bool rim = x < 14 * s || y < 14 * s || x >= size - 14 * s || y >= size - 14 * s;
                if (y > size - 70 * s) img.Px[y * size + x] = new Color32(230, 30, 40, 255);           // top: red
                else if (rim) img.Px[y * size + x] = new Color32(20, 20, 24, 255);
                else img.Px[y * size + x] = ((int)(x / (64 * s)) + (int)(y / (64 * s))) % 2 == 0 ? new Color32(245, 245, 240, 255) : new Color32(210, 214, 220, 255);
            }
        Draw(img, new RectInt((int)(120 * s), size - (int)(62 * s), (int)(272 * s), (int)(54 * s)), "TOP", new Color32(255, 255, 255, 255));
        Draw(img, new RectInt((int)(60 * s), (int)(170 * s), (int)(392 * s), (int)(250 * s)), "27", new Color32(20, 30, 60, 255));
        var arrow = new Color32(20, 120, 220, 255);
        Stroke(img, 80 * s, 90 * s, 420 * s, 90 * s, 16 * s, arrow);
        Stroke(img, 350 * s, 140 * s, 430 * s, 90 * s, 16 * s, arrow);
        Stroke(img, 350 * s, 40 * s, 430 * s, 90 * s, 16 * s, arrow);
        return img;
    }
}
