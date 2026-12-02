using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

internal enum Side
{
    Unknown,
    /// <summary>Boscali Defense Force (factionName "Boscali").</summary>
    BDF,
    /// <summary>Primeva Armed Liberation Front (factionName "Primeva").</summary>
    PALA,
}

/// <summary>
/// The two sides and what they flavour: names, callsigns, colours and radio lines. BDF is a standing defence force
/// (formal units, naval squadrons, blue and grey); PALA is a liberation front (regiments, partisan names, red and olive).
/// </summary>
internal static class Factions
{
    internal static Side Of(FactionHQ hq)
    {
        string name = hq != null && hq.faction != null ? hq.faction.factionName : null;
        if (string.IsNullOrEmpty(name)) return Side.Unknown;
        if (name.IndexOf("Boscali", StringComparison.OrdinalIgnoreCase) >= 0) return Side.BDF;
        if (name.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0) return Side.PALA;
        return Side.Unknown;
    }

    internal static string Short(FactionHQ hq) => Of(hq) switch
    {
        Side.BDF => "BDF",
        Side.PALA => "PALA",
        _ => hq != null && hq.faction != null ? hq.faction.factionName : "Enemy",
    };

    internal static string Long(FactionHQ hq) => Of(hq) switch
    {
        Side.BDF => "Boscali Defense Force",
        Side.PALA => "Primeva Armed Liberation Front",
        _ => Short(hq),
    };

    internal static string Country(FactionHQ hq) => Of(hq) switch
    {
        Side.BDF => "Boscali",
        Side.PALA => "Primeva",
        _ => Short(hq),
    };

