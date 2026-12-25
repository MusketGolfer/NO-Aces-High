using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// The liveries' own random numbers (xorshift, seeded by text). Never Unity's or the radio's: a paint job must not change
/// a fight, and every computer must roll the same one. A change to how designs are rolled raises Version.
/// </summary>
internal sealed class LiveryRandom
{
    internal const int Version = 2;
    private uint _x;

    internal LiveryRandom(int seed, string stream)
    {
        unchecked
        {
            uint h = 2166136261u ^ (uint)seed;
            foreach (char c in stream + "/" + Version) { h ^= c; h *= 16777619u; }
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
            _x = h == 0 ? 1u : h;
        }
    }

    internal float Next() { _x ^= _x << 13; _x ^= _x >> 17; _x ^= _x << 5; return (_x >> 8) / 16777216f; }
    internal int Next(int n) => Mathf.Min(n - 1, (int)(Next() * n));
    internal bool Chance(float p) => Next() < p;
}

/// <summary>Everything "generatedLivery" may say, in one place: the parser, the checker, the menu and the guide all go by this.</summary>
internal static class LiveryOptions
{
    /// <summary>Styles: name, share in the automatic mix (percent), and what it is.</summary>
    internal static readonly (string Name, float Weight, string What)[] Styles =
    {
        ("air-superiority", 12f, "two greys, dark over light, small dark markings"),
        ("splinter", 9f, "hard-edged camouflage in military colours"),
        ("blotch", 9f, "soft camouflage in military colours"),
        ("digital", 8f, "square-stepped camouflage in military colours"),
        ("squadron", 22f, "plain service grey with the squadron's colour on the fins and a band round the nose"),
        ("aggressor", 11f, "large angular shapes in one family of colours"),
        ("bold-splinter", 7f, "splinter camouflage in the squadron's colours"),
        ("ace", 7f, "near-black with fins, wingtips and nose band in the squadron's colour"),
        ("racer", 5f, "white with stripes and chevrons"),
        ("split", 4f, "the squadron's colour above, dark below, on a raked line"),
        ("boss", 3f, "the squadron's colour darkened, with gold and black"),
        ("ceremonial", 3f, "polished white with thin trim in the squadron's colour and gold"),
    };

    internal static readonly string[] Placements = { "auto", "stabilizers", "fuselage", "nose", "wings", "none" };
    internal static readonly string[] Treatments = { "auto", "fullColor", "subdued", "contrast" };
    internal static readonly string[] Orientations = { "identical", "mirrored", "forward" };
    internal static readonly string[] Sides = { "both", "left", "right" };
    internal static readonly string[] Facings = { "right", "left" };
    internal static readonly string[] LeaderStyles = { "goldFinCap", "none" };
    internal static readonly string[] Keys = { "style", "palette", "emblem", "numbers", "callsigns", "leaderMarkings", "individualVariation", "seed" };
    internal static readonly string[] PaletteKeys = { "primary", "secondary", "accent" };
    internal static readonly string[] EmblemKeys = { "placement", "treatment", "orientation", "facing", "sides", "scale" };
    internal static readonly string[] NumberKeys = { "enabled", "format", "start", "placement" };
    internal const float MinScale = 0.4f, MaxScale = 1.6f;

    internal static bool IsStyle(string s) => Styles.Any(x => x.Name.Equals(s, StringComparison.OrdinalIgnoreCase));
}

/// <summary>What the author asked for ("generatedLivery"); null means: decide for me.</summary>
internal sealed class LiverySpec
{
    public string Style, Treatment, Orientation, Facing, Sides, NumberFormat, LeaderStyle;
    public string[] EmblemPlacement, NumberPlacement;
    public Color? Primary, Secondary, Accent;
    public float? Scale, Variation;
    public bool? Numbers, Callsigns;
    public int? NumberStart, Seed;

    internal LiverySpec Copy() => (LiverySpec)MemberwiseClone();

