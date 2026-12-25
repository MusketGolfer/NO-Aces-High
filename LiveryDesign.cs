using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>One pilot's marks: what is written on their aircraft.</summary>
internal struct LiveryPilot { public string Callsign; public int Number; public bool Lead; }

/// <summary>A sheet with the crest, some pilots' numbers and a patch of gold; one material draws all of an aircraft's marks.</summary>
internal sealed class LiveryAtlas
{
    public LiveryImage Image;
    public List<Color32[]> Mips;
    public readonly Dictionary<string, Marks> Cells = new();
    /// <summary>Where one pilot's own marks are on the sheet; no width: not there.</summary>
    internal sealed class Marks { public Rect Number, Callsign, Serial, Personal; }
}

/// <summary>
/// A squadron's livery on one aircraft type: the painted skin, the places of its marks and the patches they are cut to.
/// Made on a worker thread from plain data; LiveryForge and the studio turn it into textures and meshes.
/// </summary>
internal sealed class LiveryDesign
{
    public LiveryRecipe Recipe;
    public LiverySurface Surface;
    public byte[] Skin;               // the painted livery, packed (LiveryImage.Pack); null: the aircraft's paint is fixed
    private Color32[] _paint;         // while it is being made
    public int SkinSize;
    public readonly List<LiverySpot> EmblemSpots = new(), NumberSpots = new(), CallsignSpots = new(), SerialSpots = new(), PersonalSpots = new();
    public List<LiveryVerdict> Report;
    public readonly List<string> Warnings = new(); // from profiles
    public readonly List<string> Notes = new();    // about the colours
    public string LeaderMark = "none";
    public LiveryPlacement Placement;
    public long PaintMs, PlaceMs;

    private readonly List<LiveryPatch> _emblem = new(), _number = new(), _callsign = new(), _serial = new(), _personal = new(); // all but the crest: 0..1 across their cell
    private readonly List<LiveryPatch> _leader = new();
    private LiveryFins _fins;
    private LiveryImage _crest;
    private Rect _crestShows;
    private RectInt _crestCell;
    private float _callsignAspect = 4f;

    private const int Width = 1024, CrestSize = 496, Inset = 10;
    private int Height => Recipe.Callsigns || Recipe.Serials || Recipe.Personal ? 2048 : 1024;
    // Flat colours, in the gap between the crest and the numbers: gold, the leader's colour, and the odd panels.
    private static RectInt FlatCell(int i) => new(500, 4 + i * 28, 24, 24);
    private static readonly Color32[] PanelTones = { new(125, 133, 87, 255), new(107, 63, 53, 255), new(169, 175, 180, 255), new(74, 79, 85, 255) };
    private Color32 _leaderColour;
    private static readonly Color32 Gold = new(222, 172, 58, 255), Light = new(236, 238, 240, 255), Dark = new(26, 29, 34, 255);

