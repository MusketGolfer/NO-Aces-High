using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace NOAcesHigh;

/// <summary>
/// Recorded radio lines. A squadron.json "voice" block works like "music": each line key (intro, break, kill...)
/// names audio for the text lines of the same key, in the same order, as a file ("lines/break1.ogg"), a section of the
/// block's shared "file" ("0:04-0:07"), or a section of another file ("lines/other.ogg@0:04-0:07"):
///
///   "voice": { "file": "lines/sol.ogg", "intro": ["0:00-0:03"], "break": ["0:03-0:05", "lines/break2.ogg"],
///              "byId": { "gun_camera_1": "lines/gun1.ogg" } }
///
/// "byId" goes by a line's "id" instead of its place; a line or a conversation's turn may also carry its own "voice". A
/// pilot can have a "voice" block too: for their own lines, or for their voice in the squadron's lines.
///
/// Paths are relative to the squadron folder, then to its "lines" folder. The clips are loaded when the squadron
/// launches (on clients too, if they have the same squadron installed). A line is found by its reference
/// (RadioLine.Ref), which travels with it in multiplayer; one that came without (an older host) by its text, where
/// placeholders such as {target} match anything. Through a radio filter at the VoiceVolume setting, one at a time.
/// </summary>
internal static class VoiceLines
{
    private sealed class Entry
    {
        public ActiveEncounter Enc;
        public string Ref;           // RadioLine.Ref, with "callsign/" in front for one pilot's voice
        public Regex Text;
        public Music.TrackRef Track;
        public AudioClip Clip;

        public float Start => Track.HasRange ? Track.Start : 0f;
        public float Length => Track.HasRange && Track.End > 0f ? (Clip != null ? Mathf.Min(Track.End, Clip.length) : Track.End) - Track.Start : Clip != null ? Clip.length - Start : 0f;
    }

    private static readonly List<Entry> Entries = new();
    private static readonly Dictionary<string, AudioClip> Cache = new(); // path -> whole file
    private static AudioSource _source;
    private static AudioLowPassFilter _low;
    private static AudioHighPassFilter _high;
    private static AudioDistortionFilter _crunch;
    private static float _pausedAt = -1f;

    internal static float PlayingUntil { get; private set; }

    /// <summary>The squadron has recordings at all.</summary>
    internal static bool Any(SquadronDef def) => def != null && (def.HasVoice ??= Read(def).Count > 0) == true;

    /// <summary>Every recording a squadron names, with the line it belongs to; errors go to <paramref name="problems"/>.</summary>
    internal static List<(RadioLine line, string reference, Music.TrackRef track)> Read(SquadronDef def, List<string> problems = null)
    {
        var list = new List<(RadioLine, string, Music.TrackRef)>();
        if (def == null) return list;
        var byId = new Dictionary<string, List<RadioLine>>();
        IEnumerable<RadioLine> All() =>
            (def.Lines?.Values.SelectMany(x => x) ?? Enumerable.Empty<RadioLine>())
            .Concat((def.Members ?? new List<MemberDef>()).Where(m => m?.Lines != null).SelectMany(m => m.Lines.Values.SelectMany(x => x)))
            .Concat((def.Talks?.Values.SelectMany(x => x) ?? Enumerable.Empty<RadioConversation>()).SelectMany(c => RadioScript.AllTurns(c)).Select(t => t.Line));
        foreach (var l in All())
            if (l.Id != null) (byId.TryGetValue(l.Id, out var same) ? same : byId[l.Id] = new List<RadioLine>()).Add(l);

        void Add(RadioLine line, string reference, string value, string shared, string where)
        {
            if (string.IsNullOrWhiteSpace(value)) return; // a gap: that text line has no voice
            var t = Music.Parse(value, shared, out string error);
            if (t == null) { problems?.Add($"{where}: {error}."); return; }
            string path = Resolve(def.Folder, t.Path);
            if (path == null) { problems?.Add($"{where}: file \"{t.Path}\" not found (looked in the squadron folder and its \"lines\" folder)."); return; }
            t.Path = path;
            list.Add((line, reference, t));
        }
        void Block(JObject voice, MemberDef pilot, string name)
        {
            string shared = voice.Value<string>("file");
            string who = pilot != null ? pilot.Callsign + "/" : "";
            foreach (var prop in voice.Properties())
            {
                if (prop.Name == "file") continue;
                if (prop.Name == "byId")
                {
                    if (prop.Value is not JObject ids) { problems?.Add($"{name} \"byId\" should be {{ \"line id\": \"file.ogg\" }}."); continue; }
                    foreach (var id in ids.Properties())
                    {
                        if (!byId.TryGetValue(id.Name, out var lines)) { problems?.Add($"{name} \"byId\": no line has the id \"{id.Name}\"{SquadronCheck.Suggest(id.Name, byId.Keys)}."); continue; }
                        foreach (var l in lines) Add(l, l.Owner == null ? who + l.Ref : l.Ref, id.Value.Type == JTokenType.Null ? null : id.Value.ToString(), shared, $"{name} \"byId\" \"{id.Name}\"");
                    }
                    continue;
                }
                var values = prop.Value.Type == JTokenType.Array ? prop.Value.Select(v => v.Type == JTokenType.Null ? null : v.ToString()).ToList()
                    : new List<string> { prop.Value.ToString() };
                // A pilot's list goes with their own lines for the key where they have some, else with the squadron's.
                List<RadioLine> texts = null;
                if (pilot?.Lines == null || !pilot.Lines.TryGetValue(prop.Name, out texts)) def.Lines?.TryGetValue(prop.Name, out texts);
                for (int i = 0; i < values.Count; i++)
                {
                    var line = texts?.FirstOrDefault(l => l.Index == i);
                    Add(line, line == null ? $"{who}{prop.Name}#{i}" : line.Owner == null ? who + line.Ref : line.Ref, values[i], shared, $"{name} \"{prop.Name}\" #{i + 1}");
                }
            }
        }
        // The first that fits is played: a pilot's own voice, a line's own recording, then the squadron's lists.
        foreach (var m in def.Members ?? new List<MemberDef>()) if (m?.Voice != null) Block(m.Voice, m, $"{m.Callsign ?? "a member"}'s \"voice\"");
        string file = def.Voice?.Value<string>("file");
        foreach (var l in All()) if (l.Voice != null) Add(l, l.Ref, l.Voice, file, $"The \"voice\" of \"{l.Label}\"");
        if (def.Voice != null) Block(def.Voice, null, "\"voice\"");
        return list;
    }