    /// <summary>"BDF", "Boscali", "Boscali Defense Force", "PALA", "Primeva"... in squadron.json; empty = either side.</summary>
    internal static Side Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Side.Unknown;
        string t = text.Trim();
        if (t.Equals("BDF", StringComparison.OrdinalIgnoreCase) || t.IndexOf("Boscali", StringComparison.OrdinalIgnoreCase) >= 0) return Side.BDF;
        if (t.Equals("PALA", StringComparison.OrdinalIgnoreCase) || t.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0) return Side.PALA;
        return Side.Unknown;
    }

    internal static FactionHQ HQFor(Side side) =>
        side == Side.Unknown ? null : FactionRegistry.GetAllHQs().FirstOrDefault(h => h != null && Of(h) == side);

    /// <summary>The side fighting <paramref name="hq"/>: of the others, the one holding the most airbases.</summary>
    internal static FactionHQ Opponent(FactionHQ hq)
    {
        FactionHQ best = null;
        int bestBases = -1;
        foreach (var other in FactionRegistry.GetAllHQs())
        {
            if (other == null || other == hq) continue;
            int bases = FactionRegistry.airbaseLookup.Values.Count(a => a != null && a.CurrentHQ == other);
            if (bases > bestBases)
            {
                best = other;
                bestBases = bases;
            }
        }
        return best;
    }

    // ---- flavour --------------------------------------------------------------------------------------

    internal static readonly string[] BdfCallsigns =
    {
        "Lancer", "Sentinel", "Warden", "Saber", "Halo", "Paladin", "Corsair", "Bastion", "Aegis", "Kestrel",
        "Templar", "Rampart", "Herald", "Marshal", "Vanguard", "Citadel", "Bulwark", "Cavalier", "Arbiter", "Regent",
        "Sterling", "Bishop", "Rook", "Constable", "Gallant", "Valiant", "Trident", "Harrier", "Merlin", "Gauntlet",
        "Squire", "Baron", "Steward", "Sheriff", "Envoy", "Legate", "Seneschal", "Castellan", "Dragoon", "Hussar", "Grenadier",
        "Fusilier", "Musketeer", "Sovereign", "Viceroy", "Commodore", "Falchion", "Claymore", "Broadsword", "Battlement",
        "Portcullis", "Redoubt", "Keystone", "Garrison", "Vigilant", "Steadfast", "Stalwart", "Resolute", "Intrepid",
        "Chancellor",
    };
    internal static readonly string[] PalaCallsigns =
    {
        "Partisan", "Ember", "Spark", "Hammer", "Comet", "Thorn", "Banner", "Wildfire", "Sickle", "Torch",
        "Cinder", "Flint", "Bramble", "Rebel", "Ironwood", "Kindling", "Ash", "Blaze", "Pitchfork", "Lantern",
        "Firebrand", "Rook", "Briar", "Smoke", "Thistle", "Arrow", "Outlaw", "Sparrow", "Granite", "Beacon",
        "Spade", "Flare", "Fuse", "Tinder", "Bonfire", "Wick", "Nettle", "Hemlock", "Bracken", "Heather", "Hawthorn", "Rowan",
        "Juniper", "Birch", "Barricade", "Cobblestone", "Crowbar", "Hatchet", "Mattock", "Bellows", "Forge", "Furnace",
        "Renegade", "Firefly", "Wren", "Finch", "Lark", "Badger", "Stoat", "Weasel",
    };

    internal static readonly string[] BdfTeamOrgs =
    {
        "Vanguard", "Sentinel", "Aggressor", "Home Guard", "Rapid Reaction", "Expeditionary", "Air Defence",
        "Coastal Defence", "Capital Defence", "Royal Escort", "Frontier", "Strategic Reserve", "Joint Strike", "Interdiction",
        "Northern Command", "Naval Air", "Quick Reaction", "Combined Arms", "Special Air", "Honour", "Air Dominance",
        "Southern Command", "Western Command", "Capital Guard", "Air Interdiction", "Fleet Air", "Joint Air", "Coastal Patrol",
        "Harbour Defence", "Border Patrol", "Territorial", "Federal", "Crown", "Allied Strike", "Air Superiority",
        "Theatre Defence", "Forward Defence", "Integrated Air Defence", "Strategic Strike", "Long Range Escort",
        "Carrier Strike", "Rapid Deployment",
    };
    internal static readonly string[] PalaTeamOrgs =
    {
        "Liberation", "Revolutionary", "People's", "Partisan", "Vanguard", "Red Banner", "Free Primeva",
        "Insurgent", "Mountain", "Popular Front", "Workers'", "Volunteer", "Uprising", "Highland", "Resistance",
        "Red Star", "Freedom", "Liberation Front", "Peasants'", "Guerrilla", "Unity",
        "Proletarian", "Collective", "Comrades'", "Solidarity", "Insurrection", "Liberation Army", "Barricade",
        "Free Highlands", "Rebel", "Underground", "Popular Militia", "Martyrs'", "Cantonal", "Commune", "Defiance", "Dawn",
        "Brotherhood", "Valley", "Plateau", "Red Ember", "Sickle",
    };

    internal static readonly string[] BdfColourWords =
    {
        "Cobalt", "Azure", "Slate", "Silver", "Ivory", "Gold", "Indigo", "Ash", "Cerulean", "Sapphire", "Pearl", "Steel", "Navy",
        "Frost", "Platinum", "Pewter", "Bronze", "Teal", "Cyan", "Midnight", "Smoke", "Graphite", "Sand", "Topaz",
        "Sky", "Glacier", "Arctic", "Denim", "Ultramarine", "Lapis", "Periwinkle", "Cornflower", "Gunmetal", "Iron", "Chrome",
        "Zinc", "Aquamarine", "Turquoise", "Celeste", "Mercury", "Nickel", "Alabaster", "Chalk", "Ocean", "Storm", "Mist",
        "Dove", "Charcoal",
    };
    internal static readonly string[] PalaColourWords =
    {
        "Crimson", "Vermilion", "Scarlet", "Ember", "Amber", "Onyx", "Jade", "Ash", "Cardinal", "Ruby", "Rust", "Copper", "Ochre",
        "Maroon", "Olive", "Cinnabar", "Garnet", "Saffron", "Obsidian", "Emerald", "Coral", "Plum", "Magenta", "Lime",
        "Carmine", "Brick", "Russet", "Sienna", "Umber", "Mahogany", "Auburn", "Burgundy", "Claret", "Blood", "Flame",
        "Tangerine", "Khaki", "Moss", "Sage", "Pine", "Fern", "Terracotta", "Henna", "Paprika", "Mustard", "Brass", "Clay",
        "Cherry",
    };

    internal static readonly string[] PalaRegimentTypes =
    {
        "Liberation Guards Air Regiment", "Revolutionary Fighter Regiment", "People's Air Defence Regiment", "Partisan Air Brigade",
        "Red Banner Fighter Regiment",
        "Mountain Air Defence Regiment", "Popular Front Air Regiment", "Insurgent Fighter Group", "Workers' Air Regiment",
        "Free Primeva Guards Regiment", "Highland Interceptor Regiment", "Uprising Air Brigade", "Resistance Fighter Regiment",
        "Red Star Aviation Regiment", "Volunteer Air Regiment",
        "Proletarian Fighter Regiment", "Comrades' Air Brigade", "Solidarity Air Regiment", "Insurrection Fighter Group",
        "Liberation Army Air Regiment", "Barricade Guards Regiment", "Free Highlands Air Brigade", "Underground Air Group",
        "Popular Militia Air Regiment", "Martyrs' Guards Air Regiment", "Cantonal Air Defence Regiment",
        "Commune Fighter Regiment", "Partisan Interceptor Group", "People's Volunteer Fighter Brigade",
        "Red Banner Guards Air Brigade",
    };

    internal static readonly string[] BdfPlaces =
    {
        "the Boscali Coast", "the Capital", "the Northern Shield", "the Boscali Skies", "the Border", "the Western Reach", "the Harbour",
        "the Lowlands", "the Crown", "the Southern Approaches", "the Iron Bay", "the Old Republic", "the Lighthouse Coast",
        "the Grey Sound", "the Federation",
        "the Northern Isles", "the Eastern March", "the Crown Lands", "the Old Bastion", "the Boscali Strait",
        "the Southern Shore", "the King's Road", "the Fortress Coast", "the Harbour Lights", "the Silver Bay", "the Seawall",
        "the Great Estuary", "the Grey Fleet", "the Union", "the Blue Line",
    };
    internal static readonly string[] PalaPlaces =
    {
        "the Highlands", "Free Primeva", "the Mountain Front", "the Uprising", "the Red Dawn", "the High Passes", "the Long March",
        "the Valley of Ash", "the People", "the Burning Hills", "the Plateau", "the Free Cantons", "the Revolution", "the Pine Ridge",
        "the First Barricade",
        "the Snow Line", "the Partisan Trail", "the Iron Mines", "the Forest Camps", "the Last Village", "the Broken Chains",
        "the Hill Farms", "the Morning Star", "the Workers' Districts", "the Southern Cantons", "the Stone Bridge",
        "the Burned Fields", "the Fallen Comrades", "the Free Valleys", "the Eagle Pass",
    };

    internal static readonly Color[] BdfPalette =
    {
        new(0.20f, 0.42f, 0.80f), new(0.60f, 0.65f, 0.70f), new(0.85f, 0.85f, 0.88f), new(0.86f, 0.70f, 0.28f), new(0.30f, 0.62f, 0.92f),
    };
    internal static readonly Color[] PalaPalette =
    {
        new(0.78f, 0.16f, 0.14f), new(0.92f, 0.42f, 0.14f), new(0.42f, 0.48f, 0.26f), new(0.80f, 0.68f, 0.45f), new(0.30f, 0.30f, 0.34f),
    };

    /// <summary>Default radio lines by the aces' side. They mix with the generic pools in RandomNames.</summary>
    internal static readonly Dictionary<Side, Dictionary<string, string[]>> Lines = new()
    {
        [Side.BDF] = new()
        {
            ["awacs"] = new[]
            {
                "AWACS: Boscali Defense Force interceptors scrambling. That's {squadron}, their best. Heads up.",
                "AWACS: The BDF just put {squadron} in the air. They're vectoring on {target}.",
                "AWACS: New contacts from Boscali territory, flying tight. Ace markings: {designation}.",
            },
            ["intro"] = new[]
            {
                "This is Boscali airspace. You don't get to leave it.",
                "Defense Force pilots, weapons free. Bring them down.",
                "{squadron} to all BDF units: we have the intruder. Stay clear.",
            },
            ["allied"] = new[]
            {
                "BDF Command: {squadron} is airborne and moving to intercept {target}. Give them room.",
                "BDF Command: Scrambling {squadron}. {target} is theirs.",
            },
            ["defeated"] = new[]
            {
                "AWACS: {squadron} is gone. The Defense Force just lost its pride.",
                "AWACS: That's the end of {squadron}. Boscali will feel that one.",
            },
            ["withdraw"] = new[] { "{squadron}, return to base. Boscali needs us in one piece." },
            ["awacsCas"] = new[] { "AWACS: BDF attack aircraft heading for the front. That's {squadron}. Our ground forces are their target." },
            ["awacsStrike"] = new[] { "AWACS: Boscali strike package inbound on {objective}, with {squadron} leading. Intercept them." },
            ["introStrike"] = new[] { "Defense Force package, this is {squadron}. {objective} is the target. For Boscali." },
            ["alliedStrike"] = new[] { "BDF Command: {squadron} is cleared to strike {objective}. All units, support the package." },
            ["alliedSupport"] = new[] { "BDF Command: Enemy aces spotted. {squadron}, you are cleared to engage {target}." },
        },
        [Side.PALA] = new()
        {
            ["awacs"] = new[]
            {
                "AWACS: Liberation Front fighters inbound, low on the radar and fast. Ace markings: {squadron}.",
                "AWACS: PALA's {squadron} is hunting {target}. Watch your six.",
                "AWACS: Contacts out of Primeva. That's {designation}. They don't take prisoners.",
            },
            ["intro"] = new[]
            {
                "For the Front. {squadron}, engage.",
                "You've burned enough of Primeva. Now it's your turn.",
                "Every pilot in the Front knows your name. Let's see if you're worth it.",
            },
            ["allied"] = new[]
            {
                "Front Command: {squadron} has taken off. {target} won't see the morning.",
                "Front Command: All PALA units, {squadron} is engaging {target}. Stay out of their way.",
            },
            ["defeated"] = new[]
            {
                "AWACS: {squadron} is down. That'll hurt the Front.",
                "AWACS: The Liberation Front just lost {squadron}. Good kill.",
            },
            ["withdraw"] = new[] { "Fall back. The Front will need us tomorrow." },
            ["awacsCas"] = new[] { "AWACS: Liberation Front attack jets moving on the line. {squadron}. They want our ground forces." },
            ["awacsStrike"] = new[] { "AWACS: PALA strike group heading for {objective}. That's {squadron}. Stop them before they get there." },
            ["introStrike"] = new[] { "{squadron}, for the Front. {objective} burns today." },
            ["alliedStrike"] = new[] { "Front Command: {squadron} is striking {objective}. Comrades, keep their fighters busy." },
            ["alliedSupport"] = new[] { "Front Command: The enemy's aces are up. {squadron}, the Front is counting on you. Bring down {target}." },
        },
    };
}
