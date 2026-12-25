using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NOAcesHigh;

// SquadronDef / MemberDef fields are filled by Json.NET.
#pragma warning disable CS0649

/// <summary>A squadron as written in squadron.json. Every field is optional; missing ones are rolled at spawn.</summary>
internal sealed class SquadronDef
{
    [JsonProperty("squadron")] public string Squadron;
    /// <summary>"BDF" / "Boscali" or "PALA" / "Primeva": only that side launches it. Unset = either side.</summary>
    [JsonProperty("faction")] public string Faction;
    [JsonProperty("title")] public string Title;
    /// <summary>"emblem.png", or a folder of numbered PNG frames ("emblem/0001.png" ...).</summary>
    [JsonProperty("emblem")] public string Emblem;
    /// <summary>The emblem to use: "emblem" may list backups ("mine.png, fallback.png"); the first one present wins.</summary>
    [JsonIgnore] public string EmblemFile
    {
        get
        {
            var all = Variants.Entries(Emblem);
            if (all.Length == 0) return null;
            if (Folder != null)
                foreach (var e in all)
                    if (File.Exists(Path.Combine(Folder, e)) || Directory.Exists(Path.Combine(Folder, e))) return e;
            return all[0];
        }
    }
    [JsonProperty("emblemFps")] public float? EmblemFps;
    [JsonProperty("color")] public string Color;
    /// <summary>Title card: pw-boss, stamp, typewriter, caution, unit (or unset to suit the naming scheme).</summary>
    [JsonProperty("introStyle")] public string IntroStyle;
    /// <summary>Camera shot list: classic, tails, headon, cockpit, lead, nose, distant (or unset/random).</summary>
    [JsonProperty("introShots")] public string IntroShots;
    /// <summary>classic, team, unit, regiment, navy: fills whatever name fields are missing in that tradition.</summary>
    [JsonProperty("naming")] public string Naming;
    /// <summary>Unit number shown after the name, e.g. "41st Unit".</summary>
    [JsonProperty("unit")] public string Unit;
    /// <summary>Parent organisation, e.g. "3rd Tactical Fighter Wing, 8th Aggressor Squadron".</summary>
    [JsonProperty("designation")] public string Designation;
    /// <summary>Generated emblem when there is no artwork: roundel, shield, pennant, arrowhead, wings, crescent.</summary>
    [JsonProperty("emblemShape")] public string EmblemShape;
    /// <summary>echelonright, echelonleft, vic, fingerfour, lineabreast, trail, diamond, box.</summary>
    [JsonProperty("formation")] public string Formation;
    /// <summary>How they come in: low, medium, high, random, or a list to pick from (unset: the EntryAltitude setting).</summary>
    [JsonProperty("altitude")] public string Altitude;
    [JsonProperty("tier")] public int? Tier;
    /// <summary>hunt, cas, strike, random, or a comma-separated list to pick from (unset: rolled; see AttackMissionChance).</summary>
    [JsonProperty("mission")] public string Mission;
    /// <summary>Generated livery style by name (LiveryOptions.Styles); unset: picked from the name. "generatedLivery" says more.</summary>
    [JsonProperty("liveryStyle")] public string LiveryStyle;
    /// <summary>How the mod should paint them: style, colours, crest, numbers (see LiveryOptions).</summary>
    [JsonProperty("generatedLivery")] public JToken GeneratedLiveryRaw;
    private LiverySpec _livery;
    private bool _liveryRead;
    [JsonIgnore] public LiverySpec GeneratedLivery { get { if (!_liveryRead) { _liveryRead = true; _livery = LiverySpec.Read(GeneratedLiveryRaw, null); } return _livery; } }
    /// <summary>"pack" (wingmen never split off), "free" (they split readily), or empty (by tier).</summary>
    [JsonProperty("wingmen")] public string Wingmen;
    /// <summary>Shared targeting and timed salvos (see Coordination).</summary>
    [JsonProperty("coordinated")] public bool? Coordinated;
    [JsonProperty("aircraft")] public List<string> Aircraft;
    /// <summary>{"builtin": 2} or {"builtin": "name"}, {"appdata": "folder"}, {"workshop": 123}.</summary>
    /// <summary>One livery or a list, each for one jet (see Liveries).</summary>
    [JsonProperty("livery")] public JToken Livery;
    /// <summary>Unset/"default" = the best air-to-air loadout; a loadout name (standard or saved preset); or a built one (see Loadouts).</summary>
    [JsonProperty("loadout")] public JToken Loadout;
    [JsonProperty("members")] public List<MemberDef> Members;
    /// <summary>Radio lines per key: texts, or objects with conditions and the rest. Read into Lines (RadioScript).</summary>
    [JsonProperty("lines")] public JToken LinesRaw;
    [JsonIgnore] public Dictionary<string, List<RadioLine>> Lines;
    /// <summary>Exchanges between several of them, per key.</summary>
    [JsonProperty("conversations")] public JToken ConversationsRaw;
    [JsonIgnore] public Dictionary<string, List<RadioConversation>> Talks;
    /// <summary>What their radio may do: fallback, personalityLines, ambient, emotions, conversations (all true or false).</summary>
    [JsonProperty("radio")] public JToken RadioRaw;
    [JsonIgnore] public RadioOptions RadioOptions;
    /// <summary>A personality for all of them (see RadioPersonalities), or several to pick from.</summary>
    [JsonProperty("personality")] public string Personality;
    /// <summary>Music per slot: intro, cutscene, loop, outro, escape (paths relative to the squadron folder).</summary>
    [JsonProperty("music")] public Dictionary<string, string> Music;
    /// <summary>Recorded lines per line key, in the order of "lines" (see VoiceLines).</summary>
    [JsonProperty("voice")] public JObject Voice;