    internal static LiveryDesign Build(LiveryAirframe airframe, LiveryRecipe recipe, LiveryImage crest, List<LiveryProfiles.Source> profiles, IEnumerable<string> callsigns)
    {
        var d = new LiveryDesign { Recipe = recipe, _crest = crest };
        d.Surface = airframe.Surface.Without(profiles.Where(p => p.Profile.Exclude != null).SelectMany(p => p.Profile.Exclude));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        d._fins = LiveryFins.Of(d.Surface);
        float low = d._fins?.Low ?? 0f, high = d._fins?.High ?? 0f;
        var place = d.Placement = new LiveryPlacement(d.Surface);
        void Warn(string w) { if (!d.Warnings.Contains(w)) d.Warnings.Add(w); }
        if (crest != null)
        {
            d._crestShows = crest.VisibleBounds();
            var shape = LiveryMarkShape.Of(crest, d._crestShows, recipe.Scale);
            shape.TurnedLeft = recipe.Turned(true); shape.TurnedRight = recipe.Turned(false);
            int w = shape.Aspect >= 1f ? CrestSize : Mathf.RoundToInt(CrestSize * shape.Aspect), h = shape.Aspect >= 1f ? Mathf.RoundToInt(CrestSize / shape.Aspect) : CrestSize;
            d._crestCell = new RectInt(0, 0, Mathf.Max(w, 32), Mathf.Max(h, 32));
            d.EmblemSpots.AddRange(place.Put("emblem", shape, recipe.EmblemPlacement, recipe.Sides, profiles, Warn));
        }
        // Paint that cannot be changed nearly always has a number of its own, which another would only blur.
        bool ownNumber = d.Surface.FixedPaint && recipe.NumberPlacement.Contains("auto");
        if (recipe.Numbers && ownNumber) place.Report.Add(new LiveryVerdict { Id = "number", Why = "the aircraft's paint is fixed and may have its own number; name a place in the squadron file to have one all the same" });
        else if (recipe.Numbers)
        {
            var shape = new LiveryMarkShape { Aspect = LiveryGlyphs.Aspect(recipe.Write(88)) };
            d.NumberSpots.AddRange(place.Put("number", shape, recipe.NumberPlacement, "both", profiles, Warn));
        }
        if (recipe.Callsigns)
        {
            d._callsignAspect = Mathf.Clamp(callsigns.Select(c => LiveryGlyphs.Aspect(LiveryGlyphs.Clean(c))).DefaultIfEmpty(4f).Max(), 3f, 9f);
            d.CallsignSpots.AddRange(place.Put("callsign", new LiveryMarkShape { Aspect = d._callsignAspect, Usual = 0.2f }, new[] { "auto" }, "both", profiles, Warn));
        }
        if (recipe.Personal)
            d.PersonalSpots.AddRange(place.Put("personal", new LiveryMarkShape { Aspect = 1f, Usual = 0.4f }, new[] { "nose", "fuselage" }, "left", profiles, Warn));
        if (recipe.Serials)
            d.SerialSpots.AddRange(place.Put("serial", new LiveryMarkShape { Aspect = LiveryGlyphs.Aspect("AA-000"), Usual = 0.17f }, new[] { "fuselage", "stabilizers" }, "both", profiles, Warn));
        d.CutAll();
        d.Report = place.Report;
        d.PlaceMs = clock.ElapsedMilliseconds;
        clock.Restart();
        if (airframe.Detail != null)
        {
            // The band round the nose keeps clear of the number: just ahead of it, or behind if the nose is too short.
            float band = 0.86f, tail = d.Surface.Bounds.min.z, len = Mathf.Max(d.Surface.Bounds.size.z, 1f);
            foreach (var n in d.NumberSpots.Where(x => x.Id.StartsWith("nose")))
            {
                float at = (n.Frame.At.z - tail) / len, half = n.Frame.Width * 0.5f / len + 0.03f;
                if (Mathf.Abs(band - at) < half) band = at + half < 0.93f ? at + half : at - half;
            }
            d.SkinSize = airframe.DetailSize;
            var px = LiveryPaint.Paint(d.Surface, airframe.Detail, d.SkinSize, recipe.Style, low, high, band, d._fins, recipe.Style.Large is not (LiveryStyle.Shape.OneWing or LiveryStyle.Shape.Diagonal) || d.WingsApart());
            d._paint = px;
            d.Skin = LiveryImage.Pack(new LiveryImage(d.SkinSize, d.SkinSize, px).Mips(), d.SkinSize, d.SkinSize);
        }
        d.MarkLeader();
        d._inkNumber = d.Ink(d.NumberSpots); d._inkCallsign = d.Ink(d.CallsignSpots); d._inkSerial = d.Ink(d.SerialSpots);
        d._underCrest = d.EmblemSpots.Count > 0 ? d.Under(d.EmblemSpots[0], out _, out _) : Color.grey;
        d.Remark();
        d._paint = null;
        d.PaintMs = clock.ElapsedMilliseconds;
        return d;
    }

    /// <summary>Whether the two wings have paint of their own; some models use one piece of texture for both.</summary>
    private bool WingsApart()
    {
        var map = LiveryMap.Strip(Surface, 256, 0, 256, null);
        int wing = 0, shared = 0;
        for (int i = 0; i < 256 * 256; i++)
            if (map.Covered[i] && map.Region[i] == LiverySurface.Region.Wing) { wing++; if ((map.Shared[i] & LiveryMap.SharedLeftRight) != 0) shared++; }
        if (wing > 0 && shared < wing * 0.08f) return true;
        Notes.Add("This aircraft's wings share their paint, so the one-sided shape became a chevron.");
        return false;
    }