    /// <summary>Reads the block. Anything wrong is left out, with a line in problems.</summary>
    internal static LiverySpec Read(JToken token, List<string> problems)
    {
        if (token == null || token.Type == JTokenType.Null) return null;
        void Bad(string what) => problems?.Add("\"generatedLivery\": " + what);
        if (token is not JObject o) { Bad("must be a block { ... }; it is ignored."); return null; }
        var s = new LiverySpec();

        void Known(JObject block, string name, string[] keys)
        {
            foreach (var p in block.Properties())
                if (!keys.Contains(p.Name)) Bad($"unknown field \"{name}{p.Name}\"; it is ignored. Known: {string.Join(", ", keys)}.");
        }
        JObject Block(string name, string[] keys)
        {
            if (o[name] == null || o[name].Type == JTokenType.Null) return null;
            if (o[name] is not JObject b) { Bad($"\"{name}\" must be a block {{ ... }}; it is ignored."); return null; }
            Known(b, name + ".", keys);
            return b;
        }
        string Choice(JToken v, string name, string[] all)
        {
            if (v == null || v.Type == JTokenType.Null) return null;
            string hit = all.FirstOrDefault(a => a.Equals(v.ToString().Trim(), StringComparison.OrdinalIgnoreCase));
            if (hit == null) Bad($"\"{name}\": \"{v}\" is not known; use {string.Join(", ", all)}.");
            return hit;
        }
        string[] Choices(JToken v, string name, string[] all) =>
            v == null || v.Type == JTokenType.Null ? null
            : (v is JArray a ? a.Select(x => x.ToString()) : v.ToString().Split(',')).Select(x => Choice(new JValue(x.Trim()), name, all)).Where(x => x != null).ToArray() is { Length: > 0 } got ? got : null;
        Color? Colour(JToken v, string name)
        {
            if (v == null || v.Type == JTokenType.Null) return null;
            if (ColorUtility.TryParseHtmlString(v.ToString().Trim(), out var c)) { c.a = 1f; return c; }
            Bad($"\"{name}\": \"{v}\" is not a colour; use a hex code such as \"#263341\".");
            return null;
        }
        float? Number(JToken v, string name, float lo, float hi)
        {
            if (v == null || v.Type == JTokenType.Null) return null;
            if (v.Type is not (JTokenType.Integer or JTokenType.Float)) { Bad($"\"{name}\" must be a number."); return null; }
            float f = (float)v;
            if (f < lo || f > hi) Bad(string.Format(CultureInfo.InvariantCulture, "\"{0}\": {1} is out of range; {2} to {3} (it is clamped).", name, f, lo, hi));
            return Mathf.Clamp(f, lo, hi);
        }
        bool? Flag(JToken v, string name)
        {
            if (v == null || v.Type == JTokenType.Null) return null;
            if (v.Type == JTokenType.Boolean) return (bool)v;
            Bad($"\"{name}\" must be true or false.");
            return null;
        }

        Known(o, "", LiveryOptions.Keys);
        if (o["style"] is { } st && st.Type != JTokenType.Null)
        {
            var names = LiveryOptions.Styles.Select(x => x.Name).ToArray();
            if (!Variants.IsRandom(st.ToString())) s.Style = Choice(st, "style", names);
        }
        if (Block("palette", LiveryOptions.PaletteKeys) is { } pal)
        {
            s.Primary = Colour(pal["primary"], "palette.primary"); s.Secondary = Colour(pal["secondary"], "palette.secondary"); s.Accent = Colour(pal["accent"], "palette.accent");
        }
        if (Block("emblem", LiveryOptions.EmblemKeys) is { } em)
        {
            s.EmblemPlacement = Choices(em["placement"], "emblem.placement", LiveryOptions.Placements);
            s.Treatment = Choice(em["treatment"], "emblem.treatment", LiveryOptions.Treatments);
            s.Orientation = Choice(em["orientation"], "emblem.orientation", LiveryOptions.Orientations);
            s.Facing = Choice(em["facing"], "emblem.facing", LiveryOptions.Facings);
            s.Sides = Choice(em["sides"], "emblem.sides", LiveryOptions.Sides);
            s.Scale = Number(em["scale"], "emblem.scale", LiveryOptions.MinScale, LiveryOptions.MaxScale);
        }
        if (Block("numbers", LiveryOptions.NumberKeys) is { } nu)
        {
            s.Numbers = Flag(nu["enabled"], "numbers.enabled");
            s.NumberPlacement = Choices(nu["placement"], "numbers.placement", LiveryOptions.Placements);
            if (Number(nu["start"], "numbers.start", 0, 999) is { } start) s.NumberStart = Mathf.RoundToInt(start);
            if (nu["format"] is { Type: not JTokenType.Null } f)
            {
                string t = f.ToString();
                if (t.Length is 0 or > 6 || !t.Contains('0')) Bad($"\"numbers.format\": \"{t}\" must be up to six characters with a 0 for each digit, such as \"00\" or \"A-0\".");
                else s.NumberFormat = t;
            }
        }
        s.Callsigns = Flag(o["callsigns"], "callsigns");
        if (Block("leaderMarkings", new[] { "style" }) is { } le) s.LeaderStyle = Choice(le["style"], "leaderMarkings.style", LiveryOptions.LeaderStyles);
        s.Variation = Number(o["individualVariation"], "individualVariation", 0f, 1f);
        if (Number(o["seed"], "seed", 0, int.MaxValue) is { } seed) s.Seed = o["seed"].Type == JTokenType.Integer ? (int)Mathf.Min(int.MaxValue, (long)o["seed"]) : (int)seed;
        return s;
    }
}

/// <summary>One squadron's look, settled: the same on every aircraft it flies. Holds no Unity objects.</summary>
internal sealed class LiveryRecipe
{
    public string Squadron;
    public int Seed;
    public LiveryStyle Style;
    public string[] EmblemPlacement, NumberPlacement;
    public string Treatment, Orientation, Facing, Sides, NumberFormat, LeaderStyle;
    public float Scale, Variation;
    public bool Numbers, Callsigns;
    public int NumberStart;
    public bool OwnNumbers; // the author set where the numbers start
    public string Print;    // everything above in one string: the key of what is made from it