    [JsonIgnore] public string Folder;
    /// <summary>Whether it has recordings (VoiceLines.Any), once looked up.</summary>
    [JsonIgnore] public bool? HasVoice;
    [JsonIgnore] public bool Handmade;
    /// <summary>Stands in for a squadron file only the host has.</summary>
    [JsonIgnore] public bool NotHere;
    /// <summary>A remembered random squadron coming back for a rematch (Rivals).</summary>
    [JsonIgnore] public Rivals.Rival Returning;
    /// <summary>Loaded once with the squadron so the intro never hitches on disk reads.</summary>
    [JsonIgnore] public Emblem LoadedEmblem;
    /// <summary>What SquadronCheck found wrong with the file (shown in the squadron menu).</summary>
    [JsonIgnore] public List<string> Problems = new();

    /// <summary>Folder name: stable across reloads, used to remember which squadrons are in the random rotation.</summary>
    [JsonIgnore] public string Key => string.IsNullOrEmpty(Folder) ? Squadron ?? "" : Path.GetFileName(Folder);
}

internal sealed class MemberDef
{
    [JsonProperty("callsign")] public string Callsign;
    [JsonProperty("name")] public string Name;
    [JsonProperty("lead")] public bool Lead;
    /// <summary>The number on this pilot's aircraft (generated liveries); unset: from the callsign, or the place in the roster.</summary>
    [JsonProperty("number")] public int? Number;
    [JsonProperty("skill")] public float? Skill;
    /// <summary>fighter, escort, cas, sead, strike (or bomber); unset: from the jet, the loadouts and the mission.</summary>
    [JsonProperty("role")] public string Role;
    /// <summary>The squadron exists to get this aircraft to its target: shot down, the squadron is beaten (see Convoy).</summary>
    [JsonProperty("vital")] public bool Vital;
    /// <summary>With a vital member: where this one flies around it: close, ahead or behind (unset: by role).</summary>
    [JsonProperty("post")] public string Post;
    /// <summary>Several loads to come with: one that fits the map is picked per flight and used as the "loadout" (see Packages).</summary>
    [JsonProperty("packages")] public List<PackageDef> Packages;
    /// <summary>The one it flies with this time.</summary>
    [JsonIgnore] public PackageDef Package;
    /// <summary>Names for the drones this one drops, in order (see Carrier).</summary>
    [JsonProperty("drones")] public List<string> Drones;
    /// <summary>This pilot's own airframe, as a priority list like the squadron's (the first installed is flown); unset = the squadron's.</summary>
    [JsonProperty("aircraft")] public List<string> Aircraft;
    /// <summary>This pilot's own loadout, like the squadron's "loadout"; unset = the squadron's.</summary>
    [JsonProperty("loadout")] public JToken Loadout;
    /// <summary>This pilot's own livery (one or a list, like the squadron's); unset = the squadron's.</summary>
    [JsonProperty("livery")] public JToken Livery;
    /// <summary>What kind of pilot this is on the radio (RadioPersonalities); unset: picked from the name.</summary>
    [JsonProperty("personality")] public JToken PersonalityRaw;
    [JsonIgnore] public string Personality;
    /// <summary>This pilot's own lines, used before the squadron's.</summary>
    [JsonProperty("lines")] public JToken LinesRaw;
    [JsonIgnore] public Dictionary<string, List<RadioLine>> Lines;
    /// <summary>This pilot's own recordings, for their own lines or the squadron's.</summary>
    [JsonProperty("voice")] public JObject Voice;
    /// <summary>Everything else in the file: the traits (composure, verbosity...) are among it.</summary>
    [JsonExtensionData] public IDictionary<string, JToken> Extra;
    [JsonIgnore] public Dictionary<string, float> Traits;
}

internal static class Squadrons
{
    internal static readonly List<SquadronDef> Handmade = new();

    /// <summary>Handmade squadrons the random rolls may pick (the squadron menu can take one out of rotation).</summary>
    internal static List<SquadronDef> InRotation() => Handmade.Where(IsInRotation).ToList();

    internal static bool IsInRotation(SquadronDef def) => !ExcludedKeys().Contains(def.Key);

    internal static void SetInRotation(SquadronDef def, bool on)
    {
        var keys = ExcludedKeys();
        if (on) keys.Remove(def.Key);
        else keys.Add(def.Key);
        Plugin.ExcludedSquadrons.Value = string.Join(";", keys.OrderBy(k => k));
    }

