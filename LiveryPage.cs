using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// The Liveries page of the Aces menu: any aircraft in any squadron's generated paint, one plane or the whole flight; every
/// part of the look can be locked or rolled again; and marks can be moved. Works on a copy in an empty room; no aircraft
/// in the game is touched. Two things can be saved, each by its own button: a mark's place (for the aircraft type, in
/// every squadron) and a look (for one squadron, on every aircraft).
/// </summary>
internal static class LiveryPage
{
    private static readonly LiveryBench Bench = new();
    private static List<AircraftDefinition> _jets;
    private static int _jet, _squad = -1, _seed = 1, _pilot, _emblemOf = -1;
    private static string _message = "", _chosen, _primary = "", _secondary = "", _accent = "", _diceText = "";
    private static LiveryBench.Look _look = LiveryBench.Look.Painted;
    private static LiverySubject _who;
    private static RenderTexture _rt, _grid;
    private static bool _busy, _dirty, _again, _loadedJet, _fresh, _flight;
    private static float _yaw = -50f, _pitch = 22f, _size = 1f, _step = 0.1f;
    private static Vector3 _look0;
    private static float _lastDrawn;
    private static Coroutine _keeper;

    // What is being tried and not saved. Kept while the page looks at something else, and when it is closed and opened.
    private static readonly Dictionary<string, LiverySpec> Trials = new();                    // squadron -> look
    private static readonly Dictionary<(string jet, string id), LiveryFrame> Moves = new();   // aircraft and mark -> place
    private static readonly HashSet<string> Locks = new();
    private static int _dice = Environment.TickCount & 0xfffff;

    // ---- whose livery --------------------------------------------------------------------------------------------

    private static List<Rivals.Rival> Met => Rivals.All.Where(r => r.Name != null && Squadrons.Handmade.All(d => d.Squadron != r.Name)).ToList();

    /// <summary>The squadron looked at, in its own look or in the one being tried.</summary>
    private static LiverySubject Subject(bool own = false)
    {
        var met = Met;
        int n = Squadrons.Handmade.Count;
        if (_squad >= n + met.Count) _squad = -1;
        var who = _squad < 0 ? LiverySubject.Of(_seed) : _squad < n ? LiverySubject.Of(Squadrons.Handmade[_squad]) : LiverySubject.Of(met[_squad - n]);
        if (!own && Trials.TryGetValue(who.Name, out var trial)) who.Wear(trial);
        return who;
    }

    /// <summary>Where the look on the screen comes from, in words.</summary>
    private static string Standing()
    {
        if (_who == null) return "";
        if (Trials.ContainsKey(_who.Name)) return "<color=#ffb060>Being tried, not saved</color>";
        if (LiveryLooks.Saved(_who.Name) != null) return "<color=#90e090>The look you saved</color>";
        if (_squad < 0) return "Made up from its number";
        if (_squad >= Squadrons.Handmade.Count) return Rivals.LookOf(_who.Name) != null ? "What they wore when you met" : "From its name";
        var def = Squadrons.Handmade[_squad];
        return def.GeneratedLivery != null || def.LiveryStyle != null ? "From its squadron file" : "From its name";
    }

    // ---- undo --------------------------------------------------------------------------------------------------------

    private sealed class Step { public string What, Who; public LiverySpec Trial; public Dictionary<(string, string), LiveryFrame> Moves; public string File, Was; }
    private static readonly List<Step> Undos = new();

    /// <summary>Remembers how things are, before they change. file: one that is about to be written or removed.</summary>
    private static void Remember(string what, string file = null)
    {
        string who = _who?.Name ?? "";
        Undos.Add(new Step { What = what, Who = who, Trial = Trials.TryGetValue(who, out var t) ? t.Copy() : null, Moves = new(Moves), File = file, Was = file != null && File.Exists(file) ? File.ReadAllText(file) : null });
        if (Undos.Count > 60) Undos.RemoveAt(0);
    }

    private static void Undo()
    {
        if (Undos.Count == 0) return;
        var u = Undos[Undos.Count - 1];
        Undos.RemoveAt(Undos.Count - 1);
        if (u.Trial != null) Trials[u.Who] = u.Trial; else Trials.Remove(u.Who);
        Moves.Clear();
        foreach (var m in u.Moves) Moves[m.Key] = m.Value;
        _message = "Undone: " + u.What + ".";
        if (u.File != null)
            try
            {
                if (u.Was != null) File.WriteAllText(u.File, u.Was); else if (File.Exists(u.File)) File.Delete(u.File);
                LiveryLooks.Reload(); LiveryProfiles.Reload();
            }
            catch (Exception ex) { _message = "Could not undo: " + ex.Message; }
        Again();
    }

    // ---- the look ----------------------------------------------------------------------------------------------------

    /// <summary>The look on the screen with nothing left open, ready for one thing to be changed.</summary>
    private static LiverySpec Whole() => Subject().Recipe().ToSpec();

    private static void Try(string what, LiverySpec spec) { Remember(what); Trials[_who.Name] = spec; _emblemOf = -1; Again(); }

    private static void Roll(IEnumerable<string> parts, int seed, string what)
    {
        var spec = Whole();
        var who = Subject();
        foreach (var part in parts)
        {
            if (part.StartsWith("crest") && (who.OwnEmblem || part == "crestColours" && !who.Composed && spec.Crest == null)) continue;
            spec.Reroll(part, seed);
            if (part == "crest") spec.Crest = CrestDesign.Of(seed); // also for a squadron with a crest of the older kind
        }
        _diceText = seed.ToString();
        Try(what, spec);
    }

