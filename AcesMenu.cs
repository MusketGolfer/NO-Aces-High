using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace NOAcesHigh;

/// <summary>
/// The Aces menu: an ACES button on the main menu (a copy of the game's own Missions button) opening a panel with
/// - Squadrons: the installed handmade squadrons and which are in the random rotation,
/// - Rivals: squadrons that got away from you and may come back (Rivals),
/// - Record: your record, kill markings and medals (Stats),
/// - Settings: the difficulty presets and the settings a player is likely to want; the full list (and the testing
///   tools) stays in the F1 settings window.
/// The panel can also be opened from the F1 overview.
/// </summary>
internal static class AcesMenu
{
    internal enum Tab { Squadrons, Rivals, Record, Radio, Liveries, Settings }

    private static bool _open;
    private static Tab _tab = Tab.Record;
    private static Vector2 _scroll;
    private static string _message = "";

    /// <summary>The player-facing settings, by key, in the order shown (with a heading before each group).</summary>
    private static readonly (string heading, string[] keys)[] PlayerSettings =
    {
        ("Encounters", new[] { "Enabled", "MaxTier", "MaxEncountersPerMission", "SquadronsAtOnce", "EntryAltitude", "HandmadeSquadronChance", "AttackMissionChance", "FriendlySupportChance", "RivalReturnChance", "MaxAcesPerSquadron" }),
        ("Intro", new[] { "PlayIntro", "CinematicCamera", "SlowMotion" }),
        ("Sound", new[] { "Music", "VoiceLines", "VoiceVolume", "AmbientChatter", "RadioConversations" }),
        ("HUD", new[] { "ThreatBar", "SquadronHealthBars", "SquadronDownCard", "RadioSubtitles" }),
        ("Looks", new[] { "GeneratedLiveries" }),
    };

    internal static void Open(Tab? tab = null)
    {
        _open = true;
        if (tab.HasValue) _tab = tab.Value;
        // Clicks on the panel must not also reach the game's menus underneath: its UI input is off while open.
        var es = UnityEngine.EventSystems.EventSystem.current;
        if (es != null && es.enabled) { _paused = es; es.enabled = false; }
    }

    private static UnityEngine.EventSystems.EventSystem _paused;

    private static void Close()
    {
        _open = false;
        if (_paused != null) _paused.enabled = true;
        _paused = null;
    }

    internal static void Open() => Open(null);

    // ---- the main-menu button -------------------------------------------------------------------------

    internal static void Apply(Harmony harmony)
    {
        Patches.Patch(harmony, "Aces button on the main menu", AccessTools.Method(typeof(MainMenu), "Start"),
            postfix: nameof(MainMenuStartPostfix), owner: typeof(AcesMenu));
        // -noahMenuShots DIR: screenshots of the main menu and each tab of the panel, then quit (testing).
        var args = Environment.GetCommandLineArgs();
        int at = Array.FindIndex(args, x => x.Equals("-noahMenuShots", StringComparison.OrdinalIgnoreCase));
        if (at >= 0 && at + 1 < args.Length) Plugin.Instance.StartCoroutine(MenuShots(args[at + 1]));
    }

    private static System.Collections.IEnumerator Shot(string path)
    {
        yield return new WaitForEndOfFrame();
        var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
        tex.Apply();
        System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.Destroy(tex);
    }