    private static string Resolve(string folder, string file)
    {
        if (folder == null || string.IsNullOrWhiteSpace(file)) return null;
        foreach (var p in new[] { Path.Combine(folder, file), Path.Combine(folder, "lines", file) })
            if (File.Exists(p)) return p;
        return null;
    }

    /// <summary>Loads the voice clips for an encounter the local player will hear. Several squadrons can be up at once.</summary>
    internal static void Prepare(ActiveEncounter enc)
    {
        Entries.RemoveAll(e => e.Enc == enc || e.Enc.Ended);
        if (!Plugin.VoiceEnabled.Value || !Any(enc?.Def)) return;
        foreach (var (line, reference, track) in Read(enc.Def))
            Entries.Add(new Entry { Enc = enc, Ref = reference, Text = line != null ? Pattern(line.Text) : null, Track = track });
        Plugin.Instance.StartCoroutine(Load(enc));
    }

    /// <summary>The line as written, with its {placeholders} matching anything and an optional "Speaker: " in front.</summary>
    private static Regex Pattern(string line)
    {
        int colon = line.IndexOf(": ", StringComparison.Ordinal);
        if (colon > 0 && colon <= 24) line = line.Substring(colon + 2); // controller lines show without the speaker
        string escaped = Regex.Escape(line.Trim());
        escaped = Regex.Replace(escaped, @"\\\{[A-Za-z]+}", ".*");
        return new Regex("^" + escaped + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static IEnumerator Load(ActiveEncounter enc)
    {
        int loaded = 0;
        foreach (var e in Entries.Where(x => x.Enc == enc).ToList())
        {
            if (enc.Ended || !Entries.Contains(e)) yield break;
            if (!Cache.TryGetValue(e.Track.Path, out var whole) || whole == null)
            {
                using var req = UnityWebRequestMultimedia.GetAudioClip(new Uri(e.Track.Path).AbsoluteUri, Music.TypeOf(e.Track.Path));
                if (req.downloadHandler is DownloadHandlerAudioClip dh) dh.streamAudio = true; // streamed: no decode hitch
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success) { Plugin.Log.LogWarning($"Voice: could not load {e.Track.Path}: {req.error}"); continue; }
                whole = DownloadHandlerAudioClip.GetContent(req);
                if (whole == null) continue;
                whole.name = Path.GetFileName(e.Track.Path);
                UnityEngine.Object.DontDestroyOnLoad(whole);
                Cache[e.Track.Path] = whole;
            }
            if (e.Track.HasRange && e.Track.Start >= whole.length - 0.05f) { Plugin.Log.LogWarning($"Voice: {e.Ref} starts past the end of {whole.name}."); continue; }
            e.Clip = whole;
            loaded++;
        }
        Plugin.Log.LogInfo($"Voice: {loaded} recorded line(s) ready for {enc.SquadronName}.");
    }

    internal static void Reset()
    {
        Entries.Clear();
        PlayingUntil = 0f;
        _pausedAt = -1f;
        if (_source != null) _source.Stop();
    }

    /// <summary>
    /// How long the recording of a line lasts, 0 without one. (A whole file nobody on this machine will hear is not loaded, so on a
    /// dedicated server its length is not known and the reading time is used.)
    /// </summary>
    internal static float Duration(int encounter, string reference, string speaker, string text) =>
        Entries.Count > 0 && Find(encounter, reference, speaker, text) is { } e ? Mathf.Max(0f, e.Length) : 0f;

    /// <summary>Plays the recording for a shown line, if there is one.</summary>
    internal static bool TryPlay(int encounter, string reference, string speaker, string text)
    {
        if (!Plugin.VoiceEnabled.Value || Entries.Count == 0) return false;
        var e = Find(encounter, reference, speaker, text);
        if (e?.Clip == null) return false;
        Play(e.Clip, e.Start, e.Start + e.Length);
        Plugin.Log.LogInfo($"Voice: playing {e.Clip.name} {e.Start:0.#}-{e.Start + e.Length:0.#} s for \"{text}\".");
        return true;
    }

    /// <summary>Plays one recording on its own (the radio window's test bench).</summary>
    internal static void Preview(Music.TrackRef track)
    {
        var e = new Entry { Track = track };
        Plugin.Instance.StartCoroutine(Run());
        IEnumerator Run()
        {
            if (!Cache.TryGetValue(track.Path, out e.Clip) || e.Clip == null)
            {
                using var req = UnityWebRequestMultimedia.GetAudioClip(new Uri(track.Path).AbsoluteUri, Music.TypeOf(track.Path));
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success) { Plugin.Log.LogWarning($"Voice: could not load {track.Path}: {req.error}"); yield break; }
                e.Clip = DownloadHandlerAudioClip.GetContent(req);
                Cache[track.Path] = e.Clip;
            }
            if (e.Clip != null) Play(e.Clip, e.Start, e.Start + e.Length);
        }
    }