    private static int Dice() => _dice = (_dice * 7919 + 104729) & 0x7ffffff;

    /// <summary>Another style: the parts that are not locked go with it, from the same dice.</summary>
    private static void Restyle(int step)
    {
        var spec = Whole();
        int at = Array.FindIndex(LiveryOptions.Styles, x => x.Name == spec.Style), seed = spec.Seeds.TryGetValue("pattern", out int p) ? p : 1;
        foreach (var part in new[] { "palette", "trim" }) if (!Locks.Contains(part)) { spec.Reroll(part, seed); spec.Seeds.Remove(part); spec.Seed = seed; }
        spec.Style = LiveryOptions.Styles[Wrap(at + step, LiveryOptions.Styles.Length)].Name;
        Try("another style", spec);
    }

    private static readonly (string part, string name, string what)[] Rows =
    {
        ("palette", "Colours", "The paint's colours. The trim follows, since it wears them."),
        ("pattern", "Pattern", "The style: camouflage and large shapes."),
        ("trim", "Bands and trim", "Painted fins, rudder, bands, tips, and what sets the leader apart."),
        ("crest", "Crest", "The figure, its field, frame and small device."),
        ("crestColours", "Crest's colours", "Which part of the crest has which colour."),
        ("numbers", "Numbers", "How they are written and counted, serials and personal marks."),
    };

    private static string Tells(string part, LiveryRecipe r)
    {
        static string Hex(Color c) => $"<color=#{ColorUtility.ToHtmlStringRGB(c)}>\u25A0</color>";
        switch (part)
        {
            case "palette": return Hex(r.Style.Base) + Hex(r.Style.Belly) + Hex(r.Style.Accent) + Hex(r.Style.Accent2) + (r.Style.Camo != LiveryStyle.Pattern.None ? " " + string.Join("", r.Style.CamoColours.Select(Hex)) : "");
            case "pattern": return r.Style.Name;
            case "trim": return (r.Style.Trim.Length > 0 ? string.Join(", ", r.Style.Trim) : "none") + "; leader: " + (Bench.Design?.LeaderMark ?? r.LeaderStyle);
            case "crest": return _who.OwnEmblem ? "their own picture" : r.Crest?.ToString() ?? "older kind: " + _who.Shape;
            case "crestColours": return r.Crest != null ? r.CrestColours : "-";
            default: return (r.Numbers ? r.Convention + ", " + r.Write(r.NumberStart) : "none") + (r.Serials ? ", serials" : "") + (r.Personal ? ", personal marks" : "");
        }
    }