    private static System.Collections.IEnumerator MenuShots(string dir)
    {
        System.IO.Directory.CreateDirectory(dir);
        while (MainMenu.State != MainMenu.LoadingState.Loaded) yield return new WaitForSecondsRealtime(1f);
        yield return new WaitForSecondsRealtime(6f);
        yield return Shot(System.IO.Path.Combine(dir, "0-main-menu.png"));
        yield return new WaitForSecondsRealtime(1f);
        int n = 1;
        foreach (Tab t in Enum.GetValues(typeof(Tab)))
        {
            // -noahMenuTab NAME: only that one.
            int only = Array.IndexOf(Environment.GetCommandLineArgs(), "-noahMenuTab");
            if (only >= 0 && Environment.GetCommandLineArgs()[only + 1] != t.ToString()) continue;
            Open(t);
            if (t == Tab.Radio) { RadioDebug.Demo("Grey Wolves"); yield return new WaitForSecondsRealtime(10f); }
            if (t == Tab.Liveries)
            {
                var said = new List<string>();
                void Note(string x) { said.Add(x); System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, "liveries.txt"), said); }
                System.Collections.IEnumerator Settle() { yield return null; for (float w = 0f; w < 40f && !LiveryPage.Ready; w += Time.unscaledDeltaTime) yield return null; yield return new WaitForSecondsRealtime(0.5f); }
                LiveryPage.Demo("Revoker", "Grey Wolves"); yield return Settle(); yield return Shot(System.IO.Path.Combine(dir, "liveries-one.png"));
                yield return LiveryPage.Exercise(Note);
                foreach (var size in new[] { (1280, 720), (1600, 1000) })
                {
                    Screen.SetResolution(size.Item1, size.Item2, false); yield return new WaitForSecondsRealtime(1f);
                    LiveryPage.Demo("Hammerhead", "Cathedral", true); yield return Settle(); yield return Shot(System.IO.Path.Combine(dir, $"liveries-flight-{size.Item1}.png"));
                }
                Note("before: " + LiveryPage.Holdings());
                for (int k = 0; k < 4; k++) { Close(); yield return new WaitForSecondsRealtime(2.5f); Note($"closed {k + 1}: " + LiveryPage.Holdings()); Open(t); yield return Settle(); }
            }
            yield return new WaitForSecondsRealtime(2f);
            yield return Shot(System.IO.Path.Combine(dir, $"{n++}-{t}.png"));
            yield return new WaitForSecondsRealtime(1f);
        }
        // The pointer over the first and last medals: their conditions should show.
        Open(Tab.Record);
        GetCursorPos(out var before);
        foreach (var id in new[] { Stats.Medals[0].Id, Stats.Medals[4].Id, Stats.Medals[Stats.Medals.Length - 1].Id })
        {
            Stats.TestMedal = id;
            yield return new WaitForSecondsRealtime(1f);
            yield return Shot(System.IO.Path.Combine(dir, $"{n++}-medal-{id}.png"));
        }
        Stats.TestMedal = null;
        SetCursorPos(before.X, before.Y);
        Close();
        System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "ALL-DONE.txt"), "");
        yield return new WaitForSecondsRealtime(1f);
        Application.Quit();
    }

    private static void MainMenuStartPostfix(MainMenu __instance)
    {
        try
        {
            var missions = Traverse.Create(__instance).Field("missionsButton").GetValue<Button>();
            if (missions == null) return;
            var parent = missions.transform.parent;
            if (parent.Find("NOAcesHigh-Aces") != null) return;
            var copy = UnityEngine.Object.Instantiate(missions.gameObject, parent);
            copy.name = "NOAcesHigh-Aces";
            copy.transform.SetSiblingIndex(missions.transform.GetSiblingIndex() + 1);
            var button = copy.GetComponent<Button>();
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(Open);
            foreach (var tmp in copy.GetComponentsInChildren<TMPro.TMP_Text>(true)) tmp.text = "ACES";
            foreach (var text in copy.GetComponentsInChildren<Text>(true)) text.text = "ACES";
            // Anything on the copy that would localise or re-label it back.
            foreach (var c in copy.GetComponentsInChildren<MonoBehaviour>(true))
                if (c.GetType().Name.IndexOf("Locali", StringComparison.OrdinalIgnoreCase) >= 0) UnityEngine.Object.Destroy(c);
            Plugin.Log.LogInfo("Aces menu: button added to the main menu.");
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Aces menu: could not add the main-menu button: " + ex.Message); }
    }

    // ---- the panel ---------------------------------------------------------------------------------------

    private static GUIStyle _panel, _title, _tabOn, _tabOff, _rich, _heading, _small, _tip;
    private static Texture2D _bg, _tabBg, _tabBgOn, _tipEdge;
    private static readonly Color Gold = new(0.95f, 0.76f, 0.31f);

    private static void Styles()
    {
        if (_panel != null) return;
        _bg = Solid(new Color(0.04f, 0.06f, 0.09f, 0.96f));
        _tabBg = Solid(new Color(0.10f, 0.13f, 0.18f, 1f));
        _tabBgOn = Solid(new Color(0.20f, 0.17f, 0.10f, 1f));
        _panel = new GUIStyle(GUI.skin.box) { normal = { background = _bg }, padding = new RectOffset(24, 24, 18, 18) };
        _tipEdge = Solid(new Color(0.95f, 0.76f, 0.31f, 0.7f));
        _tip = new GUIStyle(GUI.skin.label) { fontSize = 14, wordWrap = true, padding = new RectOffset(10, 10, 7, 7), normal = { background = Solid(new Color(0.09f, 0.12f, 0.17f, 1f)), textColor = Color.white } };
        _title = new GUIStyle(GUI.skin.label) { fontSize = 30, fontStyle = FontStyle.Bold, normal = { textColor = Gold } };
        _tabOff = new GUIStyle(GUI.skin.button) { fontSize = 16, fixedHeight = 34, normal = { background = _tabBg, textColor = new Color(0.8f, 0.84f, 0.9f) }, hover = { background = _tabBgOn, textColor = Color.white } };
        _tabOn = new GUIStyle(_tabOff) { normal = { background = _tabBgOn, textColor = Gold }, fontStyle = FontStyle.Bold };
        _rich = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true, fontSize = 14 };
        _heading = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold, normal = { textColor = Gold } };
        _small = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true, normal = { textColor = new Color(0.65f, 0.7f, 0.76f) } };
    }

    private static Texture2D Solid(Color c)
    {
        var t = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
        t.SetPixel(0, 0, c);
        t.Apply();
        return t;
    }

    internal static void OnGUI()
    {
        if (!_open) return;
        if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape) { Close(); Event.current.Use(); return; }
        Styles();
        // Laid out for 1080p and scaled to the screen, so it reads the same at 1440p or 4K.
        float scale = Mathf.Max(1f, Screen.height / 1080f);
        var keepMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        float sw = Screen.width / scale, sh = Screen.height / scale;
        float w = Mathf.Min(1180f, sw - 80f), h = Mathf.Min(760f, sh - 80f);
        var rect = new Rect((sw - w) / 2f, (sh - h) / 2f, w, h);
        GUI.depth = -100;
        GUILayout.BeginArea(rect, _panel);
        GUILayout.BeginHorizontal();
        GUILayout.Label("NO ACES HIGH", _title);
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("Close", GUILayout.Width(90), GUILayout.Height(30))) Close();
        GUILayout.EndHorizontal();
        GUILayout.Space(6);
        GUILayout.BeginHorizontal();
        foreach (Tab t in Enum.GetValues(typeof(Tab)))
            if (GUILayout.Button(t.ToString().ToUpperInvariant(), t == _tab ? _tabOn : _tabOff)) { _tab = t; _scroll = Vector2.zero; _message = ""; }
        GUILayout.EndHorizontal();
        GUILayout.Space(10);
        _scroll = GUILayout.BeginScrollView(_scroll);
        try
        {
            switch (_tab)
            {
                case Tab.Squadrons: DrawSquadrons(); break;
                case Tab.Rivals: DrawRivals(); break;
                case Tab.Record: DrawRecord(); break;
                case Tab.Radio: RadioDebug.DrawPage(_heading, _rich, _small); break;
                case Tab.Liveries: LiveryPage.DrawPage(_heading, _rich, _small, w - 70f); break;
                case Tab.Settings: DrawSettings(); break;
            }
        }
        catch (Exception ex) { GUILayout.Label("Could not draw this page: " + ex.Message, _rich); }
        GUILayout.EndScrollView();
        if (!string.IsNullOrEmpty(_message)) GUILayout.Label(_message, _small);
        GUILayout.Label("Every setting, the testing tools and the fine HUD placement are in the F1 settings window under NO Aces High.", _small);
        GUILayout.EndArea();
        DrawTip(sw, sh);
        GUI.matrix = keepMatrix;
    }

    /// <summary>A box by the pointer with what is under it: a medal's condition, a kill marking's squadron.</summary>
    private static void DrawTip(float sw, float sh)
    {
        if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(GUI.tooltip)) return;
        var content = new GUIContent(GUI.tooltip);
        float w = Mathf.Min(340f, Mathf.Ceil(_tip.CalcSize(content).x) + 2f), h = _tip.CalcHeight(content, w);
        var pointer = Event.current.mousePosition;
        var at = pointer + new Vector2(16f, 20f);
        if (at.x + w > sw - 8f) at.x = sw - 8f - w;
        if (at.y + h > sh - 8f) at.y = pointer.y - h - 8f; // no room below: above the pointer
        var box = new Rect(at.x, at.y, w, h);
        GUI.DrawTexture(new Rect(box.x - 1f, box.y - 1f, box.width + 2f, box.height + 2f), _tipEdge);
        _tip.Draw(box, content, false, false, false, false);
    }

    /// <summary>Test screenshots only: puts the real pointer on a point of the panel's scroll view.</summary>
    internal static void TestPointAt(Vector2 at)
    {
        // GUIToScreenPoint scales the point but not the offset of the areas around it; undo that.
        float scale = Mathf.Max(1f, Screen.height / 1080f);
        var px = (GUIUtility.GUIToScreenPoint(at) - at * scale + at) * scale;
        var p = new NativePoint { X = Mathf.RoundToInt(px.x), Y = Mathf.RoundToInt(px.y) };
        ClientToScreen(GetActiveWindow(), ref p);
        SetCursorPos(p.X, p.Y);
    }

    private struct NativePoint { public int X, Y; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref NativePoint p);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint p);

    private static void DrawSquadrons()
    {
        GUILayout.Label("Handmade squadrons installed, and whether each may turn up in the random rolls. How to make your own: the squadron guide (Squadrons/README.md) in the mod's folder.", _rich);
        GUILayout.Space(6);
        SquadronMenu.Draw(null);
    }

    private static void DrawRivals()
    {
        var rivals = Rivals.All.ToList();
        GUILayout.Label("Squadrons that fought you and got away. One may come back for a rematch with its survivors " +
                        $"(chance {Plugin.RivalReturnChance.Value:P0} per random squadron). A squadron you wiped out never returns.", _rich);
        GUILayout.Space(6);
        if (rivals.Count == 0) { GUILayout.Label("<i>No rivals yet.</i>", _rich); return; }
        foreach (var r in rivals)
        {
            GUILayout.BeginHorizontal(GUI.skin.box);
            var emblem = RivalEmblem(r);
            var tex = emblem?.FrameAt(Time.unscaledTime);
            GUILayout.Box(tex != null ? new GUIContent(tex) : GUIContent.none, GUIStyle.none, GUILayout.Width(72), GUILayout.Height(72));
            GUILayout.BeginVertical();
            string status = r.Gone ? "<color=#A0A0A0>wiped out</color>" : r.LastOutcome == "withdraw" ? "driven off" : "got away";
            GUILayout.Label($"<b><size=17>{r.Name}</size></b>   <color=#C0C8D0>{r.Title}</color>", _rich);
            GUILayout.Label($"Tier {r.Tier} · {r.Aircraft ?? "?"} · met {r.Meetings} time{(r.Meetings == 1 ? "" : "s")} · last {status}, {r.LastMet}", _rich);
            if (r.Survivors.Count > 0)
                GUILayout.Label("Still flying: " + string.Join(", ", r.Survivors.Select(p => p.Callsign + (string.IsNullOrEmpty(p.Name) ? "" : $" ({p.Name})"))), _rich);
            if (r.Fallen.Count > 0) GUILayout.Label("<color=#E07060>Shot down: " + string.Join(", ", r.Fallen) + "</color>", _rich);
            GUILayout.EndVertical();
            if (GUILayout.Button("Forget", GUILayout.Width(80))) { Rivals.Forget(r.Name); _message = $"{r.Name} forgotten."; GUILayout.EndHorizontal(); break; }
            GUILayout.EndHorizontal();
        }
    }

    private static readonly Dictionary<string, Emblem> RivalEmblems = new();

    private static Emblem RivalEmblem(Rivals.Rival r)
    {
        if (RivalEmblems.TryGetValue(r.Name, out var e)) return e;
        ColorUtility.TryParseHtmlString(r.Colour ?? "", out var colour);
        if (colour.a <= 0f) colour = Color.white;
        Enum.TryParse(r.Shape, out EmblemShape shape);
        Enum.TryParse(r.Side, out Side side);
        // Its own artwork first, as in the record.
        e = Squadrons.Handmade.FirstOrDefault(d => d.Squadron == r.Name)?.LoadedEmblem ?? Emblem.Generate(r.Name, colour, shape, side);
        RivalEmblems[r.Name] = e;
        return e;
    }

    private static void DrawRecord()
    {
        Stats.Draw();
        GUILayout.Space(8);
        if (GUILayout.Button("Reset record", GUILayout.Width(140))) { Stats.ResetAll(); _message = "Record reset."; }
    }

    private static void DrawSettings()
    {
        SettingsMenu.DrawMissionSwitch();
        GUILayout.Space(6);
        SettingsMenu.DrawPresets();
        GUILayout.Space(10);
        var config = Plugin.Instance.Config;
        foreach (var (heading, keys) in PlayerSettings)
        {
            GUILayout.Label(heading, _heading);
            foreach (var key in keys)
            {
                var entry = config.FirstOrDefault(p => p.Key.Key == key).Value;
                if (entry != null) DrawEntry(entry);
            }
            GUILayout.Space(8);
        }
        SettingsMenu.DrawProfiles();
    }

    /// <summary>One setting: a toggle, a slider with its value, or a row of choices; its description below.</summary>
    private static void DrawEntry(ConfigEntryBase entry)
    {
        string name = Nice(entry.Definition.Key);
        GUILayout.BeginHorizontal();
        GUILayout.Label(name, _rich, GUILayout.Width(260));
        switch (entry.BoxedValue)
        {
            case bool b:
                bool nb = GUILayout.Toggle(b, b ? " On" : " Off");
                if (nb != b) entry.BoxedValue = nb;
                break;
            case Enum en:
                if (GUILayout.Button(en.ToString(), GUILayout.Width(140)))
                {
                    var all = Enum.GetValues(entry.SettingType);
                    entry.BoxedValue = all.GetValue((Array.IndexOf(all, en) + 1) % all.Length);
                }
                break;
            case float f when entry.Description.AcceptableValues is AcceptableValueRange<float> range:
            {
                float nf = GUILayout.HorizontalSlider(f, range.MinValue, range.MaxValue, GUILayout.Width(320));
                bool share = range.MaxValue <= 1f && range.MinValue >= 0f;
                GUILayout.Label(share ? nf.ToString("P0") : nf.ToString("0.##"), GUILayout.Width(70));
                if (Mathf.Abs(nf - f) > 1e-4f) entry.BoxedValue = share ? Mathf.Round(nf * 100f) / 100f : Mathf.Round(nf * 10f) / 10f;
                break;
            }
            case int i when entry.Description.AcceptableValues is AcceptableValueRange<int> irange:
            {
                int ni = Mathf.RoundToInt(GUILayout.HorizontalSlider(i, irange.MinValue, irange.MaxValue, GUILayout.Width(320)));
                GUILayout.Label(ni.ToString(), GUILayout.Width(70));
                if (ni != i) entry.BoxedValue = ni;
                break;
            }
            default:
                GUILayout.Label(entry.BoxedValue?.ToString() ?? "", _rich);
                break;
        }
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        string desc = entry.Description.Description ?? "";
        int stop = desc.IndexOf(". ", StringComparison.Ordinal);
        if (stop > 0) desc = desc.Substring(0, stop + 1); // the first sentence; the rest is in F1
        GUILayout.Label(desc, _small);
        GUILayout.Space(2);
    }

    /// <summary>"MaxEncountersPerMission" -> "Max encounters per mission".</summary>
    private static string Nice(string key)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < key.Length; i++)
        {
            char c = key[i];
            if (i > 0 && char.IsUpper(c) && !char.IsUpper(key[i - 1])) sb.Append(' ').Append(char.ToLowerInvariant(c));
            else sb.Append(c);
        }
        return sb.ToString();
    }
}
