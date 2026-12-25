using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// The Liveries page of the Aces menu: any aircraft in any squadron's generated paint, why each mark is where it is, and
/// tools to move one and save it for good. Works on a copy in an empty room; no aircraft in the game is touched.
/// </summary>
internal static class LiveryPage
{
    private static readonly LiveryBench Bench = new();
    private static List<AircraftDefinition> _jets;
    private static int _jet, _squad = -1, _seed = 1, _style, _pilot, _emblemOf = -1;
    private static string _message = "", _chosen, _primary = "", _secondary = "", _accent = "";
    private static LiveryBench.Look _look = LiveryBench.Look.Painted;
    private static LiverySubject _who;
    private static RenderTexture _rt;
    private static bool _busy, _dirty, _again, _loadedJet, _fresh, _moved;
    private static float _yaw = -50f, _pitch = 22f, _size = 1f, _step = 0.1f;
    private static Vector3 _look0;
    private static float _lastDrawn;
    private static Coroutine _keeper;

    internal static void DrawPage(GUIStyle heading, GUIStyle rich, GUIStyle small)
    {
        _lastDrawn = Time.unscaledTime;
        _jets ??= Encyclopedia.i != null ? Encyclopedia.i.aircraft.Where(d => d != null && d.unitPrefab != null && !string.IsNullOrEmpty(d.unitName)).OrderBy(d => d.unitName).ToList() : null;
        if (_jets == null || _jets.Count == 0) { GUILayout.Label("The game has not loaded its aircraft yet.", rich); _jets = null; return; }
        if (_keeper == null) { _keeper = Plugin.Instance.StartCoroutine(Keep()); _again = true; }

        GUILayout.Label("How generated liveries look, on any aircraft you have. This is a model in an empty room: nothing in the game changes until you save a mark's place.", rich);
        GUILayout.BeginHorizontal();
        Pick("Aircraft", _jets[_jet].unitName, 230f, heading, d => { _jet = Wrap(_jet + d, _jets.Count); _loadedJet = false; _chosen = null; Again(); });
        Pick("Squadron", _squad < 0 ? "Made up, no. " + _seed : Squadrons.Handmade[_squad].Squadron, 250f, heading, d => { _squad = Wrap(_squad + 1 + d, Squadrons.Handmade.Count + 1) - 1; _pilot = 0; _emblemOf = -1; Again(); });
        if (_squad < 0) { if (GUILayout.Button("Next", GUILayout.Width(60f))) { _seed++; _pilot = 0; Again(); } if (GUILayout.Button("Previous", GUILayout.Width(80f)) && _seed > 1) { _seed--; _pilot = 0; Again(); } }
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        Pick("Style", _style == 0 ? "As the squadron has it" : LiveryOptions.Styles[_style - 1].Name, 200f, rich, d => { _style = Wrap(_style + d, LiveryOptions.Styles.Length + 1); Again(); });
        if (_who?.Pilots.Count > 0) Pick("Pilot", $"{_who.Pilots[Mathf.Min(_pilot, _who.Pilots.Count - 1)].Callsign}", 130f, rich, d => { _pilot = Wrap(_pilot + d, _who.Pilots.Count); _dirty = true; });
        Pick("Emblem", _emblemOf < 0 ? "Their own" : Squadrons.Handmade[_emblemOf].Squadron, 170f, rich, d => { _emblemOf = Wrap(_emblemOf + 1 + d, Squadrons.Handmade.Count + 1) - 1; Again(); });
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        GUILayout.Label("Colours to try (#RRGGBB)", rich, GUILayout.Width(190f));
        _primary = Hex("main", _primary); _secondary = Hex("second", _secondary); _accent = Hex("accent", _accent);
        if (GUILayout.Button("Try", GUILayout.Width(50f))) Again();
        GUILayout.Space(16f);
        foreach (LiveryBench.Look l in new[] { LiveryBench.Look.Painted, LiveryBench.Look.Original, LiveryBench.Look.Surfaces })
            if (GUILayout.Toggle(_look == l, new GUIContent(l.ToString(), l == LiveryBench.Look.Surfaces ? "What the mod takes each part for: fins orange, wings blue, body green; red is never marked." : ""), GUI.skin.button, GUILayout.Width(90f)) && _look != l) { _look = l; _dirty = true; }
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.BeginVertical(GUILayout.Width(760f));
        var box = GUILayoutUtility.GetRect(750f, 422f, GUILayout.Width(750f), GUILayout.Height(422f));
        if (_rt != null) GUI.DrawTexture(box, _rt, ScaleMode.ScaleToFit, false);
        if (_busy) GUI.Label(new Rect(box.x + 12f, box.y + 8f, 400f, 30f), "Painting...", heading);
        Drag(box);
        GUILayout.BeginHorizontal();
        foreach (var (name, yaw, pitch) in new[] { ("Left", -90f, 4f), ("Right", 90f, 4f), ("Front", -25f, 12f), ("Behind", -155f, 18f), ("Above", -90f, 89f), ("Below", -90f, -80f) })
            if (GUILayout.Button(name)) { _yaw = yaw; _pitch = pitch; _size = 1f; _look0 = Vector3.zero; _dirty = true; }
        if (GUILayout.Button(new GUIContent("Mark", "Straight at the chosen mark.")) && Chosen() is { } c)
        {
            _yaw = Mathf.Atan2(c.Frame.Normal.x, c.Frame.Normal.z) * Mathf.Rad2Deg; _pitch = Mathf.Asin(Mathf.Clamp(c.Frame.Normal.y, -1f, 1f)) * Mathf.Rad2Deg;
            _look0 = c.Frame.At - Bench.Airframe.Surface.Bounds.center; _size = c.Frame.Height * 3f / Span(); _dirty = true;
        }
        GUILayout.EndHorizontal();
        GUILayout.Label("Drag to turn, roll the wheel to come closer.", small);
        GUILayout.EndVertical();
        GUILayout.BeginVertical();
        Marks(heading, rich, small);
        GUILayout.EndVertical();
        GUILayout.EndHorizontal();

        if (!string.IsNullOrEmpty(_message)) GUILayout.Label(_message, rich);
        GUILayout.Label("Why", heading);
        foreach (var line in Bench.Report()) GUILayout.Label(line, small);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("Read aircraft again", "Forgets what is stored about this aircraft's shape."))) { _loadedJet = false; _fresh = true; Again(); }
        if (GUILayout.Button(new GUIContent("Reload files", "Reads squadron files and profiles again."))) { Squadrons.Reload(); LiveryProfiles.Reload(); _squad = Mathf.Min(_squad, Squadrons.Handmade.Count - 1); _emblemOf = -1; Again(); }
        if (GUILayout.Button(new GUIContent("Forget all shapes", "Every aircraft is read again when next needed."))) { _message = LiveryForge.ClearCache(); _loadedJet = false; Again(); }
        if (GUILayout.Button(new GUIContent("Save pictures", "Original, surfaces, marks and finished paint, the texture layout and this report, to BepInEx/cache/NOAcesHigh/livery-pictures."))) _message = Export();
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
    }

    private static int Wrap(int i, int n) => n <= 0 ? 0 : (i % n + n) % n;
    private static void Again() => _again = true;
    private static string Hex(string name, string v) { GUILayout.Label(name, GUILayout.Width(48f)); return GUILayout.TextField(v ?? "", 7, GUILayout.Width(76f)); }

    private static void Pick(string what, string value, float width, GUIStyle style, Action<int> step)
    {
        GUILayout.Label(what, GUILayout.Width(62f));
        if (GUILayout.Button("\u25C4", GUILayout.Width(30f))) step(-1);
        GUILayout.Label(value, style, GUILayout.Width(width));
        if (GUILayout.Button("\u25BA", GUILayout.Width(30f))) step(1);
        GUILayout.Space(10f);
    }

    private static float Span() { var b = Bench.Airframe.Surface.Bounds.size; return Mathf.Max(b.z, b.x) * 0.62f; }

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
        foreach (var (mark, s) in Bench.Design.AllSpots().ToList())
            if (GUILayout.Toggle(_chosen == s.Id, new GUIContent($"{s.Id}  ({mark})", s.Source), GUI.skin.button) && _chosen != s.Id) { _chosen = s.Id; _dirty = true; }
        foreach (var src in LiveryProfiles.For(AirframeChecklist.Key(Bench.Def)).Where(p => p.Kind == "your own"))
            foreach (var off in src.Profile.Spots.Where(x => !x.Enabled))
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(off.Id + ": switched off", small);
                if (GUILayout.Button("Back on", GUILayout.Width(80f))) { _message = LiveryProfiles.ClearSpot(AirframeChecklist.Key(Bench.Def), off.Id); Again(); }
                GUILayout.EndHorizontal();
            }
        if (Chosen() is not { } c) { GUILayout.Label("Pick one to move it.", small); return; }
        var f = c.Frame;
        GUILayout.Label($"From: {c.Source}", small);
        GUILayout.BeginHorizontal();
        GUILayout.Label("Step", GUILayout.Width(44f));
        foreach (float st in new[] { 0.02f, 0.1f, 0.5f }) if (GUILayout.Toggle(Mathf.Approximately(_step, st), $"{st * 100f:0} cm", GUI.skin.button)) _step = st;
        GUILayout.EndHorizontal();
        bool changed = false;
        void Row(params (string text, Action act)[] buttons)
        {
            GUILayout.BeginHorizontal();
            foreach (var (text, act) in buttons) if (GUILayout.Button(text)) { act(); changed = true; }
            GUILayout.EndHorizontal();
        }
        Row(("Left", () => f.At -= f.Right * _step), ("Right", () => f.At += f.Right * _step), ("Up", () => f.At += f.Up * _step), ("Down", () => f.At -= f.Up * _step));
        float turn = _step < 0.05f ? 1f : _step < 0.3f ? 5f : 45f;
        Row(("Turn left", () => f.Up = Quaternion.AngleAxis(turn, f.Normal) * f.Up), ("Turn right", () => f.Up = Quaternion.AngleAxis(-turn, f.Normal) * f.Up));
        float grow = _step < 0.05f ? 1.02f : _step < 0.3f ? 1.1f : 1.4f;
        Row(("Smaller", () => { f.Width /= grow; f.Height /= grow; }), ("Bigger", () => { f.Width = Mathf.Min(f.Width * grow, 15f); f.Height = Mathf.Min(f.Height * grow, 15f); }));
        Row(("Less depth", () => f.Depth = Mathf.Max(0.02f, f.Depth * 0.8f)), ("More depth", () => f.Depth = Mathf.Min(5f, f.Depth * 1.25f)));
        GUILayout.Label($"{f.Width:0.00} x {f.Height:0.00} m, depth {f.Depth:0.00} m", small);
        if (changed)
        {
            if (Bench.Design.Move(c.Id, f)) { _message = "Moved, not saved."; _moved = true; }
            else _message = "There is no skin there.";
            _dirty = true;
        }
        string key = AirframeChecklist.Key(Bench.Def), other = c.Id.EndsWith("-left") ? c.Id.Replace("-left", "-right") : c.Id.Replace("-right", "-left");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("Copy to other side", "The other side's mark goes to the mirror image of this place.")))
        {
            Vector3 Flip(Vector3 v) => new(-v.x, v.y, v.z);
            var m = LiveryFrame.Make(Flip(f.At), Flip(f.Normal), Flip(f.Up), f.Width, f.Height, f.Depth, f.MaxAngle);
            _message = Bench.Design.Move(other, m) ? "Mirrored, not saved." : $"{other} has no mark, or no skin at the mirror image.";
            _moved = true; _dirty = true;
        }
        if (GUILayout.Button(new GUIContent("Undo", "Everything as saved."))) { _moved = false; _message = ""; Again(); }
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("Save", "This mark goes here on every squadron's aircraft of this type.")))
        {
            // The place is saved with the room it offers a mark; a squadron's own scale is applied to that again.
            float k = Mathf.Min(1f, c.Id == Bench.Design.EmblemSpots.FirstOrDefault(s => s.Id == c.Id)?.Id ? Bench.Design.Recipe.Scale : 1f);
            var room = f; room.Width /= k; room.Height /= k;
            _message = LiveryProfiles.SaveSpot(Bench.Def, Bench.Airframe.Surface, c.Id, room, c.Rend);
            c.Source = "your own profile"; _moved = false;
        }
        if (GUILayout.Button(new GUIContent("Clear", "Forgets what you saved for this mark; the mod finds a place again."))) { _message = LiveryProfiles.ClearSpot(key, c.Id); Again(); }
        if (GUILayout.Button(new GUIContent("Never here", "No mark at this place on this aircraft. Others stay."))) { _message = LiveryProfiles.SaveSpot(Bench.Def, Bench.Airframe.Surface, c.Id, null, 0); _chosen = null; Again(); }
        GUILayout.EndHorizontal();
        if (_moved) GUILayout.Label("Unsaved changes.", small);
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
        if (_rt != null) { _rt.Release(); UnityEngine.Object.Destroy(_rt); _rt = null; }
        _loadedJet = false; _keeper = null; _moved = false;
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
        _who = _squad < 0 ? LiverySubject.Of(_seed) : LiverySubject.Of(Squadrons.Handmade[_squad]);
        if (_emblemOf >= 0) _who.Emblem = LiverySubject.Of(Squadrons.Handmade[_emblemOf]).Emblem;
        _pilot = Mathf.Min(_pilot, _who.Pilots.Count - 1);
        LiverySpec spec = _who.Spec;
        if (_style > 0 || _primary != "" || _secondary != "" || _accent != "")
        {
            spec = spec?.Copy() ?? new LiverySpec();
            if (_style > 0) spec.Style = LiveryOptions.Styles[_style - 1].Name;
            if (ColorUtility.TryParseHtmlString(_primary, out var p)) spec.Primary = p;
            if (ColorUtility.TryParseHtmlString(_secondary, out var s)) spec.Secondary = s;
            if (ColorUtility.TryParseHtmlString(_accent, out var a)) spec.Accent = a;
        }
        yield return Bench.Build(_who, LiveryRecipe.For(_who.Name, _who.Colour, _who.LegacyStyle, spec));
        _moved = false;
    }

    private static void Render()
    {
        if (_rt == null) _rt = new RenderTexture(1500, 844, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4, hideFlags = HideFlags.DontSave };
        Bench.Show(_look, _who != null && _who.Pilots.Count > 0 ? _who.Pilots[_pilot] : default, _chosen, _chosen != null && _look == LiveryBench.Look.Painted);
        Vector3 from = Quaternion.Euler(-_pitch, _yaw, 0f) * Vector3.forward;
        Bench.Studio.Shoot(_rt, from, Bench.Airframe.Surface.Bounds.center + _look0, Span() * _size, Vector3.up);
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
                foreach (int side in new[] { -1, 1 }) sheet.Add(Bench.Studio, new Vector3(side * 0.9f, 0.4f, 0.45f), b.center, Span());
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

    /// <summary>For the menu test: shows a squadron on an aircraft, the first mark chosen.</summary>
    internal static void Demo(string jet, string squadron)
    {
        _jets ??= Encyclopedia.i.aircraft.Where(d => d != null && d.unitPrefab != null && !string.IsNullOrEmpty(d.unitName)).OrderBy(d => d.unitName).ToList();
        _jet = Mathf.Max(0, _jets.FindIndex(d => d.unitName.Contains(jet)));
        _squad = Squadrons.Handmade.FindIndex(d => (d.Squadron ?? "").Contains(squadron));
        _loadedJet = false; _chosen = "fin-left"; _again = true;
    }
}