    private static void Look(GUIStyle heading, GUIStyle rich, GUIStyle small)
    {
        GUILayout.Label("The look", heading);
        GUILayout.Label(Standing(), rich);
        if (Bench.Design == null || _who == null) return;
        var r = Bench.Design.Recipe;
        foreach (var (part, name, what) in Rows)
        {
            bool fixedPart = part.StartsWith("crest") && _who.OwnEmblem;
            GUILayout.BeginHorizontal();
            bool was = Locks.Contains(part);
            if (GUILayout.Toggle(was, new GUIContent(was ? "Locked" : "Lock", "Locked parts stay as they are when the rest is rolled."), GUI.skin.button, GUILayout.Width(58f)) != was) { if (was) Locks.Remove(part); else Locks.Add(part); }
            GUI.enabled = !fixedPart && !was;
            if (GUILayout.Button(new GUIContent("Roll", "Only this part changes."), GUILayout.Width(44f))) Roll(new[] { part }, Dice(), "rolled " + name.ToLowerInvariant());
            GUI.enabled = true;
            GUILayout.Label(new GUIContent($"<b>{name}</b>  {Tells(part, r)}", what), rich);
            GUILayout.EndHorizontal();
        }
        GUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("Roll all unlocked", "Every part that is not locked."))) Roll(LiveryOptions.Parts.Where(p => !Locks.Contains(p)), Dice(), "rolled everything unlocked");
        GUILayout.Label(new GUIContent("Dice", "The number behind the last roll. The same number with the same locks gives the same look."), GUILayout.Width(34f));
        _diceText = GUILayout.TextField(_diceText, 9, GUILayout.Width(80f));
        if (GUILayout.Button(new GUIContent("Play", "Rolls everything unlocked with this number."), GUILayout.Width(44f)) && int.TryParse(_diceText, out int seed) && seed >= 0) Roll(LiveryOptions.Parts.Where(p => !Locks.Contains(p)), seed, "played dice " + seed);
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        Arrows("Style", r.Style.Name, 98f, rich, Restyle);
        Arrows("Leader", r.LeaderStyle, 76f, rich, d => { var s = Whole(); s.LeaderStyle = LiveryOptions.LeaderStyles[1 + Wrap(Array.IndexOf(LiveryOptions.LeaderStyles, r.LeaderStyle) - 1 + d, LiveryOptions.LeaderStyles.Length - 1)]; Try("another leader's mark", s); });
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        Arrows("Crest", Turnings[Turning(r)], 262f, rich, d => Turn(Wrap(Turning(r) + d, Turnings.Length)));
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        GUILayout.Label(new GUIContent("Colours", "As #RRGGBB; an empty box changes nothing."), GUILayout.Width(52f));
        _primary = Hex("main", _primary); _secondary = Hex("second", _secondary); _accent = Hex("accent", _accent);
        if (GUILayout.Button("Try", GUILayout.Width(40f)))
        {
            var s = Whole();
            if (ColorUtility.TryParseHtmlString(_primary, out var p)) { s.Primary = p; if (s.Camouflage != null) { s.Camouflage = (Color[])s.Camouflage.Clone(); s.Camouflage[0] = p; } }
            if (ColorUtility.TryParseHtmlString(_secondary, out var q)) { if (r.Style.Camo != LiveryStyle.Pattern.None) { s.Camouflage = (Color[])s.Camouflage.Clone(); s.Camouflage[1] = q; } else s.Underside = q; }
            if (ColorUtility.TryParseHtmlString(_accent, out var t)) s.Accent = t;
            Try("tried colours", s);
        }
        GUILayout.EndHorizontal();
        foreach (var note in Bench.Design.Notes) GUILayout.Label("<color=#ffb060>" + note + "</color>", rich);
        if (_squad >= 0 && _squad < Squadrons.Handmade.Count && Squadrons.Handmade[_squad].Livery != null)
            GUILayout.Label("<color=#ffb060>This squadron's file chooses a livery. That one is flown, and generated paint only where it does not fit the aircraft.</color>", rich);
        GUILayout.BeginHorizontal();
        bool trying = Trials.ContainsKey(_who.Name);
        GUI.enabled = trying && _squad >= 0;
        if (GUILayout.Button(new GUIContent("Save this look for " + _who.Name, _squad < 0 ? "A made-up squadron has nobody to save it for. Copy it into a squadron file instead." : "The squadron flies like this from now on, on every aircraft. Its file and the places of marks are not changed.")))
        {
            Remember("saved the look of " + _who.Name, LiveryLooks.FileOf(_who.Name));
            _message = LiveryLooks.Save(_who.Name, Whole());
            if (!_message.StartsWith("Could")) Trials.Remove(_who.Name);
            Again();
        }
        GUI.enabled = true;
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        GUI.enabled = trying;
        if (GUILayout.Button(new GUIContent("Drop the trial", "Back to the look it has."))) { Remember("dropped a trial"); Trials.Remove(_who.Name); Again(); }
        GUI.enabled = LiveryLooks.Saved(_who.Name) != null;
        if (GUILayout.Button(new GUIContent("Forget saved look", "Removes what you saved for this squadron; its file, or its name, decides again."))) { Remember("forgot the look of " + _who.Name, LiveryLooks.FileOf(_who.Name)); _message = LiveryLooks.Forget(_who.Name); Again(); }
        GUI.enabled = true;
        if (GUILayout.Button(new GUIContent("Copy", "The whole look as text for \"generatedLivery\" in a squadron file."))) { GUIUtility.systemCopyBuffer = "\"generatedLivery\": " + Whole().ToJson(); _message = "Copied. Paste it into a squadron file."; }
        GUI.enabled = Undos.Count > 0;
        if (GUILayout.Button(new GUIContent("Undo", Undos.Count > 0 ? "Takes back: " + Undos[Undos.Count - 1].What : ""))) Undo();
        GUI.enabled = true;
        GUILayout.EndHorizontal();
    }

    // ---- the page ----------------------------------------------------------------------------------------------------

    internal static void DrawPage(GUIStyle heading, GUIStyle rich, GUIStyle small, float width)
    {
        _lastDrawn = Time.unscaledTime;
        _jets ??= Encyclopedia.i != null ? Encyclopedia.i.aircraft.Where(d => d != null && d.unitPrefab != null && !string.IsNullOrEmpty(d.unitName)).OrderBy(d => d.unitName).ToList() : null;
        if (_jets == null || _jets.Count == 0) { GUILayout.Label("The game has not loaded its aircraft yet.", rich); _jets = null; return; }
        if (_keeper == null) { _keeper = Plugin.Instance.StartCoroutine(Keep()); _again = true; }

        int n = Squadrons.Handmade.Count;
        GUILayout.Label("Generated liveries on any aircraft you have, as a model in an empty room. Nothing in the game changes until you save. Point at a button to see what it does." +
            (Plugin.GeneratedLiveries.Value ? "" : " <color=#ffb060>Generated liveries are switched off in Settings.</color>"), rich);
        GUILayout.BeginHorizontal();
        Pick("Aircraft", _jets[_jet].unitName, 200f, heading, d => { _jet = Wrap(_jet + d, _jets.Count); _loadedJet = false; _chosen = null; Again(); });
        var met = Met;
        Pick("Squadron", _squad < 0 ? "Made up, no. " + _seed : _squad < n ? Squadrons.Handmade[_squad].Squadron : _squad - n < met.Count ? met[_squad - n].Name : "", 230f, heading, d => { _squad = Wrap(_squad + 1 + d, n + met.Count + 1) - 1; _pilot = 0; _emblemOf = -1; Again(); });
        if (_squad < 0) { if (GUILayout.Button("Next", GUILayout.Width(50f))) { _seed++; _pilot = 0; Again(); } if (GUILayout.Button("Previous", GUILayout.Width(70f)) && _seed > 1) { _seed--; _pilot = 0; Again(); } }
        else if (_squad >= n) GUILayout.Label("a squadron you have met", small);
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        if (_who?.Pilots.Count > 0) Pick("Pilot", $"{_who.Pilots[Mathf.Min(_pilot, _who.Pilots.Count - 1)].Callsign}", 110f, rich, d => { _pilot = Wrap(_pilot + d, _who.Pilots.Count); _dirty = true; });
        Pick("Emblem", _emblemOf < 0 ? "Their own" : Squadrons.Handmade[_emblemOf].Squadron + " (picture only)", 150f, rich, d => { _emblemOf = Wrap(_emblemOf + 1 + d, n + 1) - 1; Again(); });
        if (GUILayout.Toggle(_flight, new GUIContent("Whole flight", "Everybody side by side, seen from the same place."), GUI.skin.button, GUILayout.Width(100f)) != _flight) { _flight = !_flight; _dirty = true; }
        GUILayout.Space(12f);
        foreach (LiveryBench.Look l in new[] { LiveryBench.Look.Painted, LiveryBench.Look.Original, LiveryBench.Look.Surfaces })
            if (GUILayout.Toggle(_look == l, new GUIContent(l.ToString(), l == LiveryBench.Look.Surfaces ? "What the mod takes each part for: fins orange, wings blue, body green; red is never marked." : ""), GUI.skin.button, GUILayout.Width(78f)) && _look != l) { _look = l; _dirty = true; }
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();

        // The tools keep their width; the picture takes what is left of the window.
        float side = 400f, wide = Mathf.Clamp(width - side - 62f, 320f, 900f), high = Mathf.Round(wide * 9f / 16f);
        GUILayout.BeginHorizontal();
        GUILayout.BeginVertical(GUILayout.Width(wide + 8f));
        var box = GUILayoutUtility.GetRect(wide, high, GUILayout.Width(wide), GUILayout.Height(high));
        if ((_flight ? _grid : _rt) is { } shown && shown != null) GUI.DrawTexture(box, shown, ScaleMode.ScaleToFit, false);
        if (_flight && _who != null && !_busy)
        {
            var (cols, rows) = Cells(_who.Pilots.Count);
            for (int i = 0; i < _who.Pilots.Count && i < cols * rows; i++)
            {
                var p = _who.Pilots[i];
                GUI.Label(new Rect(box.x + box.width * (i % cols) / cols + 6f, box.y + box.height * (i / cols) / rows + 2f, 260f, 22f), $"{(p.Lead ? "<color=#ffd060>Leader</color> " : "")}{p.Callsign}{(Bench.Design?.Recipe.Numbers == true ? "  " + Bench.Design.Recipe.Write(p.Number) : "")}", rich);
            }
        }
        if (_busy) GUI.Label(new Rect(box.x + 12f, box.y + 8f, 400f, 30f), "Painting...", heading);
        Drag(box);
        GUILayout.BeginHorizontal();
        foreach (var (name, yaw, pitch) in new[] { ("Left", -90f, 4f), ("Right", 90f, 4f), ("Front", -25f, 12f), ("Behind", -155f, 18f), ("Above", -90f, 89f), ("Below", -90f, -80f) })
            if (GUILayout.Button(name)) { _yaw = yaw; _pitch = pitch; _size = 1f; _look0 = Vector3.zero; _dirty = true; }
        if (GUILayout.Button(new GUIContent("Mark", "Straight at the chosen mark.")) && Chosen() is { } c)
        {
            _yaw = Mathf.Atan2(c.Frame.Normal.x, c.Frame.Normal.z) * Mathf.Rad2Deg; _pitch = Mathf.Asin(Mathf.Clamp(c.Frame.Normal.y, -1f, 1f)) * Mathf.Rad2Deg;
            _look0 = c.Frame.At - Bench.Airframe.Surface.Bounds.center; _size = c.Frame.Height * 3f / Whole0(); _dirty = true;
        }
        GUILayout.EndHorizontal();
        GUILayout.Label("Drag to turn, roll the wheel to come closer.", small);
        if (!string.IsNullOrEmpty(_message)) GUILayout.Label(_message, rich);
        Marks(heading, rich, small);
        GUILayout.EndVertical();
        GUILayout.BeginVertical(GUILayout.Width(side));
        Look(heading, rich, small);
        GUILayout.EndVertical();
        GUILayout.EndHorizontal();

        GUILayout.Label("Why the marks are where they are", heading);
        foreach (var line in Bench.Report()) GUILayout.Label(line, small);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("Read aircraft again", "Forgets what is stored about this aircraft's shape."))) { _loadedJet = false; _fresh = true; Again(); }
        if (GUILayout.Button(new GUIContent("Reload files", "Reads squadron files, saved looks and places again. What is being tried stays."))) { Squadrons.Reload(); LiveryProfiles.Reload(); LiveryLooks.Reload(); _squad = Mathf.Min(_squad, Squadrons.Handmade.Count - 1); _emblemOf = -1; Again(); }
        if (GUILayout.Button(new GUIContent("Forget all shapes", "Every aircraft is read again when next needed."))) { _message = LiveryForge.ClearCache(); _loadedJet = false; Again(); }
        if (GUILayout.Button(new GUIContent("Save pictures", "Original, surfaces, marks and finished paint, the texture layout and this report, to BepInEx/cache/NOAcesHigh/livery-pictures."))) _message = Export();
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
    }

    private static (int cols, int rows) Cells(int n) => n <= 1 ? (1, 1) : n <= 2 ? (2, 1) : n <= 4 ? (2, 2) : n <= 6 ? (3, 2) : n <= 9 ? (3, 3) : (4, 4);

    private static void Arrows(string what, string value, float width, GUIStyle style, Action<int> step)
    {
        GUILayout.Label(what, GUILayout.Width(44f));
        if (GUILayout.Button("\u25C4", GUILayout.Width(26f))) step(-1);
        GUILayout.Label(value, style, GUILayout.Width(width));
        if (GUILayout.Button("\u25BA", GUILayout.Width(26f))) step(1);
    }

    // How the emblem lies on the two sides. "Toward the nose" has to know which way the picture looks.
    private static readonly string[] Turnings = { "auto", "the same on both sides (lettering)", "mirrored on the right", "toward the nose (drawn looking right)", "toward the nose (drawn looking left)" };

    private static int Turning(LiveryRecipe r) => r.Orientation switch
    {
        "identical" => 1, "mirrored" => 2,
        "forward" => r.Drawn || r.Turned(true) ? 3 : 4,
        _ => 0,
    };

    private static void Turn(int to)
    {
        var s = Whole();
        if (Bench.Design.Recipe.Drawn && to == 4) to = Turning(Bench.Design.Recipe) == 3 ? 0 : 3; // the mod knows its own artwork
        s.Orientation = to switch { 1 => "identical", 2 => "mirrored", 3 or 4 => "forward", _ => "auto" };
        if (to >= 3)
        {
            string way = to == 3 ? "right" : "left";
            if (_who.Picture != null && s.FacingOf.Count > 0) s.FacingOf[_who.Picture] = way; else s.Facing = way;
        }
        Try("turned the crest", s);
    }

    private static int Wrap(int i, int n) => n <= 0 ? 0 : (i % n + n) % n;
    private static void Again() => _again = true;
    private static string Hex(string name, string v) { GUILayout.Label(name, GUILayout.Width(44f)); return GUILayout.TextField(v ?? "", 7, GUILayout.Width(64f)); }

    private static void Pick(string what, string value, float width, GUIStyle style, Action<int> step)
    {
        GUILayout.Label(what, GUILayout.Width(62f));
        if (GUILayout.Button("\u25C4", GUILayout.Width(30f))) step(-1);
        GUILayout.Label(value, style, GUILayout.Width(width));
        if (GUILayout.Button("\u25BA", GUILayout.Width(30f))) step(1);
        GUILayout.Space(10f);
    }

    private static Vector3 From => Quaternion.Euler(-_pitch, _yaw, 0f) * Vector3.forward;
    /// <summary>The picture's height in metres that has the whole aircraft in it from where the camera is.</summary>
    private static float Whole0() => LiveryStudio.Fit(Bench.Airframe.Surface.Bounds, From, Vector3.up, 16f / 9f);

    private static LiverySpot Chosen() => Bench.Design?.AllSpots().FirstOrDefault(s => s.spot.Id == _chosen).spot;

    private static void Drag(Rect box)
    {
        var e = Event.current;
        if (!box.Contains(e.mousePosition)) return;
        if (e.type == EventType.MouseDrag) { _yaw += e.delta.x * 0.4f; _pitch = Mathf.Clamp(_pitch + e.delta.y * 0.4f, -89f, 89f); _dirty = true; e.Use(); }
        else if (e.type == EventType.ScrollWheel) { _size = Mathf.Clamp(_size * (1f + e.delta.y * 0.05f), 0.04f, 2f); _dirty = true; e.Use(); }
    }

    // ---- the chosen mark ---------------------------------------------------------------------------------------

    private static void Marks(GUIStyle heading, GUIStyle rich, GUIStyle small)
    {
        GUILayout.Label("Marks", heading);
        if (Bench.Design == null) { GUILayout.Label("None yet.", small); return; }
        int at = 0;
        GUILayout.BeginHorizontal();
        foreach (var (mark, s) in Bench.Design.AllSpots().ToList())
        {
            if (at++ % 4 == 0 && at > 1) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); }
            if (GUILayout.Toggle(_chosen == s.Id, new GUIContent($"{s.Id} ({mark}){(Moves.ContainsKey((AirframeChecklist.Key(Bench.Def), s.Id)) ? " *" : "")}", s.Source), GUI.skin.button) != (_chosen == s.Id)) { _chosen = _chosen == s.Id ? null : s.Id; _dirty = true; }
        }
        GUILayout.EndHorizontal();
        foreach (var src in LiveryProfiles.For(AirframeChecklist.Key(Bench.Def)).Where(p => p.Kind == "your own"))
            foreach (var off in src.Profile.Spots.Where(x => !x.Enabled))
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(off.Id + ": switched off", small);
                if (GUILayout.Button("Back on", GUILayout.Width(80f))) { Remember("switched on " + off.Id, src.File); _message = LiveryProfiles.ClearSpot(AirframeChecklist.Key(Bench.Def), off.Id); Again(); }
                GUILayout.EndHorizontal();
            }
        if (Chosen() is not { } c) { GUILayout.Label("Pick one to see why it is there, or to move it.", small); return; }
        string key = AirframeChecklist.Key(Bench.Def), other = c.Id.EndsWith("-left") ? c.Id.Replace("-left", "-right") : c.Id.Replace("-right", "-left"), jet = Bench.Def.unitName;
        var f = c.Frame;
        bool moved = Moves.ContainsKey((key, c.Id));
        string why = Bench.Design.Report.Where(v => v.Id == c.Id && v.Placed).Select(v => v.Why).LastOrDefault();
        GUILayout.Label($"{c.Id}: {(moved ? "<color=#ffb060>moved, not saved</color>" : c.Source)}{(why != null ? "; " + why : "")}. {f.Width:0.00} x {f.Height:0.00} m, depth {f.Depth:0.00} m.", rich);
        bool changed = false;
        void B(string text, Action act) { if (GUILayout.Button(text)) { act(); changed = true; } }
        GUILayout.BeginHorizontal();
        foreach (float st in new[] { 0.02f, 0.1f, 0.5f }) if (GUILayout.Toggle(Mathf.Approximately(_step, st), $"{st * 100f:0} cm", GUI.skin.button)) _step = st;
        GUILayout.Space(8f);
        B("Left", () => f.At -= f.Right * _step); B("Right", () => f.At += f.Right * _step); B("Up", () => f.At += f.Up * _step); B("Down", () => f.At -= f.Up * _step);
        float turn = _step < 0.05f ? 1f : _step < 0.3f ? 5f : 45f, grow = _step < 0.05f ? 1.02f : _step < 0.3f ? 1.1f : 1.4f;
        B("Turn \u21BA", () => f.Up = Quaternion.AngleAxis(turn, f.Normal) * f.Up); B("Turn \u21BB", () => f.Up = Quaternion.AngleAxis(-turn, f.Normal) * f.Up);
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        B("Smaller", () => { f.Width /= grow; f.Height /= grow; }); B("Bigger", () => { f.Width = Mathf.Min(f.Width * grow, 15f); f.Height = Mathf.Min(f.Height * grow, 15f); });
        B("Less depth", () => f.Depth = Mathf.Max(0.02f, f.Depth * 0.8f)); B("More depth", () => f.Depth = Mathf.Min(5f, f.Depth * 1.25f));
        void Move(string id, LiveryFrame to, string said, string failed)
        {
            Remember("moved " + id);
            if (Bench.Design.Move(id, to)) { Moves[(key, id)] = Bench.Design.AllSpots().First(x => x.spot.Id == id).spot.Frame; _message = said; }
            else { Undos.RemoveAt(Undos.Count - 1); _message = failed; }
            _dirty = true;
        }
        if (changed) Move(c.Id, f, "Moved, not saved.", "There is no skin there.");
        if (GUILayout.Button(new GUIContent("Copy to other side", "The other side's mark goes to the mirror image of this place. Lettering stays readable.")))
        {
            Vector3 Flip(Vector3 v) => new(-v.x, v.y, v.z);
            Move(other, LiveryFrame.Make(Flip(f.At), Flip(f.Normal), Flip(f.Up), f.Width, f.Height, f.Depth, f.MaxAngle), "Mirrored, not saved.", $"{other} has no mark, or no skin at the mirror image.");
        }
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        string file = LiveryProfiles.FileFor(key);
        if (GUILayout.Button(new GUIContent("Save this place", $"This mark goes here on every squadron's {jet}. The paint is not saved with it.")))
        {
            Remember("saved the place of " + c.Id, file);
            // The place is saved with the room it offers a mark; a squadron's own scale is applied to that again.
            float k = Mathf.Min(1f, Bench.Design.EmblemSpots.Contains(c) ? Bench.Design.Recipe.Scale : 1f);
            var room = f; room.Width /= k; room.Height /= k;
            _message = LiveryProfiles.SaveSpot(Bench.Def, Bench.Airframe.Surface, c.Id, room, c.Rend);
            if (_message.StartsWith("Saved")) { c.Source = "your own profile"; Moves.Remove((key, c.Id)); }
        }
        if (GUILayout.Button(new GUIContent("Clear", $"Forgets the place you saved for this mark on the {jet}, for every squadron; the mod finds one again."))) { Remember("cleared " + c.Id, file); Moves.Remove((key, c.Id)); _message = LiveryProfiles.ClearSpot(key, c.Id); Again(); }
        if (GUILayout.Button(new GUIContent("Never here", $"No mark at this place on any squadron's {jet}. It can be switched back on here."))) { Remember("switched off " + c.Id, file); Moves.Remove((key, c.Id)); _message = LiveryProfiles.SaveSpot(Bench.Def, Bench.Airframe.Surface, c.Id, null, 0); _chosen = null; Again(); }
        GUILayout.EndHorizontal();
    }

    // ---- keeping the picture up to date ------------------------------------------------------------------------

    private static IEnumerator Keep()
    {
        while (Time.unscaledTime - _lastDrawn < 1.5f)
        {
            if (_again) { _again = false; _busy = true; yield return Make(); _busy = false; _dirty = true; }
            if (_dirty && Bench.Studio != null) { _dirty = false; Render(); }
            yield return null;
        }
        // The page is closed: nothing of it stays in memory.
        Bench.Dispose();
        foreach (var t in new[] { _rt, _grid }) if (t != null) { t.Release(); UnityEngine.Object.Destroy(t); }
        _rt = _grid = null;
        _loadedJet = false; _keeper = null;
    }

    private static IEnumerator Make()
    {
        if (!_loadedJet)
        {
            _loadedJet = true;
            yield return Bench.Load(_jets[_jet], _fresh);
            _fresh = false; _look0 = Vector3.zero; _size = 1f;
        }
        if (Bench.Studio == null) yield break;
        _who = Subject();
        var recipe = _who.Recipe();
        if (_emblemOf >= 0 && _emblemOf < Squadrons.Handmade.Count) _who.Emblem = LiverySubject.Of(Squadrons.Handmade[_emblemOf]).Emblem;
        _pilot = Mathf.Clamp(_pilot, 0, _who.Pilots.Count - 1);
        yield return Bench.Build(_who, recipe);
        if (Bench.Design == null) yield break;
        string key = AirframeChecklist.Key(Bench.Def);
        foreach (var m in Moves.Where(x => x.Key.jet == key).ToList()) if (!Bench.Design.Move(m.Key.id, m.Value) && Bench.Design.AllSpots().Any(x => x.spot.Id == m.Key.id)) Moves.Remove(m.Key);
    }

    private static RenderTexture Canvas(int samples) => new(1500, 844, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = samples, hideFlags = HideFlags.DontSave };

    private static void Render()
    {
        if (_who == null || _who.Pilots.Count == 0) return;
        Vector3 centre = Bench.Airframe.Surface.Bounds.center + _look0;
        if (_flight)
        {
            if (_grid == null) _grid = Canvas(1);
            var was = RenderTexture.active;
            RenderTexture.active = _grid; GL.Clear(true, true, new Color(0.1f, 0.12f, 0.15f)); RenderTexture.active = was;
            var (cols, rows) = Cells(_who.Pilots.Count);
            int w = 1500 / cols - 4, h = 844 / rows - 4;
            float size = LiveryStudio.Fit(Bench.Airframe.Surface.Bounds, From, Vector3.up, w / (float)h) * _size;
            for (int i = 0; i < _who.Pilots.Count && i < cols * rows; i++)
            {
                Bench.Show(_look, _who.Pilots[i]);
                var rough = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 4);
                var flat = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Bench.Studio.Shoot(rough, From, centre, size, Vector3.up);
                Graphics.Blit(rough, flat);
                Graphics.CopyTexture(flat, 0, 0, 0, 0, w, h, _grid, 0, 0, i % cols * (w + 4) + 2, (rows - 1 - i / cols) * (h + 4) + 2);
                RenderTexture.ReleaseTemporary(rough); RenderTexture.ReleaseTemporary(flat);
            }
            return;
        }
        if (_rt == null) _rt = Canvas(4);
        Bench.Show(_look, _who.Pilots[_pilot], _chosen, _chosen != null && _look == LiveryBench.Look.Painted);
        Bench.Studio.Shoot(_rt, From, centre, Whole0() * _size, Vector3.up);
    }

    private static string Export()
    {
        if (Bench.Studio == null || Bench.Design == null) return "Nothing to save yet.";
        try
        {
            string dir = Path.Combine(BepInEx.Paths.CachePath, "NOAcesHigh", "livery-pictures");
            Directory.CreateDirectory(dir);
            string name = string.Concat($"{AirframeChecklist.Key(Bench.Def)}-{_who.Name}".Split(Path.GetInvalidFileNameChars()));
            var b = Bench.Airframe.Surface.Bounds;
            var sheet = new LiveryStudio.Sheet(800, 450, 2);
            foreach (var look in new[] { LiveryBench.Look.Original, LiveryBench.Look.Surfaces, LiveryBench.Look.Painted })
            {
                Bench.Show(look, _who.Pilots[_pilot]);
                foreach (int side in new[] { -1, 1 }) { var from = new Vector3(side * 0.9f, 0.4f, 0.45f); sheet.Add(Bench.Studio, from, b.center, LiveryStudio.Fit(b, from, Vector3.up, 16f / 9f)); }
            }
            var uv = LiveryBench.Conflicts(Bench.Airframe.Surface, 512, out float lr, out float tb);
            var tex = LiveryImage.Upload(new List<Color32[]> { uv.Px }, 512, 512, "layout");
            sheet.Add(tex); sheet.Add(Bench.MarkSheet);
            UnityEngine.Object.Destroy(tex);
            sheet.Save(Path.Combine(dir, name + ".jpg"));
            File.WriteAllLines(Path.Combine(dir, name + ".txt"), Bench.Report().Append($"Texture shared by left and right: {lr:P0}; by top and bottom: {tb:P0}."));
            // A folder that is never tidied should not grow for ever.
            foreach (var old in new DirectoryInfo(dir).GetFiles().OrderByDescending(x => x.LastWriteTimeUtc).Skip(100)) old.Delete();
            _dirty = true;
            return "Saved " + name + " to " + dir;
        }
        catch (Exception ex) { return "Could not save: " + ex.Message; }
    }

    // ---- for the menu test ---------------------------------------------------------------------------------------

    internal static bool Ready => !_busy && !_again && !_dirty && Bench.Design != null;

    /// <summary>For the menu test: shows a squadron on an aircraft, the first mark chosen.</summary>
    internal static void Demo(string jet, string squadron, bool flight = false, string mark = "fin-left")
    {
        _jets ??= Encyclopedia.i.aircraft.Where(d => d != null && d.unitPrefab != null && !string.IsNullOrEmpty(d.unitName)).OrderBy(d => d.unitName).ToList();
        _jet = Mathf.Max(0, _jets.FindIndex(d => d.unitName.Contains(jet)));
        _squad = Squadrons.Handmade.FindIndex(d => (d.Squadron ?? "").Contains(squadron));
        _loadedJet = false; _chosen = mark; _flight = flight; _again = true;
    }

    /// <summary>
    /// For the menu test: goes through what the buttons do and checks each promise. The page must be open. Leaves nothing.
    /// </summary>
    internal static IEnumerator Exercise(Action<string> log)
    {
        void Say(bool ok, string what) => log($"page: {(ok ? "ok    " : "WRONG ")}{what}");
        IEnumerator Done() { yield return null; for (float t = 0f; t < 30f && !Ready; t += Time.unscaledDeltaTime) yield return null; }
        Newtonsoft.Json.Linq.JObject Now() => Bench.Design.Recipe.ToSpec().ToJson();
        List<string> Differ(Newtonsoft.Json.Linq.JObject x, Newtonsoft.Json.Linq.JObject y) => x.Properties().Select(p => p.Name).Union(y.Properties().Select(p => p.Name)).Where(k => !Newtonsoft.Json.Linq.JToken.DeepEquals(x[k], y[k])).ToList();
        yield return Done();
        string who = _who.Name, key = AirframeChecklist.Key(Bench.Def), look = LiveryLooks.FileOf(who), places = LiveryProfiles.FileFor(key);
        if (File.Exists(look) || File.Exists(places)) { log("page: there are saved files already; stopping"); yield break; }
        var start = Now();
        (float, float, float) Camera() => (_yaw, _pitch, _size);
        _yaw = -70f; _pitch = 12f; _size = 0.8f;
        var cam = Camera();
        Locks.Add("trim"); Locks.Add("numbers");
        Roll(LiveryOptions.Parts.Where(p => !Locks.Contains(p)), 4711, "test"); yield return Done();
        var rolled = Now();
        Say(rolled["style"]?.ToString() != null && Differ(start, rolled).All(k => k is "palette" or "style" or "seeds" or "emblem"), "trim and numbers locked, the rest rolled: changed " + string.Join(", ", Differ(start, rolled)));
        Say(Camera().Equals(cam), "the camera stayed where it was");
        Roll(new[] { "palette" }, 99, "test"); yield return Done();
        Say(Differ(rolled, Now()).All(k => k is "palette" or "seeds"), "only the colours rolled: changed " + string.Join(", ", Differ(rolled, Now())));
        Undo(); yield return Done();
        Say(Differ(rolled, Now()).Count == 0, "undone: as before");
        // Look at something else and come back.
        int jet = _jet, squad = _squad;
        _squad = -1; Again(); yield return Done();
        _squad = squad; Again(); yield return Done();
        Say(Differ(rolled, Now()).Count == 0 && Trials.ContainsKey(who), "another squadron looked at and back: the trial is still there");
        var spot = Bench.Design.EmblemSpots.FirstOrDefault();
        if (spot != null)
        {
            var f = spot.Frame; f.At -= f.Up * 0.12f; string id = spot.Id;
            Remember("test"); Say(Bench.Design.Move(id, f), "a crest can be moved"); Moves[(key, id)] = Bench.Design.AllSpots().First(x => x.spot.Id == id).spot.Frame;
            var at = Moves[(key, id)].At;
            _jet = Wrap(_jet + 1, _jets.Count); _loadedJet = false; Again(); yield return Done();
            _jet = jet; _loadedJet = false; Again(); yield return Done();
            Say((Bench.Design.AllSpots().First(x => x.spot.Id == id).spot.Frame.At - at).magnitude < 0.02f, "another aircraft looked at and back: the move is still there");
            Remember("test save", places);
            LiveryProfiles.SaveSpot(Bench.Def, Bench.Airframe.Surface, id, Moves[(key, id)], spot.Rend); Moves.Remove((key, id));
            Say(File.Exists(places) && !File.Exists(look), "the place saved: nothing of the look went with it");
            Undo(); yield return Done();
            Say(!File.Exists(places) && Moves.ContainsKey((key, id)), "saving undone: the file is gone, the move is there again, not saved");
            Undo(); yield return Done();
            Say(Moves.Count == 0, "the move undone");
        }
        Remember("test look", look);
        LiveryLooks.Save(who, Whole()); Trials.Remove(who); LiveryLooks.Reload(); Again(); yield return Done();
        Say(Differ(rolled, Now()).Count == 0 && !Trials.ContainsKey(who), "the look saved and read from its file: the same as on the screen" + string.Join("", Differ(rolled, Now()).Select(k => $" [{k}: {rolled[k]} / {Now()[k]}]")).Replace("\r\n", ""));
        var emblem = Emblem.Generate(who, _who.Colour, _who.Shape);
        Say(_who.OwnEmblem || emblem == _who.Emblem, "the cards and the rest of the menu show the same crest");
        Undo(); yield return Done();
        Say(!File.Exists(look) && Trials.ContainsKey(who), "saving undone: the file is gone, the trial is back");
        Trials.Clear(); Moves.Clear(); Undos.Clear(); Locks.Clear(); Again(); yield return Done();
        Say(Differ(start, Now()).Count == 0, "all dropped: as at the start");
    }

    /// <summary>For the menu test: what the page has in memory.</summary>
    internal static string Holdings() =>
        $"{Resources.FindObjectsOfTypeAll<Texture2D>().Count(t => t.name.StartsWith("bench "))} textures, {Resources.FindObjectsOfTypeAll<Mesh>().Count(m => m.name.StartsWith("studio "))} meshes, {Resources.FindObjectsOfTypeAll<GameObject>().Count(g => g.name.StartsWith("NOAH studio") || g.name.StartsWith("NOAH livery studio"))} studio objects, page {(_rt != null || _grid != null ? "open" : "closed")}, {GC.GetTotalMemory(true) / 1048576} MB managed";
}