    private static Entry Find(int encounter, string reference, string speaker, string text)
    {
        if (reference != null)
        {
            string own = speaker + "/" + reference;
            Entry plain = null;
            foreach (var e in Entries)
            {
                if (e.Enc.NetId != encounter) continue;
                if (e.Ref == own) return e;
                if (plain == null && e.Ref == reference) plain = e;
            }
            return plain;
        }
        if (string.IsNullOrEmpty(text)) return null;
        string t = text.Trim();
        foreach (var e in Entries) if (e.Clip != null && e.Text != null && e.Text.IsMatch(t)) return e;
        return null;
    }

    /// <summary>Stops a section at its end (the clip is the whole streamed file), and holds it while the game is paused.</summary>
    internal static void Tick()
    {
        if (_source == null) return;
        if (Time.timeScale <= 0f)
        {
            if (_pausedAt < 0f && _source.isPlaying) { _source.Pause(); _pausedAt = Time.unscaledTime; }
            return;
        }
        if (_pausedAt >= 0f)
        {
            PlayingUntil += Time.unscaledTime - _pausedAt;
            _pausedAt = -1f;
            _source.UnPause();
        }
        if (_source.isPlaying && Time.unscaledTime >= PlayingUntil - 0.15f) _source.Stop();
    }

    private static void Play(AudioClip clip, float start, float stop)
    {
        if (_source == null)
        {
            var go = new GameObject("NOAcesHigh Radio");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _source = go.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 0f;
            _source.ignoreListenerPause = true;
            _high = go.AddComponent<AudioHighPassFilter>();
            _low = go.AddComponent<AudioLowPassFilter>();
            _crunch = go.AddComponent<AudioDistortionFilter>();
        }
        bool radio = Plugin.VoiceRadioFilter.Value;
        _high.enabled = _low.enabled = _crunch.enabled = radio;
        _high.cutoffFrequency = 320f;
        _low.cutoffFrequency = 3800f;
        _crunch.distortionLevel = 0.25f;
        _source.volume = Plugin.VoiceVolume.Value;
        _source.Stop();
        _pausedAt = -1f;
        _source.clip = clip;
        _source.Play();
        _source.time = start;
        PlayingUntil = Time.unscaledTime + (stop - start) + 0.15f;
    }
}