    internal static LiveryRecipe For(string squadron, Color colour, string legacyStyle, LiverySpec spec, int? seed = null)
    {
        colour = (Color)(Color32)colour; // as it travels to other players
        var r = new LiveryRecipe { Squadron = squadron ?? "", Seed = seed ?? spec?.Seed ?? Emblem.Seed("livery|" + squadron) };
        string style = spec?.Style ?? (LiveryOptions.IsStyle(legacyStyle) ? legacyStyle.ToLowerInvariant() : null);
        r.Style = LiveryStyle.Pick(r.Seed, spec?.Accent ?? colour, style);
        r.Style.Recolour(spec?.Primary, spec?.Secondary, spec?.Accent);
        r.EmblemPlacement = spec?.EmblemPlacement ?? new[] { "auto" };
        r.NumberPlacement = spec?.NumberPlacement ?? new[] { "auto" };
        r.Treatment = spec?.Treatment ?? "auto";
        r.Orientation = spec?.Orientation ?? "identical";
        r.Facing = spec?.Facing ?? "right";
        r.Sides = spec?.Sides ?? "both";
        r.Scale = spec?.Scale ?? 1f;
        r.Numbers = spec?.Numbers ?? true;
        r.Callsigns = spec?.Callsigns ?? false;
        r.NumberFormat = spec?.NumberFormat ?? "00";
        r.OwnNumbers = spec?.NumberStart != null;
        r.NumberStart = spec?.NumberStart ?? 1;
        r.LeaderStyle = spec?.LeaderStyle ?? "goldFinCap";
        r.Variation = spec?.Variation ?? 0.15f;
        string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);
        r.Print = string.Join("|", LiveryRandom.Version, r.Squadron, r.Seed, r.Style.Name, Hex(colour), Hex(r.Style.Base), Hex(r.Style.Belly), Hex(r.Style.Accent), string.Join(",", r.EmblemPlacement), string.Join(",", r.NumberPlacement),
            r.Treatment, r.Orientation, r.Facing, r.Sides, r.Scale.ToString("0.00", CultureInfo.InvariantCulture), r.Numbers, r.Callsigns, r.NumberFormat, r.LeaderStyle);
        return r;
    }

    private static readonly string[] Words = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen" };

    /// <summary>The number in a callsign ("Leviathan One", "Saber 12"), or null.</summary>
    internal static int? NumberIn(string callsign)
    {
        if (string.IsNullOrWhiteSpace(callsign)) return null;
        string digits = new(callsign.Reverse().SkipWhile(c => !char.IsDigit(c)).TakeWhile(char.IsDigit).Reverse().ToArray());
        if (digits.Length is > 0 and < 4) return int.Parse(digits);
        int w = Array.IndexOf(Words, callsign.Split(' ', '-').Last().ToLowerInvariant());
        if (w >= 0) return w;
        string last = callsign.Split(' ', '-').Last();
        if (last.Length == callsign.Length || last.Length is 0 or > 6 || last.Any(c => "IVX".IndexOf(c) < 0)) return null;
        int sum = 0;
        int value(char c) => c == 'I' ? 1 : c == 'V' ? 5 : 10;
        for (int i = 0; i < last.Length; i++) sum += i + 1 < last.Length && value(last[i]) < value(last[i + 1]) ? -value(last[i]) : value(last[i]);
        return sum;
    }

    /// <summary>
    /// Aircraft numbers. From the author's start if there is one; else from the callsign ("Saber 12" is 12); else, for a
    /// squadron with a written roster, the place in it; else a two-digit number of the pilot's own, from the callsign, so a
    /// survivor who comes back still wears it. roster: the squadron's written callsigns, or null.
    /// </summary>
    internal Dictionary<string, int> NumberAll(IReadOnlyList<string> flying, IReadOnlyList<string> roster)
    {
        var got = new Dictionary<string, int>();
        var used = new HashSet<int>();
        // The whole roster first, so that who happens to fly today changes nobody's number.
        var order = (roster ?? Array.Empty<string>()).Concat(flying.Select(f => f ?? "")).Distinct().ToList();
        for (int i = 0; i < order.Count; i++)
        {
            string who = order[i];
            int at = roster != null && i < roster.Distinct().Count() ? i : -1;
            int n = OwnNumbers ? NumberStart + (at >= 0 ? at : i)
                : NumberIn(who) ?? (at >= 0 ? NumberStart + at : 10 + Emblem.Seed(Squadron + "|" + who) % 90);
            while (!used.Add(n)) n = n >= 999 ? 1 : n + 1;
            got[who] = n;
        }
        return got;
    }

    internal string Write(int number)
    {
        int zeros = NumberFormat.Count(c => c == '0'), first = NumberFormat.IndexOf('0');
        string digits = number.ToString(new string('0', zeros), CultureInfo.InvariantCulture);
        return LiveryGlyphs.Clean(NumberFormat.Substring(0, first) + digits + NumberFormat.Substring(first).Replace("0", ""));
    }
}