    private static HashSet<string> ExcludedKeys() =>
        new((Plugin.ExcludedSquadrons.Value ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

    internal static string UserFolder => Path.Combine(Paths.ConfigPath, "NOAcesHigh", "Squadrons");

    internal static void Reload()
    {
        Handmade.Clear();
        SquadronCheck.FailedFiles.Clear();
        try { Directory.CreateDirectory(UserFolder); } catch { /* read-only config dir: just skip */ }
        SquadronGuide.EnsureUserFolder();

        var roots = new List<string> { UserFolder };
        try
        {
            roots.AddRange(Directory.GetDirectories(Paths.PluginPath, "AceSquadrons", SearchOption.AllDirectories));
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("Could not scan plugins for AceSquadrons folders: " + ex.Message);
        }

        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root)) continue;
            foreach (var dir in Directory.GetDirectories(root))
            {
                if (Path.GetFileName(dir).StartsWith("_")) continue; // templates and set-aside squadrons
                var file = Path.Combine(dir, "squadron.json");
                if (!File.Exists(file)) continue;
                try
                {
                    var raw = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(file));
                    var def = raw.ToObject<SquadronDef>();
                    if (def == null) continue;
                    def.Folder = dir;
                    def.Handmade = true;
                    def.LoadedEmblem = Emblem.Load(def);
                    var radio = new List<string>();
                    RadioScript.Read(def, radio);
                    def.Problems = SquadronCheck.Validate(def, raw);
                    def.Problems.AddRange(radio);
                    Handmade.Add(def);
                    Plugin.Log.LogInfo($"Loaded squadron '{def.Squadron ?? Path.GetFileName(dir)}' from {file}" +
                                       (def.Problems.Count > 0 ? $" with {def.Problems.Count} problem(s):\n  " + string.Join("\n  ", def.Problems) : ""));
                }
                catch (JsonException ex)
                {
                    string what = $"{Path.GetFileName(dir)}/squadron.json could not be read: {ex.Message}";
                    SquadronCheck.FailedFiles.Add(what);
                    Plugin.Log.LogWarning(what);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning($"Skipping {file}: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
    }
}

/// <summary>Fills a squadron's missing identity fields from word lists.</summary>
internal static class RandomNames
{
    private static readonly Random Rng = new();

    private static readonly string[] Adjectives =
    {
        "Grey", "Crimson", "Iron", "Silent", "Black", "Golden", "Frozen", "Storm", "Ashen", "Scarlet",
        "Midnight", "Thunder", "Sable", "Burning", "Hollow", "Steel", "Pale", "Shattered", "Cobalt", "Ivory",
        "Red", "White", "Blue", "Ghost", "Silver", "Dusk", "Dawn", "Northern", "Southern", "Wild", "Savage", "Lone", "Twin",
        "Crooked", "Broken", "Bleeding", "Laughing", "Howling", "Weeping", "Winter", "Summer", "Bone", "Copper", "Bronze", "Obsidian",
        "Smoking", "Restless", "Vengeful", "Ancient", "Feral", "Grim", "Lucky", "Nameless", "Cursed", "Blind", "Sleepless",
        "Iron-Willed", "Sun", "Moon", "Star",
        "Rusted", "Hungry", "Wicked", "Gilded", "Painted", "Crowned", "Hooded", "Masked", "Scarred", "Blood", "Dark", "Bright",
        "Charred", "Molten", "Electric", "Raging", "Roaring", "Screaming", "Whispering", "Wandering", "Fallen", "Risen", "Last",
        "Eternal", "Hidden", "Forgotten", "Desert", "Arctic", "Eastern", "Western", "Mad", "Rabid", "Starving", "Blackened",
        "Frostbitten", "Shadow", "Night", "Autumn", "Spring", "Glass", "Stone", "Granite", "Jade", "Amber", "Crystal", "Velvet",
        "Ragged", "Proud", "Fearless", "Reckless", "Merciless", "Relentless", "Faithless", "Sinister", "Spectral", "Emerald",
        "Cinder", "Thorned", "Drifting", "Sunken",
    };

    private static readonly string[] Animals =
    {
        "Wolves", "Ravens", "Vipers", "Hounds", "Falcons", "Jackals", "Hornets", "Serpents", "Lions", "Sharks",
        "Owls", "Scorpions", "Panthers", "Mantises", "Condors", "Wyverns", "Stags", "Herons", "Bears", "Spiders",
        "Hawks", "Eagles", "Kites", "Kestrels", "Ospreys", "Harriers", "Crows", "Magpies", "Shrikes", "Swifts", "Tigers", "Leopards",
        "Lynxes", "Cobras", "Adders", "Barracudas", "Marlins", "Orcas", "Wasps", "Locusts", "Bats", "Foxes", "Coyotes", "Boars",
        "Rams", "Bulls", "Mustangs", "Dragons", "Griffins", "Basilisks", "Hydras", "Krakens", "Phoenixes", "Gargoyles", "Banshees",
        "Valkyries", "Djinn", "Harpies", "Centaurs", "Minotaurs",
        "Pumas", "Jaguars", "Cougars", "Hyenas", "Badgers", "Wolverines", "Ferrets", "Mongooses", "Rattlesnakes", "Pythons",
        "Anacondas", "Vultures", "Buzzards", "Albatrosses", "Pelicans", "Cranes", "Peregrines", "Merlins", "Gyrfalcons",
        "Goshawks", "Sparrowhawks", "Swallows", "Rooks", "Jackdaws", "Piranhas", "Stingrays", "Eels", "Morays", "Wolfhounds",
        "Mastiffs", "Bloodhounds", "Bison", "Rhinos", "Wildcats", "Ocelots", "Cheetahs", "Raptors", "Chimeras", "Manticores",
        "Sphinxes", "Hellhounds", "Leviathans", "Behemoths", "Golems", "Rocs", "Sirens", "Cyclopes", "Trolls", "Salamanders",
        "Wyrms", "Drakes", "Hippogriffs", "Pegasi", "Unicorns", "Ghouls", "Beetles", "Tarantulas", "Mosquitoes", "Dragonflies",
        "Moths",
    };

    private static readonly string[] TitleNouns =
    {
        "Knights", "Shadows", "Reapers", "Wardens", "Hunters", "Ghosts", "Blades", "Saints", "Butchers", "Kings",
        "Devils", "Angels", "Lords", "Widows", "Furies", "Executioners", "Prophets", "Heralds", "Wolves", "Jackals", "Thieves",
        "Pilgrims", "Sentinels", "Outlaws", "Phantoms", "Heroes", "Monsters", "Martyrs", "Ravens", "Crows",
        "Champions", "Avengers", "Guardians", "Watchers", "Keepers", "Shepherds", "Sons", "Daughters", "Children", "Orphans",
        "Exiles", "Wanderers", "Demons", "Wraiths", "Spirits", "Titans", "Giants", "Ravagers", "Raiders", "Marauders",
        "Pirates", "Bandits", "Mourners", "Gravediggers", "Undertakers", "Assassins", "Sinners", "Judges", "Witches", "Seraphs",
    };

    private static readonly string[] Places =
    {
        "the North", "the Iron Coast", "the Southern Front", "the Red Sky", "the Frozen Strait", "the Last Line",
        "the Eastern Sea", "the Ash Plains", "the High Desert", "the Storm Belt",
        "the Western Wall", "the Grey Mountains", "the Salt Flats", "the Burning Coast", "the Silent Valley", "the Black Forest",
        "the Long Night", "the Broken Isles", "the Northern Lights", "the Cold Front", "the Glass Lakes", "the Red River",
        "the Dead Sea", "the White Wastes", "the Thunder Coast", "the Twin Peaks", "the Deep South", "the Endless Steppe",
        "the Sunken City", "the Iron Hills",
        "the Shattered Coast", "the Ember Fields", "the Pale Shore", "the Cold Sea", "the Black Coast", "the Silver Lakes",
        "the Hollow Mountains", "the Frozen Peaks", "the Burning Sands", "the Copper Hills", "the Red Canyon",
        "the Ghost Coast", "the Lost Valley", "the Bitter Sea", "the Grey Wastes", "the Ashen Shore", "the Thousand Lakes",
        "the Iron Gate", "the Broken Bridge", "the Western Sky", "the Drowned Lands", "the Storm Coast", "the Sleeping Giant",
        "the Glass Desert", "the Midnight Sun", "the Cinder Wastes", "the High Plains", "the Bone Coast", "the Weeping Cliffs",
        "the Far Islands",
    };

    private static readonly string[] Callsigns =
    {
        "Viper", "Ghost", "Wolf", "Raven", "Saber", "Talon", "Reaper", "Lancer", "Spectre", "Mamba",
        "Cyclone", "Jester", "Hydra", "Onyx", "Fang", "Warden", "Echo", "Banshee", "Kestrel", "Nomad",
        "Cobra", "Hammer", "Anvil", "Bandit", "Joker", "Ace", "Rogue", "Shadow", "Blaze", "Frost", "Havoc", "Venom", "Diablo",
        "Rapier", "Cutlass", "Scimitar", "Halberd", "Mace", "Javelin", "Arrow", "Bolt", "Spike", "Razor", "Scythe", "Thunder",
        "Typhoon", "Monsoon", "Avalanche", "Volcano", "Meteor", "Comet", "Orbit", "Vector", "Zero", "Static", "Gremlin", "Goblin",
        "Wraith", "Ronin", "Shogun",
        "Dagger", "Stiletto", "Glaive", "Spear", "Flail", "Cleaver", "Machete", "Katana", "Bayonet", "Dirk", "Blizzard",
        "Twister", "Hailstorm", "Whirlwind", "Sandstorm", "Tsunami", "Quake", "Tremor", "Landslide", "Inferno", "Firestorm",
        "Magma", "Bulldog", "Mongoose", "Panther", "Jackal", "Hyena", "Rattler", "Taipan", "Krait", "Asp", "Barracuda",
        "Piranha", "Wolverine", "Grizzly", "Kodiak", "Rhino", "Deuce", "Trey", "Dice", "Desperado", "Pirate", "Gunslinger",
        "Bounty", "Neutron", "Quantum", "Fusion", "Nitro", "Hex", "Jinx", "Ogre", "Imp", "Poltergeist", "Revenant",
        "Juggernaut", "Colossus", "Goliath", "Spartan", "Gladiator", "Samurai",
    };

    private static readonly string[] FirstNames =
    {
        "Viktor", "Anya", "Marek", "Lena", "Dmitri", "Sasha", "Konrad", "Irina", "Tomas", "Mila",
        "Arkady", "Vera", "Henrik", "Katya", "Oskar", "Nadia", "Emil", "Yelena", "Radek", "Ilse",
        "Lukas", "Mira", "Stefan", "Petra", "Anton", "Zofia", "Matteo", "Ingrid", "Pavel", "Elsa", "Bruno", "Daria", "Felix",
        "Greta", "Igor", "Hana", "Jonas", "Leni", "Kasimir", "Olga", "Rafael", "Sonja", "Teodor", "Ursula", "Valentin", "Wanda",
        "Yuri", "Zara", "Adrian", "Bianca", "Cyril", "Dora", "Edvard", "Freya", "Gustav", "Helena", "Ivo", "Jana", "Karel", "Lidia",
        "Aleksander", "Beata", "Dominik", "Ewa", "Filip", "Gabriela", "Hugo", "Ida", "Jakub", "Klara", "Leon", "Magda",
        "Nikolai", "Olena", "Piotr", "Renata", "Sven", "Tatiana", "Ulrik", "Vesna", "Xenia", "Yaroslav", "Zdenka", "Aleksei",
        "Branka", "Dusan", "Fyodor", "Galina", "Hannes", "Inga", "Jiri", "Kira", "Lev", "Marta", "Oksana", "Pieter", "Roza",
        "Sergei", "Tamara", "Uwe", "Varvara", "Wim", "Yana", "Zoltan", "Agata", "Bogdan", "Celina", "Eliska", "Frantisek",
        "Gisela", "Josef", "Kristof", "Ludmila", "Milos", "Natalia", "Rurik", "Selma", "Tibor", "Vadim", "Arvid",
    };

    private static readonly string[] LastNames =
    {
        "Halden", "Vasko", "Brenner", "Sokolova", "Kral", "Dragunov", "Lindqvist", "Marchetti", "Novak", "Reyes",
        "Varga", "Orlov", "Stenberg", "Kovac", "Ilyin", "Ferro", "Dvorak", "Zeller", "Morozova", "Haas",
        "Albrecht", "Bauer", "Castellano", "Dimitrov", "Engel", "Falk", "Grieg", "Horvat", "Ivanova", "Jansen", "Kessler",
        "Lazar", "Mertens", "Nordin", "Ostrowski", "Petrov", "Quist", "Rasmussen", "Sorensen", "Tanaka", "Ulrich", "Volkov",
        "Weiss", "Yilmaz", "Zielinski", "Abramov", "Becker", "Costa", "Dahl", "Eriksen", "Fischer", "Gallo", "Hoffmann", "Ivic",
        "Jovanovic", "Klein", "Lindgren", "Moretti", "Nikolaev", "Okafor",
        "Brandt", "Czerny", "Eklund", "Fontaine", "Gorski", "Ivanovic", "Jaeger", "Kaminski", "Lund", "Marin", "Nemeth",
        "Olsen", "Pavlenko", "Romano", "Schulz", "Toth", "Urbanski", "Vidal", "Winther", "Zoric", "Popescu", "Bergstrom",
        "Danko", "Esposito", "Fomin", "Gruber", "Halloran", "Ibarra", "Kowalski", "Lehmann", "Mazur", "Orsini", "Pospisil",
        "Radu", "Sandoval", "Takeda", "Vogel", "Wolff", "Zajac", "Adeyemi", "Borisov", "Conti", "Fabbri", "Gunnarsson",
        "Hayashi", "Ionescu", "Jelinek", "Karlsson", "Lombardi", "Malik", "Nakamura", "Petrenko", "Rocha", "Szabo", "Tomic",
        "Urquhart", "Valdez", "Wendt", "Zubov", "Andrade",
    };

    // Keys are looked up most specific first (Chatter.Keys): "<key>Helo" for helicopters, "<key>Support" for a friendly
    // flight fighting hostile aces, "<key>Cas" / "<key>Strike" and then "<key>Ground" on a ground mission, then "<key>".
    internal static readonly Dictionary<string, string[]> DefaultLines = new()
    {
        // ---- launch ----
        ["awacs"] = new[]
        {
            "AWACS: New contacts inbound, they're flying in tight formation... Ace emblem confirmed. Watch yourself.",
            "AWACS: Heads up, the enemy just put up their best. {squadron}, closing on your position.",
            "AWACS: Bandits inbound, high and fast. That's {squadron}. Don't get greedy.",
            "AWACS: Contacts on an intercept course for {target}. Formation's too clean for regulars. It's {squadron}.",
            "AWACS: All flights, priority bandits. {squadron} is up, and they came for {target}.",
            "AWACS: New group, bearing straight for you. Squadron markings on the lead... {squadron}. Good luck.",
        },
        ["awacsCas"] = new[]
        {
            "AWACS: Fast movers heading for the front line. Ace markings: {squadron}. They're after our ground forces.",
            "AWACS: {squadron} inbound, low and loaded. They're going for our troops at the front. Get between them.",
            "AWACS: Ground units, take cover. {squadron} is coming in for an attack run on the line.",
            "AWACS: Contacts carrying air-to-ground ordnance. That's {squadron}, heading for {objective}.",
        },
        ["awacsStrike"] = new[]
        {
            "AWACS: Strike package inbound. {squadron}, with escorts. Target looks like {objective}.",
            "AWACS: Heavy contacts heading for {objective}. That's {squadron}. Intercept before they reach the release point.",
            "AWACS: {squadron} is running a strike on {objective}. Air defence, wake up. All fighters, break off and intercept.",
            "AWACS: Package forming up on the way to {objective}. Ace emblem on the lead: {squadron}. Stop them short.",
        },
        ["awacsHelo"] = new[]
        {
            "AWACS: Low, slow contacts hugging the terrain. Rotary wing. That's {squadron}, going for our ground forces.",
            "AWACS: Helicopters inbound under the radar. Squadron markings: {squadron}. Watch the valleys.",
            "AWACS: Attack helicopters moving on the front. {squadron}. Don't let them get comfortable.",
        },
        ["awacsRematch"] = new[]
        {
            "AWACS: Contacts inbound... I know that formation. {squadron} is back.",
            "AWACS: It's {squadron} again. They didn't learn last time. Make sure they do now.",
            "AWACS: Heads up. {squadron}, the ones that got away. They're coming for {target}.",
        },
        ["awacsGrudge"] = new[]
        {
            "AWACS: {squadron} is back, and they're out for blood. You shot down {fallen} last time.",
            "AWACS: It's {squadron}. Their survivors, and some new faces. Expect them to fly angry.",
        },
        ["introRematch"] = new[]
        {
            "{target}. We meet again.",
            "Round {meetings}, {target}. Let's finish it this time.",
            "Last time was a warm-up. Now we're serious.",
            "You got lucky before. Luck runs out.",
        },
        ["introGrudge"] = new[]
        {
            "{target}. You remember {fallen}? I do.",
            "This one's for {fallen}. {squadron}, no mercy.",
            "We've been waiting for this. You owe us for {fallen}.",
            "New wingmen, same grudge. {target}, you're mine.",
        },
        ["chatterFightGrudge"] = new[]
        {
            "For {fallen}! Keep on them!",
            "Not again. Not this time.",
            "Remember what they did to {fallen}. Make it count.",
        },
        ["intro"] = new[]
        {
            "You've made a lot of noise out here. Time to end it.",
            "So you're the one. {squadron}, engage.",
            "Command wants you gone. Personally, I just want to see if you're any good.",
            "All flights, this one's mine. Stay on my wing.",
            "{target}. I've been looking forward to this.",
            "You've had a good run. It ends today.",
            "They sent us for one pilot. Must be some pilot.",
            "{squadron}, weapons hot. Let's see what all the fuss is about.",
        },
        ["introCas"] = new[]
        {
            "{squadron}, on me. We're here for the ground war. Anything that flies at us is a bonus.",
            "Our boys are getting hammered at the front. Let's even the odds.",
            "Attack run on the line. Pick your targets and don't waste a bomb.",
            "Armour's out in the open down there. Let's go to work.",
        },
        ["introStrike"] = new[]
        {
            "Package, check in. Target is {objective}. Escorts, keep the fighters off us.",
            "{objective}. In, drop, out. Nobody goes sightseeing.",
            "We hit {objective} and we hit it hard. Radar hunters first, then the rest of us.",
            "Strike package, stay tight. Escorts, anything comes at the bombers, you kill it.",
        },
        ["introHelo"] = new[]
        {
            "{squadron}, stay low. Use the hills. We hit them before they know we're there.",
            "Nap of the earth, everyone. If you can see the horizon, you're too high.",
            "Rotors up, guns hot. Let's go hunting.",
        },
        ["allied"] = new[]
        {
            "Command: {squadron} is airborne, moving to intercept {target}.",
            "Command: Friendly aces launching. {squadron} has {target}.",
            "Command: {squadron} is up. Clear the way, they're after {target}.",
        },
        ["alliedCas"] = new[]
        {
            "Command: {squadron} is airborne with air-to-ground. Front-line units, help is on the way.",
            "Command: Close air support inbound. {squadron} is heading for the front.",
        },
        ["alliedStrike"] = new[]
        {
            "Command: {squadron} is airborne. Strike package en route to {objective}.",
            "Command: Strike on {objective} is go. {squadron} is leading the package.",
        },
        ["alliedSupport"] = new[]
        {
            "Command: Enemy aces in the area. We're sending {squadron} to deal with {target}.",
            "Command: {squadron} is scrambling. They'll take {target}. Give them room to work.",
            "Command: Friendly aces inbound. {squadron} has been tasked with {target}.",
        },

        // ---- squadron against squadron ----
        ["duel"] = new[]
        {
            "More aces? Good. I was getting bored.",
            "So they sent {rival}. Finally, someone worth the fuel.",
            "{rival}... I know that emblem. All flights, they're the priority now.",
            "Their aces are here. Forget the small fry. Take {rival} apart.",
        },
        ["split"] = new[]
        {
            "Breaking off. I'll keep their wingman busy.",
            "Lead, you've got {target}. I'm taking the other one.",
            "Splitting. Don't wait for me.",
            "Going after the straggler. Back in a minute.",
            "Peeling off. That one's mine.",
        },
        ["splitThreat"] = new[]
        {
            "Someone's on your tail! Breaking off to get them.",
            "I see your bandit. Coming around.",
            "Hold on, I'm on the one behind you.",
        },
        ["rejoin"] = new[]
        {
            "Rejoining. Where do you want me?",
            "Lost them. Coming back to you, Lead.",
            "On my way back. Save some for me.",
            "Back with you.",
        },
        ["duelSupport"] = new[]
        {
            "{squadron} here. We'll take {target} off your hands.",
            "This is {squadron}. {target} is ours. Everyone else, keep your heads down.",
            "{squadron}, engaging {target}. Let's show them what real aces look like.",
            "We've been waiting for a crack at {target}. {squadron}, weapons free.",
        },

        // ---- ambient banter (AmbientChatter): no event, just the aces talking ----
        ["chatterIngress"] = new[]
        {
            "Tighten it up. We do this clean.",
            "{target}. I've read the reports. Let's see if they're true.",
            "Weather's good. Good day for it.",
            "Stay off the radio unless it matters.",
            "Twenty minutes and we're home. Make them count.",
            "Feels quiet. I don't like quiet.",
            "Nobody gets ahead of me on this one.",
            "{squadron}, check in. ...Good.",
            "Check your switches. Masters arm, on.",
            "Fuel's good, weapons are good. Let's not waste either.",
            "Anyone else's hands shaking? ...Good. Mine neither.",
            "Remember the brief. We stay together until I say otherwise.",
        },
        ["chatterIngressGround"] = new[]
        {
            "Check your ordnance. We're not flying all this way to bring it home.",
            "Escorts, stay high. Strikers, follow me down.",
            "Watch for SAM launches. If your warner lights up, you go low.",
            "Remember, the ground's the mission. Don't get dragged into a dogfight.",
            "Radar hunters, you're up first. Nobody goes in until their radars are dark.",
            "Heavy jets fly like bricks. Don't do anything clever until the bombs are gone.",
        },
        ["chatterIngressCas"] = new[]
        {
            "Our people down there are counting on us. Let's not keep them waiting.",
            "Friendlies are close to the targets. Check your aim.",
            "Find the armour first. The trucks can wait.",
        },
        ["chatterIngressStrike"] = new[]
        {
            "{objective}, twenty minutes. Stay tight.",
            "They'll have fighters up over {objective}. Escorts, that's your problem.",
            "Release point in sight soon. Nobody breaks formation early.",
        },
        ["chatterIngressHelo"] = new[]
        {
            "Watch that ridge line. Stay under it.",
            "Treetops, people. They can't shoot what they can't see.",
            "Easy on the collective. We're not in a hurry until we are.",
        },
        ["chatterIngressSupport"] = new[]
        {
            "{target} is out there somewhere. Eyes open.",
            "Remember, they're aces. Don't treat them like anyone else.",
            "We've got friendlies counting on us. Let's not disappoint them.",
        },
        ["chatterFight"] = new[]
        {
            "Keep the pressure on. Don't let them breathe.",
            "That one's good. Better than I expected.",
            "Watch your six, I'm not losing anyone today.",
            "Is that all you've got, {target}?",
            "Stay with me. Don't chase.",
            "They're getting tired. I can feel it.",
            "Hah! This is more like it!",
            "Patience. They'll make a mistake.",
            "Don't get greedy. Pick your shot.",
            "{target} flies like they've got something to prove.",
            "Energy, people. Whoever runs out first loses.",
            "Stop showing off and kill something.",
            "Not bad, {target}. Not good enough, but not bad.",
            "Keep it tight. Call your targets.",
        },
        ["chatterFightGround"] = new[]
        {
            "Keep hitting them. They can't hold that position forever.",
            "Watch the smoke, it's hiding a SAM. Go around.",
            "Good hits! Come around for another pass.",
            "Strikers, don't get fixated. Check your altitude.",
            "Fighters closing on the package! Escorts, get on them!",
            "Triple-A's thick down there. Stay out of the gun envelope.",
        },
        ["chatterFightHelo"] = new[]
        {
            "Pop up, fire, back down. Don't hang there.",
            "They've got air defence on the hill. Mask behind the ridge.",
            "Keep moving. A hovering helicopter is a dead helicopter.",
        },
        ["chatterFightSupport"] = new[]
        {
            "They're good. We're better. Keep at it.",
            "Don't let {target} pull you away from each other.",
            "One of theirs is smoking. Stay on it!",
            "Watch their lead. That one's the dangerous one.",
        },
        ["chatter"] = new[]
        {
            "Stay sharp.",
            "Eyes open.",
        },

        // ---- the fight ----
        ["break"] = new[]
        {
            "{squadron}, break formation. Weapons free.",
            "Break, break. Take them apart.",
            "Contact. {squadron}, engage at will.",
            "Splitting up. Don't let them get behind you.",
            "Here they come. Spread out and pick a target.",
            "Tally. {squadron}, go!",
        },
        ["breakGround"] = new[]
        {
            "Target area. Package, split up. Radar hunters, you're in first.",
            "Push, push. Strikers, find your targets. Escorts, cover them.",
            "We're in. Break and attack. Watch for SAMs.",
            "Target area in sight. {squadron}, start your runs.",
        },
        ["breakHelo"] = new[]
        {
            "Spread out along the ridge. Engage when you have a shot.",
            "Break up. Find your own firing positions.",
        },
        ["evade"] = new[]
        {
            "Too slow.",
            "Is that all you've got?",
            "Missed me. Try again.",
            "You'll need more than that.",
            "Close. Not close enough.",
            "Missile defeated. Your turn.",
        },
        ["snap"] = new[]
        {
            "Fox two. Got you.",
            "Right there. Don't move.",
            "In my sights.",
            "Snap shot! Away!",
            "Missile off the rail.",
        },
        ["cover"] = new[]
        {
            "Get off my wingman!",
            "I see them. Coming around.",
            "Hold on, I've got your six.",
            "Break right, I'm on them.",
            "Nobody touches my wingman.",
            "Keep turning, I'm almost there!",
        },
        ["pincer"] = new[]
        {
            "Taking the far side. Squeeze them.",
            "I'll cut them off. Drive them to me.",
            "Pincer. Nowhere to run.",
            "Split. You go high, I go low.",
        },
        ["parthian"] = new[]
        {
            "You followed me in. Mistake.",
            "Right across my nose. Fox two.",
            "Still on my tail? Have one of these.",
            "Behind me isn't as safe as you think.",
        },
        ["overshoot"] = new[]
        {
            "You flew right past me.",
            "Overshoot. Now I'm behind you.",
            "Rookie mistake.",
            "Too fast, {target}. My turn.",
        },
        ["intercept"] = new[]
        {
            "Missile inbound, shooting it down.",
            "Not today. Killing that missile.",
            "Counter-missile away.",
        },
        ["salvo"] = new[]
        {
            "Together, on my mark. Missiles away.",
            "All of us, one target. Fire.",
            "Timed shots. They can't dodge them all.",
        },
        ["dark"] = new[]
        {
            "Radars off. Let them wonder.",
            "Going quiet.",
            "Lights out, everyone. Emitters off.",
            "Nobody's looking. Let's keep it that way.",
        },

        // ---- ground missions ----
        ["lowIngress"] = new[]
        {
            "SAM coverage ahead. Going low.",
            "Taking it down to the deck. Stay under their radar.",
            "Their air defence is up. Down in the weeds, everyone.",
            "Low level from here. Watch the terrain.",
        },
        ["hold"] = new[]
        {
            "Holding outside the SAM ring. Radar hunters, clear us a path.",
            "Too hot to go in. Orbiting until the radars are down.",
            "Waiting on SEAD. Somebody kill that SAM.",
            "Holding. Let me know when it's safe to go in.",
        },
        ["rifle"] = new[]
        {
            "Rifle, rifle. Weapon away.",
            "Weapon's away. Turning off.",
            "Release. Breaking away from the target.",
            "Stand-off shot away. Heading out before they answer.",
        },
        ["magnum"] = new[]
        {
            "Magnum, magnum. Anti-radiation missile away.",
            "Magnum! Their radar's got about thirty seconds left.",
            "Locked on their emitter. Magnum.",
            "Radar's lit, and that's their mistake. Magnum.",
        },
        ["escort"] = new[]
        {
            "Bandit closing on the strikers. Engaging.",
            "Keep your bombs on target. I'll handle the fighter.",
            "Fighter on the package! I'm on it.",
            "Leave the bombers alone. You're dancing with me.",
        },
        ["groundKill"] = new[]
        {
            "Target destroyed.",
            "Good hit. Next one.",
            "That one's done. Moving on.",
            "Direct hit!",
            "Scratch one.",
            "Hit! Coming around for another pass.",
        },
        ["groundKillHelo"] = new[]
        {
            "Target down. Popping back behind the ridge.",
            "Good hit. Shifting position.",
        },
        ["radarKill"] = new[]
        {
            "Radar's down. The door's open.",
            "SAM site destroyed. Strikers, you're clear.",
            "That's one less radar. Keep going.",
            "Their air defence is blind. Go, go!",
        },
        ["shipKill"] = new[]
        {
            "Ship hit! She's going down.",
            "Scratch one ship.",
            "She's burning. Hit the next one.",
            "That one won't be firing again.",
        },

        // ---- kills in the air ----
        ["splash"] = new[]
        {
            "Splash one.",
            "Got them. Scratch one.",
            "Splash. Who's next?",
            "Target destroyed.",
            "That's a kill.",
            "Too bad. You flew well.",
        },
        ["aceKill"] = new[]
        {
            "Got one of their aces! Splash!",
            "{rival}'s one short. Keep pressing.",
            "One less ace in the sky.",
            "That was one of theirs. I'll paint it on my nose.",
        },

        // ---- losses ----
        ["wingmanDown"] = new[]
        {
            "{callsign}! ...You'll pay for that.",
            "We lost {callsign}! Stay focused, stay on the target!",
            "Damn it, {callsign} is down!",
            "{callsign}'s gone. Close it up, keep fighting.",
        },
        // Squadrons built around one aircraft (Convoy).
        ["vitalDown"] = new[]
        {
            "{callsign} is hit! {callsign} is going down! ...It was all for that aircraft.",
            "We've lost {callsign}. There's nothing left to protect.",
            "{callsign} is gone. Break off, all of you. It's over.",
        },
        ["vitalLaunch"] = new[]
        {
            "Now. Off you go.",
            "They're away. Give them time to work.",
        },
        ["vitalLeaving"] = new[]
        {
            "My part's done. Escort, we're going home.",
            "Turning for home. The rest is up to them.",
        },
        ["dronesDone"] = new[]
        {
            "AWACS: That's the last of what {squadron} left behind. Sky's clear.",
        },
        ["vitalAway"] = new[]
        {
            "AWACS: {callsign} is off the scope, out of reach. Deal with what's left.",
        },
        ["vitalArrived"] = new[]
        {
            "Target area in sight. Hold them off a little longer.",
            "{objective} ahead. Starting the run. Keep them away from me.",
        },
        ["leadDown"] = new[]
        {
            "Lead is down! ...Hold it together!",
            "No... Lead's gone. Make them pay for it!",
            "Lead's hit! ...They got the boss. I'm in command.",
            "We lost Lead! Keep your heads, keep fighting!",
        },
        ["defeated"] = new[]
        {
            "AWACS: {squadron} is broken. Outstanding flying.",
            "AWACS: That's the last of {squadron}. They'll be talking about this one.",
            "AWACS: {squadron} is gone. Every one of them. Good work.",
        },
        ["defeatedGround"] = new[]
        {
            "AWACS: {squadron} is down. Their attack's broken. Good work.",
            "AWACS: That's the last of {squadron}. {objective} is safe.",
        },
        ["defeatedSupport"] = new[]
        {
            "AWACS: We've lost {squadron}. All of them. {target} is still out there.",
            "AWACS: {squadron} is gone. They took the fight to {target}. Now it's on you.",
        },

        // ---- leaving ----
        ["winchester"] = new[]
        {
            "Winchester. I'm out, heading home.",
            "Nothing left to shoot. Breaking off.",
            "I'm dry. You got lucky this time.",
        },
        ["winchesterGround"] = new[]
        {
            "Ordnance gone. Heading home.",
            "That's all my bombs. I'm out of here.",
            "Weapons expended. Escorts, cover me on the way out.",
            "Bombs gone. Job's done.",
        },
        ["bingo"] = new[]
        {
            "Bingo fuel. I'm leaving.",
            "Fuel's low. Disengaging.",
            "Bingo. This isn't over.",
        },
        ["withdraw"] = new[]
        {
            "This isn't over. {squadron}, withdrawing.",
            "Enough. {squadron}, disengage. We'll meet again.",
            "Pull out, everyone. That's an order.",
        },
        ["withdrawGround"] = new[]
        {
            "Package, we're done here. Egress, egress.",
            "That's enough damage for one day. {squadron}, head home.",
        },
    };

    internal static T Pick<T>(IList<T> list) => list[Rng.Next(list.Count)];

    internal static string SquadronName() => $"{Pick(Adjectives)} {Pick(Animals)}";
    internal static string Title() => $"The {Pick(TitleNouns)} of {Pick(Places)}";
    internal static string Callsign() => Pick(Callsigns);
    internal static string PilotName() => $"{Pick(FirstNames)} {Pick(LastNames)}";
    internal static string Place() => Pick(Places);

    internal static string Callsign(Side side) => side switch
    {
        Side.BDF => Pick(Factions.BdfCallsigns),
        Side.PALA => Pick(Factions.PalaCallsigns),
        _ => Callsign(),
    };

    internal static string Place(Side side) => side switch
    {
        Side.BDF when Rng.NextDouble() < 0.6 => Pick(Factions.BdfPlaces),
        Side.PALA when Rng.NextDouble() < 0.6 => Pick(Factions.PalaPlaces),
        _ => Place(),
    };

    internal static string Title(Side side) => $"The {Pick(TitleNouns)} of {Place(side)}";
}