    // ---- the leader, and odd panels ------------------------------------------------------------------------------

    private bool Is(int tri, LiverySurface.Region r) => Surface.Regions[tri] == r;
    private Vector3 Mid(int tri) { var t = Surface.Skin[tri]; return (t.A + t.B + t.C) / 3f; }

    /// <summary>The average colour of the finished paint over part of the skin.</summary>
    private Color Mean(Func<int, bool> take)
    {
        float r = 0f, g = 0f, b = 0f, all = 0f;
        if (_paint != null)
            for (int i = 0; i < Surface.Skin.Count; i++)
            {
                if (!take(i)) continue;
                var t = Surface.Skin[i];
                float area = Vector3.Cross(t.B - t.A, t.C - t.A).magnitude;
                var c = Texel((t.A0 + t.B0 + t.C0) / 3f);
                r += c.r * area; g += c.g * area; b += c.b * area; all += area;
            }
        return all <= 0f ? new Color(0.5f, 0.52f, 0.54f) : new Color(r / all / 255f, g / all / 255f, b / all / 255f);
    }

    private Color32 Texel(Vector2 at) =>
        _paint[Mathf.Clamp((int)(Mathf.Repeat(at.y, 1f) * SkinSize), 0, SkinSize - 1) * SkinSize + Mathf.Clamp((int)(Mathf.Repeat(at.x, 1f) * SkinSize), 0, SkinSize - 1)];

