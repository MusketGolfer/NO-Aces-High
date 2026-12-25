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
    /// <summary>
    /// The automatic mix: families and how many squadrons in a hundred get one (setting LiveryMix). A squadron's strength
    /// plays no part in it.
    /// </summary>
    internal static readonly (string Name, float Share)[] Families =
    {
        ("conventional", 25f), ("camouflage", 20f), ("low-visibility", 15f), ("aggressor", 12f), ("colours", 10f), ("field-modified", 8f), ("ceremonial", 6f), ("exceptional", 4f),
    };

    /// <summary>
    /// Styles: name, family, weight within the family, and what it is. A name's look must never change, or saved rivals
    /// would be repainted: a new idea gets a new name.
    /// </summary>
    internal static readonly (string Name, string Family, float Weight, string What)[] Styles =
    {
        ("squadron", "conventional", 7f, "service grey, the squadron's colour on the fins and a band round the nose"),
        ("air-superiority", "conventional", 6f, "two greys, dark over light, small dark markings"),
        ("service", "conventional", 7f, "service grey with one unit stripe"),
        ("plain", "conventional", 5f, "bare service grey; the crest does the talking"),
        ("splinter", "camouflage", 6f, "hard-edged camouflage in military colours"),
        ("blotch", "camouflage", 5f, "soft camouflage in military colours"),
        ("digital", "camouflage", 4f, "square-stepped camouflage in military colours"),
        ("striped", "camouflage", 3f, "wavering bands across the aircraft in military colours"),
        ("disruptive", "camouflage", 2f, "two tones in a few very large shapes"),
        ("low-visibility", "low-visibility", 10f, "close greys, a tonal crest and quiet numbers"),
        ("night", "low-visibility", 5f, "almost black, with pale markings"),
        ("aggressor", "aggressor", 9f, "large angular shapes in one family of colours"),
        ("bold-splinter", "aggressor", 3f, "splinter camouflage in the squadron's colours"),
        ("ace", "colours", 4f, "near-black with fins, wingtips and nose band in the squadron's colour"),
        ("split", "colours", 2f, "the squadron's colour above, dark below, on a raked line"),
        ("spearhead", "colours", 2f, "one broad chevron across wings and body"),
        ("vanguard", "colours", 2f, "the forward third in the squadron's colour"),
        ("field-modified", "field-modified", 8f, "a shared scheme with replacement panels, different on every aircraft"),
        ("racer", "ceremonial", 3f, "white with stripes and chevrons"),
        ("ceremonial", "ceremonial", 3f, "polished white with thin trim in the squadron's colour and gold"),
        ("boss", "exceptional", 1f, "the squadron's colour darkened, with gold and black"),
        ("one-wing", "exceptional", 1f, "a single painted wing"),
        ("underside", "exceptional", 1f, "quiet above, the squadron's colour from below"),
        ("diagonal", "exceptional", 1f, "two colours, divided corner to corner"),
        ("sweep", "exceptional", 1f, "a curve of colour rising from the nose to the fins"),
    };

    private static string _mixText;
    private static float[] _mix;

    /// <summary>Whether the player has changed the mix (then other players have to be told what was picked).</summary>
    internal static bool OwnMix => !string.IsNullOrWhiteSpace(Plugin.LiveryMix?.Value) && !Mix().SequenceEqual(Families.Select(f => f.Share));

    /// <summary>The families' shares, with the player's own ("camouflage 40, exceptional 0") where given.</summary>
    internal static float[] Mix()
    {
        string text = Plugin.LiveryMix?.Value ?? "";
        if (_mix != null && text == _mixText) return _mix;
        var mix = Families.Select(f => f.Share).ToArray();
        foreach (var item in text.Split(','))
        {
            var w = item.Trim().Split(new[] { ' ', '=', ':' }, StringSplitOptions.RemoveEmptyEntries);
            if (w.Length == 0) continue;
            int i = Array.FindIndex(Families, f => f.Name.Equals(w[0], StringComparison.OrdinalIgnoreCase));
            if (i >= 0 && w.Length == 2 && float.TryParse(w[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && v >= 0f && v <= 1000f) mix[i] = v;
            else Plugin.Log.LogWarning($"LiveryMix: \"{item.Trim()}\" is not understood; write a family and a number, such as \"camouflage 40\". Families: {string.Join(", ", Families.Select(f => f.Name))}.");
        }
        if (mix.Sum() <= 0f) mix = Families.Select(f => f.Share).ToArray();
        _mixText = text;
        return _mix = mix;
    }

    /// <summary>The style for a point 0..1 of the mix.</summary>
    internal static string StyleAt(float at)
    {
        var mix = Mix();
        at *= mix.Sum();
        int f = 0;
        while (f < mix.Length - 1 && (at -= mix[f]) >= 0f) f++;
        if (at < 0f) at += mix[f];
        while (mix[f] <= 0f && f > 0) f--;
        var own = Styles.Where(s => s.Family == Families[f].Name).ToList();
        at = Mathf.Clamp01(at / Mathf.Max(mix[f], 1e-4f)) * own.Sum(s => s.Weight);
        foreach (var s in own) if ((at -= s.Weight) < 0f) return s.Name;
        return own[own.Count - 1].Name;
    }

    internal static readonly string[] Placements = { "auto", "stabilizers", "fuselage", "nose", "wings", "none" };
    internal static readonly string[] Treatments = { "auto", "fullColor", "subdued", "contrast" };
    internal static readonly string[] Orientations = { "auto", "identical", "mirrored", "forward" };
    internal static readonly string[] Sides = { "both", "left", "right" };
    internal static readonly string[] Facings = { "right", "left" };
    internal static readonly string[] LeaderStyles = { "auto", "goldFinCap", "finCap", "band", "rudder", "spine", "wingtips", "tailBand", "number", "none" };
    internal static readonly string[] Trims = { "finColour", "finBands", "rudder", "wingtips", "noseBand", "noseCone", "spine", "chevrons", "antiGlare", "tailBand", "sideStripe" };
    internal static readonly string[] Conventions = { "auto", "sequence", "flights", "scattered" };
    /// <summary>The parts of a design that roll their own dice: one can be rolled again and the rest stay.</summary>
    internal static readonly string[] Parts = { "palette", "pattern", "trim", "crest", "crestColours", "numbers" };
    internal static readonly string[] Keys = { "style", "palette", "emblem", "numbers", "callsigns", "leaderMarkings", "individualVariation", "seed", "seeds", "trim", "serials", "personalMarks", "version" };
    internal static readonly string[] PaletteKeys = { "primary", "secondary", "accent", "accent2", "underside", "camouflage" };
    internal static readonly string[] EmblemKeys = { "placement", "treatment", "orientation", "facing", "sides", "scale", "design", "colours" };
    internal static readonly string[] NumberKeys = { "enabled", "format", "start", "placement", "convention" };
    internal const float MinScale = 0.4f, MaxScale = 1.6f;

    internal static bool IsStyle(string s) => Styles.Any(x => x.Name.Equals(s, StringComparison.OrdinalIgnoreCase));
}

/// <summary>What the author asked for ("generatedLivery"); null means: decide for me.</summary>
internal sealed class LiverySpec
{
    public string Style, Treatment, Orientation, Facing, Sides, NumberFormat, LeaderStyle, Convention, CrestColours;
    public string[] EmblemPlacement, NumberPlacement, Trim;
    public Color? Primary, Secondary, Accent, Accent2, Underside;
    public Color[] Camouflage;
    public CrestDesign Crest;
    public float? Scale, Variation;
    public bool? Numbers, Callsigns, Serials, Personal;
    public int? NumberStart, Seed;
    public Dictionary<string, int> Seeds = new(); // by LiveryOptions.Parts
    public Dictionary<string, string> FacingOf = new(StringComparer.OrdinalIgnoreCase); // which way each picture looks, by file name

    internal LiverySpec Copy() { var c = (LiverySpec)MemberwiseClone(); c.Seeds = new Dictionary<string, int>(Seeds); c.FacingOf = new Dictionary<string, string>(FacingOf, StringComparer.OrdinalIgnoreCase); return c; }

    /// <summary>Rolls one part of the design afresh: what was said of it is dropped, everything else stays.</summary>
    internal void Reroll(string part, int seed)
    {
        Seeds[part] = seed;
        switch (part)
        {
            case "palette": Primary = Secondary = Accent = Accent2 = Underside = null; Camouflage = null; break;
            case "pattern": Style = null; break;
            case "trim": Trim = null; LeaderStyle = null; break;
            case "crest": Crest = null; break;
            case "crestColours": CrestColours = null; break;
            case "numbers": Numbers = Serials = Personal = null; NumberFormat = Convention = null; NumberStart = null; break;
        }
    }

    /// <summary>As it is written in a file; only what is said.</summary>
    internal JObject ToJson()
    {
        static string Hex(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);
        var o = new JObject { ["version"] = LiveryRandom.Version };
        void Put(JObject into, string key, JToken v) { if (v != null && v is not JValue { Value: null }) into[key] = v; }
        void Block(string key, JObject b) { if (b.Count > 0) o[key] = b; }
        JToken List(string[] a) => a == null ? null : a.Length == 1 ? a[0] : new JArray(a.Cast<object>().ToArray());
        Put(o, "style", Style);
        var pal = new JObject();
        Put(pal, "primary", Primary is { } p ? Hex(p) : null); Put(pal, "secondary", Secondary is { } se ? Hex(se) : null); Put(pal, "accent", Accent is { } ac ? Hex(ac) : null);
        Put(pal, "accent2", Accent2 is { } a2 ? Hex(a2) : null); Put(pal, "underside", Underside is { } u ? Hex(u) : null);
        if (Camouflage != null) pal["camouflage"] = new JArray(Camouflage.Select(Hex).Cast<object>().ToArray());
        Block("palette", pal);
        if (Trim != null) o["trim"] = new JArray(Trim.Cast<object>().ToArray());
        var em = new JObject();
        Put(em, "placement", List(EmblemPlacement)); Put(em, "treatment", Treatment); Put(em, "orientation", Orientation); 
        if (FacingOf.Count == 0) Put(em, "facing", Facing);
        else { var each = new JObject(FacingOf.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new JProperty(x.Key, x.Value))); Put(each, "other", Facing); em["facing"] = each; }
        Put(em, "sides", Sides);
        if (Scale is { } sc) em["scale"] = Math.Round(sc, 3);
        Put(em, "design", Crest?.ToString()); Put(em, "colours", CrestColours);
        Block("emblem", em);
        var nu = new JObject();
        if (Numbers is { } on) nu["enabled"] = on;
        Put(nu, "placement", List(NumberPlacement)); Put(nu, "format", NumberFormat); Put(nu, "convention", Convention);
        if (NumberStart is { } ns) nu["start"] = ns;
        Block("numbers", nu);
        if (Callsigns is { } cs) o["callsigns"] = cs;
        if (Serials is { } sr) o["serials"] = sr;
        if (Personal is { } pm) o["personalMarks"] = pm;
        if (LeaderStyle != null) o["leaderMarkings"] = new JObject { ["style"] = LeaderStyle };
        if (Variation is { } va) o["individualVariation"] = Math.Round(va, 3);
        if (Seed is { } sd) o["seed"] = sd;
        if (Seeds.Count > 0) o["seeds"] = new JObject(Seeds.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new JProperty(x.Key, x.Value)));
        return o;
    }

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
            s.Accent2 = Colour(pal["accent2"], "palette.accent2"); s.Underside = Colour(pal["underside"], "palette.underside");
            if (pal["camouflage"] is JArray { Count: >= 2 and <= 3 } tones) { var got = tones.Select(t => Colour(t, "palette.camouflage")).ToArray(); if (got.All(c => c != null)) s.Camouflage = got.Select(c => c.Value).ToArray(); }
            else if (pal["camouflage"] is { Type: not JTokenType.Null }) Bad("\"palette.camouflage\" must be a list of two or three colours.");
        }
        if (Block("emblem", LiveryOptions.EmblemKeys) is { } em)
        {
            s.EmblemPlacement = Choices(em["placement"], "emblem.placement", LiveryOptions.Placements);
            s.Treatment = Choice(em["treatment"], "emblem.treatment", LiveryOptions.Treatments);
            s.Orientation = Choice(em["orientation"], "emblem.orientation", LiveryOptions.Orientations);
            if (em["facing"] is JObject each)
            {
                // One answer per picture, for a squadron with several emblems; "other" is for the rest.
                foreach (var p in each.Properties())
                    if (Choice(p.Value, "emblem.facing." + p.Name, LiveryOptions.Facings) is not { } way) continue;
                    else if (p.Name.Equals("other", StringComparison.OrdinalIgnoreCase)) s.Facing = way;
                    else s.FacingOf[p.Name.Trim()] = way;
            }
            else s.Facing = Choice(em["facing"], "emblem.facing", LiveryOptions.Facings);
            s.Sides = Choice(em["sides"], "emblem.sides", LiveryOptions.Sides);
            s.Scale = Number(em["scale"], "emblem.scale", LiveryOptions.MinScale, LiveryOptions.MaxScale);
            if (em["design"] is { Type: not JTokenType.Null } de && (s.Crest = CrestDesign.Parse(de.ToString(), out string wrong)) == null) Bad($"\"emblem.design\": {wrong}");
            s.CrestColours = Choice(em["colours"], "emblem.colours", CrestDesign.Schemes);
        }
        if (Block("numbers", LiveryOptions.NumberKeys) is { } nu)
        {
            s.Numbers = Flag(nu["enabled"], "numbers.enabled");
            s.NumberPlacement = Choices(nu["placement"], "numbers.placement", LiveryOptions.Placements);
            s.Convention = Choice(nu["convention"], "numbers.convention", LiveryOptions.Conventions);
            if (Number(nu["start"], "numbers.start", 0, 999) is { } start) s.NumberStart = Mathf.RoundToInt(start);
            if (nu["format"] is { Type: not JTokenType.Null } f)
            {
                string t = f.ToString();
                if (t.Length is 0 or > 6 || !t.Contains('0')) Bad($"\"numbers.format\": \"{t}\" must be up to six characters with a 0 for each digit, such as \"00\" or \"A-0\".");
                else s.NumberFormat = t;
            }
        }
        s.Callsigns = Flag(o["callsigns"], "callsigns"); s.Serials = Flag(o["serials"], "serials"); s.Personal = Flag(o["personalMarks"], "personalMarks");
        if (o["trim"] is JArray { Count: 0 }) s.Trim = Array.Empty<string>();
        else if (o["trim"]?.ToString() == "none") s.Trim = Array.Empty<string>();
        else s.Trim = Choices(o["trim"], "trim", LiveryOptions.Trims);
        if (Block("seeds", LiveryOptions.Parts) is { } seeds)
            foreach (var part in LiveryOptions.Parts) if (seeds[part] is { Type: JTokenType.Integer } v) s.Seeds[part] = (int)Math.Max(0, Math.Min(int.MaxValue, (long)v)); else if (seeds[part] is { Type: not JTokenType.Null }) Bad($"\"seeds.{part}\" must be a whole number.");
        if (Block("leaderMarkings", new[] { "style" }) is { } le) s.LeaderStyle = Choice(le["style"], "leaderMarkings.style", LiveryOptions.LeaderStyles);
        s.Variation = Number(o["individualVariation"], "individualVariation", 0f, 1f);
        if (Number(o["seed"], "seed", 0, int.MaxValue) is { } seed) s.Seed = o["seed"].Type == JTokenType.Integer ? (int)Math.Max(0L, Math.Min(int.MaxValue, (long)o["seed"])) : (int)seed;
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
    public string Picture;                 // the file of the emblem worn, if it is one
    public bool Drawn;                     // the crest was put together by the mod
    public Dictionary<string, string> FacingOf;
    public string Treatment, Orientation, Facing, Sides, NumberFormat, LeaderStyle, Convention, CrestColours;
    public CrestDesign Crest;  // a composed crest, if that is what the squadron has
    public float Scale, Variation;
    public bool Numbers, Callsigns, Serials, Personal;
    public int NumberStart;
    public bool OwnNumbers; // the author set where the numbers start
    public string Print;    // everything above in one string: the key of what is made from it
    private int _numberSeed;
    private bool _numbersRolled;

    /// <summary>
    /// Settles a look. What the spec says holds; every part it leaves open is rolled from that part's own seed, so that
    /// changing one never moves another. written: a squadron with a roster of its own, whose numbers follow the roster and
    /// which gets no serials or personal marks it did not ask for.
    /// </summary>
    internal static LiveryRecipe For(string squadron, Color colour, string legacyStyle, LiverySpec spec, int? seed = null, bool written = false)
    {
        colour = (Color)(Color32)colour; // as it travels to other players
        spec ??= new LiverySpec();
        var r = new LiveryRecipe { Squadron = squadron ?? "", Seed = seed ?? spec.Seed ?? Emblem.Seed("livery|" + squadron) };
        int Of(string part) => spec.Seeds.TryGetValue(part, out int own) ? own : r.Seed;
        // A pattern rolled again is no longer the style the file names.
        string style = spec.Style ?? (LiveryOptions.IsStyle(legacyStyle) && !spec.Seeds.ContainsKey("pattern") ? legacyStyle.ToLowerInvariant() : null);
        r.Style = LiveryStyle.Pick(Of("pattern"), Of("palette"), Of("trim"), spec.Accent ?? Shift(colour, spec, Of("palette")), style);
        r.Style.Recolour(spec);
        if (spec.Trim != null) r.Style.Trim = spec.Trim;
        r.EmblemPlacement = spec.EmblemPlacement ?? new[] { "auto" };
        r.NumberPlacement = spec.NumberPlacement ?? new[] { "auto" };
        r.Treatment = spec.Treatment ?? "auto";
        r.Orientation = spec.Orientation ?? "auto";
        r.Facing = spec.Facing ?? "right";
        r.FacingOf = spec.FacingOf;
        r.Sides = spec.Sides ?? "both";
        r.Scale = spec.Scale ?? r.Style.CrestScale;
        r.Crest = spec.Crest;
        r.CrestColours = spec.CrestColours;
        var roll = new LiveryRandom(r._numberSeed = Of("numbers"), "numbers");
        float how = roll.Next(), look = roll.Next(), bare = roll.Next(), serial = roll.Next(), own1 = roll.Next();
        int letter = roll.Next(26), flight = 1 + roll.Next(8);
        r._numbersRolled = spec.Seeds.ContainsKey("numbers");
        bool free = !written || r._numbersRolled;
        r.Numbers = spec.Numbers ?? !(free && bare < (r.Style.Tonal ? 0.1f : 0.03f));
        r.Callsigns = spec.Callsigns ?? false;
        r.Serials = spec.Serials ?? (free && serial < (r.Style.Bold ? 0.1f : 0.45f));
        r.Personal = spec.Personal ?? (free && own1 < (r.Style.Name is "field-modified" or "aggressor" or "boss" or "one-wing" ? 0.6f : r.Style.Tonal ? 0f : 0.2f));
        r.NumberFormat = spec.NumberFormat ?? (!free || look < 0.68f ? "00" : look < 0.86f ? "000" : (char)('A' + letter) + "-00");
        r.Convention = spec.Convention ?? (!free || spec.NumberStart != null ? "auto" : how < 0.4f ? "scattered" : how < 0.72f ? "sequence" : "flights");
        r.OwnNumbers = spec.NumberStart != null;
        r.NumberStart = spec.NumberStart ?? (r.Convention == "flights" ? flight * 10 + 1 : 1);
        r.LeaderStyle = spec.LeaderStyle is null or "auto" ? r.Style.Leader : spec.LeaderStyle;
        r.Variation = spec.Variation ?? 0.15f;
        r.Print = LiveryRandom.Version + "|" + r.Squadron + "|" + r.Seed + "|" + r.ToSpec().ToJson().ToString(Newtonsoft.Json.Formatting.None);
        return r;
    }

    /// <summary>Settles a composed crest the same way Emblem.Generate does, so that it can be written down.</summary>
    internal LiveryRecipe WithCrest(LiverySpec spec)
    {
        int Of(string part) => spec != null && spec.Seeds.TryGetValue(part, out int own) ? own : Emblem.Seed(Squadron);
        Crest ??= CrestDesign.Of(Of("crest"));
        CrestColours ??= CrestDesign.SchemeOf(Of("crestColours"));
        Drawn = true;
        return this;
    }

    /// <summary>Says which picture is worn: each may look another way.</summary>
    internal LiveryRecipe Wearing(string picture) { Picture = picture; return this; }

    /// <summary>
    /// Whether the crest is turned round, left to right, on this side. The artwork of a composed crest is known to look
    /// right and has no lettering, so "auto" turns it to the nose; a picture stays as it is unless its author says so.
    /// </summary>
    internal bool Turned(bool left)
    {
        string how = Orientation == "auto" ? Drawn ? "forward" : "identical" : Orientation;
        string looks = Drawn ? "right" : Picture != null && FacingOf.TryGetValue(Picture, out var own) ? own : Facing;
        return how == "mirrored" ? !left : how == "forward" && left == (looks == "right"); // seen from outside, the nose is on the left on the left side
    }

    /// <summary>The squadron's colour, unless the player rolled the colours again: then one from the new seed.</summary>
    private static Color Shift(Color colour, LiverySpec spec, int seed)
    {
        if (!spec.Seeds.ContainsKey("palette")) return colour;
        var rnd = new LiveryRandom(seed, "colour");
        return (Color)(Color32)Color.HSVToRGB(rnd.Next(), 0.45f + 0.4f * rnd.Next(), 0.7f + 0.3f * rnd.Next());
    }

    /// <summary>
    /// The whole look written out, nothing left to chance: what a saved look and a remembered rival keep. Later versions of
    /// the mod may roll differently, but this stays what it is.
    /// </summary>
    internal LiverySpec ToSpec()
    {
        var s = new LiverySpec
        {
            Style = Style.Name, Primary = Style.Base, Accent = Style.Accent, Accent2 = Style.Accent2, Underside = Style.Belly, Camouflage = Style.Tones(), Trim = Style.Trim, LeaderStyle = LeaderStyle,
            EmblemPlacement = EmblemPlacement, Treatment = Treatment, Orientation = Orientation, Facing = Facing, FacingOf = new Dictionary<string, string>(FacingOf, StringComparer.OrdinalIgnoreCase), Sides = Sides, Scale = Scale, Crest = Crest, CrestColours = CrestColours,
            Numbers = Numbers, NumberPlacement = NumberPlacement, NumberFormat = NumberFormat, Convention = Convention, NumberStart = OwnNumbers || Convention == "flights" ? NumberStart : null,
            Callsigns = Callsigns, Serials = Serials, Personal = Personal, Variation = Variation,
        };
        s.Seed = Seed; s.Seeds["pattern"] = Style.Seed;
        if (_numbersRolled) s.Seeds["numbers"] = _numberSeed;
        return s;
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
    /// Aircraft numbers. First those already known (a pilot's "number" in the file, or what a returning pilot wore);
    /// then from the author's start if there is one; else from the callsign ("Saber 12" is 12); else, for a squadron with a
    /// written roster, the place in it; else as the squadron counts: in sequence, in flights (21, 22, 31, 32), or
    /// scattered numbers of the pilots' own. roster: the squadron's written callsigns, or null.
    /// </summary>
    internal Dictionary<string, int> NumberAll(IReadOnlyList<string> flying, IReadOnlyList<string> roster, IReadOnlyDictionary<string, int> known = null)
    {
        var got = new Dictionary<string, int>();
        var used = new HashSet<int>();
        // The whole roster first, so that who happens to fly today changes nobody's number.
        var order = (roster ?? Array.Empty<string>()).Concat(flying.Select(f => f ?? "")).Distinct().ToList();
        if (known != null) foreach (var who in order) if (known.TryGetValue(who, out int n) && used.Add(n)) got[who] = n;
        int size = roster?.Distinct().Count() ?? 0, next = 0;
        for (int i = 0; i < order.Count; i++)
        {
            string who = order[i];
            if (got.ContainsKey(who)) continue;
            int at = i < size ? i : -1;
            int Flight(int k) => NumberStart + k / 2 * 10 + k % 2;
            int n = OwnNumbers ? (Convention == "flights" ? Flight(i) : NumberStart + i)
                : NumberIn(who) is { } said ? (Convention == "flights" && said is > 0 and <= 16 ? Flight(said - 1) : said) // "Granite 3" is the 31 of its squadron
                : Convention == "flights" ? Flight(next)
                : Convention == "sequence" || Convention == "auto" && at >= 0 ? NumberStart + (at >= 0 ? at : next)
                : 10 + Emblem.Seed(Squadron + "|" + who + (_numbersRolled ? "|" + _numberSeed : "")) % 90;
            next++;
            while (!used.Add(n))
                if (Convention == "flights" && !OwnNumbers && NumberIn(who) == null) n = Flight(next++);
                else n = n >= 999 ? 1 : n + 1;
            got[who] = n;
        }
        return got;
    }

    /// <summary>A serial for the aircraft: two letters of the squadron's and three figures of its own.</summary>
    internal string Serial(string callsign)
    {
        int s = Emblem.Seed("serial|" + Squadron), own = Emblem.Seed(Squadron + "|serial|" + callsign);
        return $"{(char)('A' + s % 26)}{(char)('A' + s / 26 % 26)}-{100 + own % 900}";
    }

    internal string Write(int number)
    {
        int zeros = NumberFormat.Count(c => c == '0'), first = NumberFormat.IndexOf('0');
        string digits = number.ToString(new string('0', zeros), CultureInfo.InvariantCulture);
        return LiveryGlyphs.Clean(NumberFormat.Substring(0, first) + digits + NumberFormat.Substring(first).Replace("0", ""));
    }
}