    private static float Apart(Color a, Color b) => Mathf.Abs(Lum(a) - Lum(b)) + 0.35f * (Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b)) / 3f;

    /// <summary>
    /// The leader's distinction: a piece of skin in one colour, chosen to stand out from what is under it. One that needs
    /// fins goes round the tail on an aircraft without them, and if that has no room either, the number carries it.
    /// </summary>
    private void MarkLeader()
    {
        _leader.Clear();
        string how = Recipe.LeaderStyle;
        if (how is "none" or null) { LeaderMark = "none"; return; }
        var b = Surface.Bounds;
        float len = Mathf.Max(b.size.z, 1f), half = Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x));
        float Z(float t) => b.min.z + t * len;
        bool Fin(int i) => Is(i, LiverySurface.Region.Fin);
        bool Body(int i) => Is(i, LiverySurface.Region.Fuselage) && Mathf.Abs(Mid(i).x) < half * 0.35f;
        var gold = Uv(FlatCell(0)).center;
        var own = Uv(FlatCell(1)).center;
        if (_fins == null && how is "goldFinCap") how = NumberSpots.Count > 0 ? "goldNumber" : "tailBand";
        else if (_fins == null && how is "finCap" or "band" or "rudder") how = "tailBand";
        float low = _fins?.Low ?? 0f, high = _fins?.High ?? 0f, tall = high - low;
        if (how == "number" && NumberSpots.Count == 0) how = _fins != null ? "finCap" : "tailBand";
        if (how == "band")
        {
            // Clear of the crest: above it if there is room, else below.
            var on = EmblemSpots.Where(s => s.Id.StartsWith("fin")).Select(s => s.Frame).ToList();
            float top = on.Count > 0 ? on.Max(f => f.At.y + f.Height * 0.5f) : low + tall * 0.55f, foot = on.Count > 0 ? on.Min(f => f.At.y - f.Height * 0.5f) : low + tall * 0.5f;
            float from = high - top > tall * 0.16f ? top + tall * 0.03f : foot - tall * 0.14f;
            if (from < low + tall * 0.04f) how = "finCap";
            else { Colour(Fin); _leader.AddRange(LiveryDecals.Section(Surface, Fin, own, (new Vector3(0f, from, 0f), Vector3.down), (new Vector3(0f, from + tall * 0.11f, 0f), Vector3.up))); }
        }
        switch (how)
        {
            case "goldFinCap": case "finCap":
                Colour(Fin);
                _leader.AddRange(LiveryDecals.Section(Surface, Fin, how == "finCap" ? own : gold, (new Vector3(0f, high - Mathf.Min(tall * 0.12f, 0.6f), 0f), Vector3.down)));
                break;
            case "rudder":
                if (_fins.Point.z < -1e6f) goto case "finCap";
                Colour(i => Fin(i) && _fins.OnRudder(Mid(i)));
                _leader.AddRange(LiveryDecals.Section(Surface, Fin, own, (_fins.Point, _fins.Forward), (new Vector3(0f, low + tall * 0.12f, 0f), Vector3.down)));
                break;
            case "spine":
                bool Back(int i) => Is(i, LiverySurface.Region.Fuselage) && (Surface.Skin[i].Na + Surface.Skin[i].Nb + Surface.Skin[i].Nc).normalized.y > 0.5f;
                float wide = Mathf.Max(0.16f, half * 0.04f);
                Colour(i => Back(i) && Mathf.Abs(Mid(i).x) < wide);
                _leader.AddRange(LiveryDecals.Section(Surface, Back, own, (new Vector3(wide, 0f, 0f), Vector3.right), (new Vector3(-wide, 0f, 0f), Vector3.left), (new Vector3(0f, 0f, Z(0.12f)), Vector3.back), (new Vector3(0f, 0f, Z(0.72f)), Vector3.forward)));
                break;
            case "wingtips":
                bool Tip(int i) => Is(i, LiverySurface.Region.Wing);
                Colour(i => Tip(i) && Mathf.Abs(Mid(i).x) > half * 0.85f);
                foreach (float side in new[] { -1f, 1f }) _leader.AddRange(LiveryDecals.Section(Surface, Tip, own, (new Vector3(side * half * 0.87f, 0f, 0f), new Vector3(-side, 0f, 0f))));
                break;
            case "tailBand":
                Colour(i => Body(i) && Mid(i).z > Z(0.09f) && Mid(i).z < Z(0.2f));
                _leader.AddRange(LiveryDecals.Section(Surface, Body, own, (new Vector3(0f, 0f, Z(0.12f)), Vector3.back), (new Vector3(0f, 0f, Z(0.165f)), Vector3.forward)));
                break;
        }
        if (how is not ("number" or "goldNumber") && _leader.Sum(x => x.Area) < 0.05f) { _leader.Clear(); how = "number"; }
        LeaderMark = how;

        void Colour(Func<int, bool> where)
        {
            Color under = Mean(where);
            if (Recipe.Style.Tonal) { _leaderColour = Color.Lerp(under, Light, 0.3f); return; }
            foreach (var c in new[] { Recipe.Style.Accent, Recipe.Style.Accent2 }) if (Apart(c, under) > 0.26f) { _leaderColour = c; return; }
            _leaderColour = Lum(under) > 0.45f ? Dark : Light;
        }
    }

    /// <summary>One or two panels in a tone from somewhere else, by the pilot's callsign: no two aircraft of a flight alike.</summary>
    private List<LiveryPatch> OddPanels(string callsign)
    {
        var got = new List<LiveryPatch>();
        var rnd = new LiveryRandom(Recipe.Seed, "panels/" + callsign);
        var b = Surface.Bounds;
        float len = Mathf.Max(b.size.z, 1f), half = Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x));
        int first = rnd.Next(4), count = 1 + rnd.Next(2);
        for (int k = 0; k < count; k++)
        {
            var at = Uv(FlatCell(2 + rnd.Next(PanelTones.Length))).center;
            float side = rnd.Chance(0.5f) ? 1f : -1f, x = half * (0.45f + 0.25f * rnd.Next()), z = b.min.z + len * (0.2f + 0.35f * rnd.Next());
            switch ((first + k) % 4)
            {
                case 0: case 1: // a strip of one wing, both faces
                    got.AddRange(LiveryDecals.Section(Surface, i => Is(i, LiverySurface.Region.Wing), at, (new Vector3(side * x, 0f, 0f), new Vector3(-side, 0f, 0f)), (new Vector3(side * (x + half * 0.16f), 0f, 0f), new Vector3(side, 0f, 0f))));
                    break;
                case 2: // a ring of the body
                    got.AddRange(LiveryDecals.Section(Surface, i => Is(i, LiverySurface.Region.Fuselage) && Mathf.Abs(Mid(i).x) < half * 0.35f, at, (new Vector3(0f, 0f, z), Vector3.back), (new Vector3(0f, 0f, z + len * 0.055f), Vector3.forward)));
                    break;
                default: // one fin's lower half
                    if (_fins != null) got.AddRange(LiveryDecals.Section(Surface, i => Is(i, LiverySurface.Region.Fin) && (Mid(i).x * side > 0.3f || Mathf.Abs(Mid(i).x) <= 0.3f), at, (new Vector3(0f, Mathf.Lerp(_fins.Low, _fins.High, 0.34f), 0f), Vector3.up)));
                    break;
            }
        }
        return got;
    }

    /// <summary>Says where colours the author has fixed do not go together; they are not changed.</summary>
    private void Remark()
    {
        if (_paint == null) return;
        var s = Recipe.Style;
        if (!s.Tonal && s.Trim.Any(t => t is "finColour" or "finBands" or "rudder" or "wingtips" or "noseBand" or "spine" or "tailBand" or "sideStripe") && Apart(s.Accent, s.Base) < 0.12f)
            Notes.Add("The accent is close to the main colour: the trim will hardly show.");
        if (_crest != null && EmblemSpots.Count > 0 && Faint(out _) && Recipe.Treatment == "fullColor") Notes.Add("The crest is close to the paint under it; \"auto\" or \"contrast\" would outline it.");
        if (_crest != null && EmblemSpots.Count > 0 && EmblemSpots.All(e => e.Frame.Height < 0.45f)) Notes.Add("The crest is small on this aircraft: it will be read close by only.");
    }

    /// <summary>Whether the crest as a whole hardly stands out from the paint.</summary>
    private bool Faint(out float lum)
    {
        float sum = 0f, weight = 0f;
        for (int i = 0; i < _crest.Px.Length; i += 7) { var c = _crest.Px[i]; sum += Lum(c) * c.a; weight += c.a; }
        lum = weight > 0f ? sum / weight : 0f;
        return weight > 0f && Mathf.Abs(lum - Lum(_underCrest)) < 0.16f;
    }

    private void CutAll()
    {
        _emblem.Clear(); _number.Clear(); _callsign.Clear(); _serial.Clear(); _personal.Clear();
        foreach (var s in EmblemSpots)
        {
            var uv = Uv(_crestCell);
            if (Recipe.Turned(!s.Id.EndsWith("right"))) uv = new Rect(uv.xMax, uv.y, -uv.width, uv.height);
            _emblem.AddRange(Cut(s, uv, _crestCell));
        }
        foreach (var s in NumberSpots) _number.AddRange(Cut(s, new Rect(0f, 0f, 1f, 1f), NumberSize));
        foreach (var s in CallsignSpots) _callsign.AddRange(Cut(s, new Rect(0f, 0f, 1f, 1f), CallsignSize));
        foreach (var s in SerialSpots) _serial.AddRange(Cut(s, new Rect(0f, 0f, 1f, 1f), SerialSize));
        foreach (var s in PersonalSpots) _personal.AddRange(Cut(s, new Rect(0f, 0f, 1f, 1f), PersonalSize));
    }

    internal IEnumerable<(string mark, LiverySpot spot)> AllSpots() =>
        EmblemSpots.Select(s => ("crest", s)).Concat(NumberSpots.Select(s => ("number", s))).Concat(CallsignSpots.Select(s => ("callsign", s))).Concat(SerialSpots.Select(s => ("serial", s))).Concat(PersonalSpots.Select(s => ("personal mark", s)));

    /// <summary>Puts one mark somewhere else by hand; false if there is no skin there.</summary>
    internal bool Move(string id, LiveryFrame f)
    {
        var s = AllSpots().FirstOrDefault(x => x.spot.Id == id).spot;
        if (s == null || !Placement.Stands(ref f, out int rend)) return false;
        s.Frame = f; s.Rend = rend; s.Source = "moved by hand (not saved) profile";
        CutAll();
        return true;
    }

    private RectInt NumberSize => new(0, 0, 240, Mathf.Clamp(Mathf.RoundToInt(240f / LiveryGlyphs.Aspect(Recipe.Write(88))), 40, 160));
    private RectInt CallsignSize => new(0, 0, 500, Mathf.Clamp(Mathf.RoundToInt(500f / _callsignAspect), 40, 160));

    private static readonly RectInt PersonalSize = new(0, 0, 144, 144);
    private static RectInt SerialSize => new(0, 0, 300, Mathf.RoundToInt((300 - 2 * Inset) / LiveryGlyphs.Aspect("AA-000")) + 2 * Inset);

    private Rect Uv(RectInt c) => new(c.x / (float)Width, c.y / (float)Height, c.width / (float)Width, c.height / (float)Height);

    /// <summary>The mark's patches at a spot. Its cell has a rim for the outline, so the frame grows by as much.</summary>
    private List<LiveryPatch> Cut(LiverySpot s, Rect uv, RectInt cell)
    {
        var f = s.Frame;
        f.Width *= cell.width / (float)(cell.width - 2 * Inset);
        f.Height *= cell.height / (float)(cell.height - 2 * Inset);
        return LiveryDecals.Project(Surface, f, uv, new Color32(255, 255, 255, 255), out _, s.Source.Contains("profile"));
    }

    // ---- what the marks look like ------------------------------------------------------------------------------

    /// <summary>The paint under a spot; a middling grey where the aircraft's paint is not ours.</summary>
    internal Color Under(LiverySpot s, out float darkest, out float lightest)
    {
        var f = s.Frame;
        darkest = lightest = 0.52f;
        if (_paint == null) return new Color(0.5f, 0.52f, 0.54f);
        float r = 0f, g = 0f, b = 0f; int n = 0;
        darkest = 1f; lightest = 0f;
        for (int y = -3; y <= 3; y++)
            for (int x = -5; x <= 5; x++)
            {
                Vector3 p = f.At + f.Right * (x * 0.1f * f.Width) + f.Up * (y * 0.16f * f.Height) + f.Normal * 1.2f;
                float t = Surface.Rays.Cast(p, -f.Normal, 0f, 2.4f, out int id);
                if (!Surface.IsSkin(id)) continue;
                var tri = Surface.Skin[id];
                Vector3 q = p - f.Normal * t, e0 = tri.B - tri.A, e1 = tri.C - tri.A, e2 = q - tri.A;
                float d00 = Vector3.Dot(e0, e0), d01 = Vector3.Dot(e0, e1), d11 = Vector3.Dot(e1, e1), d20 = Vector3.Dot(e2, e0), d21 = Vector3.Dot(e2, e1), den = d00 * d11 - d01 * d01;
                if (Mathf.Abs(den) < 1e-12f) continue;
                float v = (d11 * d20 - d01 * d21) / den, w = (d00 * d21 - d01 * d20) / den;
                Vector2 at = tri.A0 * (1f - v - w) + tri.B0 * v + tri.C0 * w;
                var c = Texel(at);
                r += c.r; g += c.g; b += c.b; n++;
                darkest = Mathf.Min(darkest, Lum(c)); lightest = Mathf.Max(lightest, Lum(c));
            }
        return n == 0 ? new Color(0.5f, 0.52f, 0.54f) : new Color(r / n / 255f, g / n / 255f, b / n / 255f);
    }

    private static float Lum(Color c) => 0.3f * c.r + 0.59f * c.g + 0.11f * c.b;

    private (Color32 ink, Color32 rim, bool outline) _inkNumber, _inkCallsign, _inkSerial;
    private Color _underCrest;
    private bool _plate;

    /// <summary>Dark or light lettering, whichever stands out more from the worst of the paint under it; outlined if that is little.</summary>
    private (Color32 ink, Color32 rim, bool outline) Ink(List<LiverySpot> spots)
    {
        if (spots.Count == 0) return (Dark, Light, false);
        // The worst of the paint anywhere under it, on either side: a band that cuts through a figure counts.
        Color on = Color.clear;
        float low = 1f, high = 0f;
        foreach (var s in spots) { on += Under(s, out float l, out float h) / spots.Count; low = Mathf.Min(low, l); high = Mathf.Max(high, h); }
        float dark = low - Lum(Dark), light = Lum(Light) - high;
        bool useDark = dark > light;
        Color ink = useDark ? Dark : Light;
        // A quiet scheme keeps its numbers quiet, as long as they can be read.
        if (Recipe.Style.Tonal && !Surface.FixedPaint && Mathf.Max(dark, light) > 0.2f) return (Color.Lerp(on, ink, 0.55f), Light, false);
        // Paint that is light in one place and dark in another defeats any ink: the number gets a plate to stand on.
        if (spots == NumberSpots) _plate = !Surface.FixedPaint && Mathf.Max(dark, light) < 0.12f;
        bool rim = Surface.FixedPaint || Recipe.Style.Bold || Mathf.Max(dark, light) < 0.28f;
        return (rim ? ink : Color.Lerp(on, ink, 0.85f), useDark ? Light : Dark, rim);
    }

    /// <summary>Draws a sheet for these pilots (worker thread). Pilots who do not fit are left out.</summary>
    internal LiveryAtlas Draw(IReadOnlyList<LiveryPilot> pilots)
    {
        var a = new LiveryAtlas { Image = new LiveryImage(Width, Height) };
        var img = a.Image;
        void Fill(RectInt c, Color32 colour) { for (int y = c.yMin; y < c.yMax; y++) for (int x = c.xMin; x < c.xMax; x++) img.Px[y * Width + x] = colour; }
        Fill(FlatCell(0), Gold); Fill(FlatCell(1), _leaderColour);
        for (int i = 0; i < PanelTones.Length; i++) Fill(FlatCell(2 + i), PanelTones[i]);
        if (_crest != null && EmblemSpots.Count > 0)
        {
            var under = _underCrest;
            bool faint = Faint(out _), subdued = Recipe.Treatment == "subdued" || Recipe.Treatment == "auto" && Recipe.Style.Tonal && !Surface.FixedPaint;
            Func<Color32, Color32> treat = null;
            if (subdued)
                treat = c =>
                {
                    // Two steps of tone from the paint itself, by how light the crest is there.
                    float l = Lum(c), dark = Lum(under) > 0.32f ? -1f : 1f;
                    Color t = Color.Lerp(under, dark < 0f ? Color.black : Color.white, 0.12f + 0.42f * (dark < 0f ? 1f - l : l));
                    t.a = c.a / 255f;
                    return t;
                };
            var inner = new RectInt(_crestCell.x + Inset, _crestCell.y + Inset, _crestCell.width - 2 * Inset, _crestCell.height - 2 * Inset);
            img.Draw(_crest, _crestShows, inner, false, treat);
            if (Recipe.Treatment == "contrast" || Recipe.Treatment == "auto" && faint && !subdued) img.Outline(_crestCell, 5f, Lum(under) > 0.45f ? Dark : Light);
        }
        // Numbers: two rows of cells beside the crest, then rows above it.
        var free = new Queue<Vector2Int>();
        for (int y = 0; y + NumberSize.height <= 496; y += NumberSize.height + 4) { free.Enqueue(new Vector2Int(528, y)); free.Enqueue(new Vector2Int(776, y)); }
        for (int y = 528; y + NumberSize.height <= 1024; y += NumberSize.height + 4) for (int x = 0; x + 240 <= Width; x += 248) free.Enqueue(new Vector2Int(x, y));
        var number = _inkNumber; var letters = _inkCallsign;
        // Callsigns, serials and personal marks: a row for each pilot, above.
        int row = 1040, rowHeight = Mathf.Max(CallsignSize.height, Mathf.Max(SerialSize.height, PersonalSize.height)) + 4;
        bool rows = CallsignSpots.Count + SerialSpots.Count + PersonalSpots.Count > 0;
        RectInt Inner(RectInt c) => new(c.x + Inset, c.y + Inset, c.width - 2 * Inset, c.height - 2 * Inset);
        void Write(RectInt cell, string text, (Color32 ink, Color32 rim, bool outline) how, float weight)
        {
            LiveryGlyphs.Draw(img, Inner(cell), text, how.ink);
            if (how.outline) img.Outline(cell, weight, how.rim);
        }
        foreach (var p in pilots)
        {
            if (a.Cells.ContainsKey(p.Callsign ?? "") || free.Count == 0 || rows && row + rowHeight > Height) continue;
            var m = new LiveryAtlas.Marks();
            if (NumberSpots.Count > 0)
            {
                var at = free.Dequeue();
                var cell = new RectInt(at.x, at.y, NumberSize.width, NumberSize.height);
                if (p.Lead && LeaderMark == "goldNumber") Write(cell, Recipe.Write(p.Number), (Gold, Dark, true), 4f);
                else if (p.Lead && LeaderMark == "number")
                {
                    // The other way round: the ink becomes the plate and the figures are cut from it.
                    Fill(new RectInt(cell.x + 3, cell.y + 3, cell.width - 6, cell.height - 6), number.ink);
                    LiveryGlyphs.Draw(img, Inner(cell), Recipe.Write(p.Number), Lum(number.ink) > 0.45f ? Dark : Light);
                }
                else if (_plate)
                {
                    Fill(new RectInt(cell.x + 3, cell.y + 3, cell.width - 6, cell.height - 6), number.rim);
                    LiveryGlyphs.Draw(img, Inner(cell), Recipe.Write(p.Number), number.ink);
                }
                else Write(cell, Recipe.Write(p.Number), number, 3f);
                m.Number = Uv(cell);
            }
            if (CallsignSpots.Count > 0)
            {
                var cell = new RectInt(0, row, CallsignSize.width, CallsignSize.height);
                Write(cell, p.Callsign, letters, 3f);
                m.Callsign = Uv(cell);
            }
            if (SerialSpots.Count > 0)
            {
                var cell = new RectInt(504, row, SerialSize.width, SerialSize.height);
                Write(cell, Recipe.Serial(p.Callsign), _inkSerial, 2.5f);
                m.Serial = Uv(cell);
            }
            if (PersonalSpots.Count > 0)
            {
                // A small figure of the pilot's own, never the squadron's.
                int own = Emblem.Seed(Recipe.Squadron + "|own|" + p.Callsign) % CrestDesign.Figures.Length;
                if (CrestDesign.Figures[own] == Recipe.Crest?.Figure) own = (own + 1) % CrestDesign.Figures.Length;
                var cell = new RectInt(808, row, PersonalSize.width, PersonalSize.height);
                var art = new LiveryImage(128, 128, new CrestDesign { Figure = CrestDesign.Figures[own], Field = "open" }.Paint(Recipe.Style.Bold ? Recipe.Style.Accent : Color.Lerp(Recipe.Style.Accent, Color.grey, 0.25f), Lum(Recipe.Style.Base) > 0.4f ? "darkOnLight" : "lightOnDark", 128));
                img.Draw(art, new Rect(0f, 0f, 1f, 1f), Inner(cell));
                m.Personal = Uv(cell);
            }
            if (rows) row += rowHeight;
            a.Cells[p.Callsign ?? ""] = m;
        }
        a.Mips = img.Mips();
        return a;
    }

    /// <summary>All of one pilot's patches, one per renderer.</summary>
    internal List<LiveryPatch> For(LiveryAtlas atlas, LiveryPilot p)
    {
        IEnumerable<LiveryPatch> all = _emblem;
        if (atlas.Cells.TryGetValue(p.Callsign ?? "", out var cell))
        {
            if (cell.Number.width > 0f) all = all.Concat(_number.Select(x => Into(x, cell.Number)));
            if (cell.Callsign.width > 0f) all = all.Concat(_callsign.Select(x => Into(x, cell.Callsign)));
            if (cell.Serial.width > 0f) all = all.Concat(_serial.Select(x => Into(x, cell.Serial)));
            if (cell.Personal.width > 0f) all = all.Concat(_personal.Select(x => Into(x, cell.Personal)));
        }
        if (Recipe.Style.Replaced) all = all.Concat(OddPanels(p.Callsign));
        if (p.Lead) all = all.Concat(_leader);
        return LiveryDecals.Merge(all);
    }

    private static LiveryPatch Into(LiveryPatch p, Rect cell) => new()
    {
        Rend = p.Rend, Vertices = p.Vertices, Normals = p.Normals, Colours = p.Colours, Triangles = p.Triangles, Area = p.Area,
        Uvs = p.Uvs.Select(u => new Vector2(cell.x + u.x * cell.width, cell.y + u.y * cell.height)).ToList(),
    };
}
