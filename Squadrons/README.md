# Making your own ace squadron

A squadron is one folder with a `squadron.json` in it, plus any pictures and music you want. Every field is optional:
anything you leave out is rolled at random when the squadron launches. You can start with just a name and add the
rest as you go.

## Quick start (five minutes)

1. Open the folder `BepInEx\config\NOAcesHigh\Squadrons` in your Nuclear Option folder. (In game: press **F1**, open
   **NO Aces High → 6. Squadrons**, click **Open folder**.)
2. Copy the `_Template` folder and rename the copy, for example to `Crimson-Talons`. Folders whose names start with `_`
   are ignored, which is how the template stays out of the game.
3. Open `Crimson-Talons\squadron.json` in a text editor (Notepad works) and change the values. Delete any line you do
   not want; leaving a field out means "pick one for me".
4. In game, click **Reload files** in the squadron menu. Your squadron appears in the list.
   - Problems are listed under it in **yellow**, with a suggestion when it looks like a typo.
   - A file the mod could not read at all is listed in **red** at the top, with the line number.
5. Click **Spawn** next to it to test it straight away (you need to be flying).

Squadrons with **In rotation** ticked can also turn up in random encounters (`HandmadeSquadronChance` decides how
often a handmade one is picked over a randomly generated one).

## A full example

```json
{
  "squadron": "Crimson Talons",
  "faction": "PALA",
  "title": "Wings of the Liberation",
  "unit": "7th Unit",
  "designation": "PALA 2nd Air Regiment",
  "naming": "regiment",
  "color": "#C8102E",
  "emblem": "emblem.png",
  "introStyle": "pw-boss",
  "introShots": "headon",
  "formation": "fingerfour",
  "tier": 3,
  "aircraft": ["Revoker", "Ifrit"],
  "members": [
    { "callsign": "Talon 1", "name": "Mira Vance", "lead": true },
    { "callsign": "Talon 2" },
    { "callsign": "Talon 3" },
    { "callsign": "Talon 4" }
  ],
  "lines": {
    "intro": ["{country} sends its regards, {target}."],
    "wingmanDown": ["{callsign}! Talons, close up!"]
  },
  "music": {
    "intro": "music/intro.ogg",
    "loop": "music/theme.ogg",
    "outro": "music/defeat.ogg"
  }
}
```

JSON is strict about punctuation: every value is in double quotes (except numbers, `true` and `false`), items are
separated by commas, and there is no comma after the last item in a list or block. If the menu shows the file in red,
the message gives the line where the mistake is (often a missing or extra comma just before it).

## Every field

| Field | What it does | Values |
| --- | --- | --- |
| `squadron` | The squadron's name. | Any text. Left out: a name is generated. |
| `faction` | Which side flies it. | `"BDF"` (Boscali Defense Force) or `"PALA"` (Primeva Armed Liberation Front). Left out: either side. |
| `title` | A nickname shown on the title card. | Any text, e.g. `"The Shade at Noon"`. |
| `unit` | Unit number shown after the name. | e.g. `"41st Unit"`. |
| `designation` | Parent organisation on the title card. | e.g. `"BDF 3rd Tactical Fighter Wing"`. |
| `naming` | The naming tradition used to fill in anything you left out. | `classic`, `team`, `unit`, `regiment`, `navy`, `mercenary`, `legion`, `guard`, `experimental`, `militia`, or `random` |
| `color` | Squadron colour (generated emblem, title card accents). | A hex code, e.g. `"#C9B26B"`, or `random` (a new colour every time they fly). |
| `emblem` | Your emblem artwork. | A `.png` or `.jpg` in the squadron folder, e.g. `"emblem.png"`; or a folder of numbered PNG frames for an animated emblem, e.g. `"emblem"` holding `0001.png`, `0002.png`... (WebP is not supported: save as PNG.) Backups work like aircraft: `"mine.png, fallback.png"` uses the first file that is there. |
| `emblemFps` | Frame rate of an animated emblem. | A number, default 12. |
| `emblemShape` | Shape of the generated emblem when you have no artwork. | `roundel`, `shield`, `pennant`, `arrowhead`, `wings`, `crescent`, `diamond`, `hexagon`, `delta`, `cross`, `sunburst`, `tab`, `bolt`, `spade`, `star`, `octagon`, `gear`, `chevron`, `laurel`, `skull`, `compass`, `banner`, `aviator`, `propeller`, `reticle`, `dagger`, `comet`, `anchor`, or `random`. All but `shield`, `pennant`, `arrowhead`, `wings`, `crescent`, `bolt`, `skull`, `propeller`, `dagger` and `anchor` carry one of sixteen centre motifs (star, compass star, chevrons, lightning, crossed swords, jet, crescent, ring, crown, flame, arrows, eye, propeller, crosshair, skull, four-point star), chosen by the squadron name. |
| `introStyle` | The title card. | `pw-boss`, `stamp`, `typewriter`, `caution`, `unit`, or `random` |
| `introShots` | The intro camera's shot list. | `classic`, `tails`, `headon`, `cockpit`, `lead`, `nose`, `distant`, `escort`, `silhouette`, `overhead`, or `random`. Entrances, where the aces fly a move for the camera: `bombburst` (three or more jets), `peeloff`, `vertical`, `mirror` (two-ships only: the pair converge head-on, the wingman rolls inverted over the lead, canopy to canopy, and they corkscrew one full turn round each other before running for the fight; bombers and other big jets get the peel-off instead). |
| `formation` | Formation on the way in (and when leaving). | `echelonright`, `echelonleft`, `vic`, `fingerfour`, `lineabreast`, `trail`, `diamond`, `box`, or `random` |
| `altitude` | How high they come in. Unset: the *EntryAltitude* setting decides. | `low` (over the terrain, harder for radar to find), `medium` (a little above their target), `high` (7 to 9.5 km), `random`, or a list to pick from. Helicopters always come in low. |
| `tier` | How good they are. | `1`, `2` or `3` (3 flies post-stall manoeuvres). |
| `aircraft` | The jet they fly, as a priority list: the first one installed is used, so later names are backups (`["Su-30VXN Gandiva", "Revoker"]` flies the modded jet when it is installed, the Revoker when it is not). | A list of names: the short name is enough (`"Revoker"`, `"Ifrit"`), the full name (`"FS-12 Revoker"`) also works, and so do modded aircraft names. Left out: any allowed airframe. If none is installed, the squadron does not fly. Helicopters work too (`"Chicane"`, `"Kukri"`): they come in close and low and fly close air support unless you set a `mission`. |
| `loadout` | Their weapons. | A loadout name (one of the jet's standard loadouts as the game's loadout menu shows it, or a preset you saved in the F1 loadout editor), or a loadout built station by station. See [Loadouts](#loadouts). Left out: the best air-to-air loadout. |
| `livery` | Their paint. | `{ "builtin": 2 }` (by number) or `{ "builtin": "name" }`, `{ "appdata": "folder" }` for a livery in your liveries folder, `{ "workshop": 123456 }` for a Steam Workshop livery (the number in its Workshop page address; subscribe to it first). Or a list, one per jet: `[ { "workshop": 3841481598 }, { "workshop": 3414171937 } ]`. Each jet wears the livery made for it (Workshop liveries say which jet they are for; add `"aircraft": "Revoker"` to an entry to say it yourself, which appdata liveries need). Members can have their own `livery`. Left out: a random one for their side, or one designed for them with *GeneratedLiveries* on (see `liveryStyle`). |
| `liveryStyle` | The scheme of a generated livery (with *GeneratedLiveries* on and no `livery` of their own). | `squadron`, `air-superiority`, `aggressor`, `splinter`, `blotch`, `digital`, `ace`, `bold-splinter`, `racer`, `split`, `boss`, `ceremonial`. Left out: picked by the squadron's name. |
| `generatedLivery` | Colours, emblem, numbers and more for a generated livery. | A block; see [Generated liveries](#generated-liveries). |
| `mission` | What they come to do. | `hunt` (hunt a pilot, the classic encounter), `cas` (close air support against the hunted side's forces near the fight), `strike` (the hunted side's objective nearest their way in: a base, its ships and buildings), `random`, or a list to pick from at each launch (`"hunt, strike"`). Left out: a ground mission at the *AttackMissionChance* setting when their jets can attack the ground, always one for bombers. See [Ground missions](#ground-missions). |
| `wingmen` | How freely the wingmen split off once the fight is on: after a pilot on an ace's tail, after the target's own wingmen (so the lead gets the target alone), or after a support aircraft nobody is guarding. At most half go, and a lead in trouble calls them back. | `pack` (never split), `free` (split readily). Left out: by tier (tier 1 sticks to the plan, tier 3 reads the fight). |
| `coordinated` | Fight as one: shared targets, and missiles from several jets timed to arrive together. For `hunt` missions; `wingmen` is then ignored. | `true` or left out |
| `members` | The pilots, 1 to 16 (more than 4 is fine), lead first. | See below. Left out: 2 to 4 generated pilots. |
| `lines` | What they say on the radio. | See below. |
| `music` | Their own music. | See below. |
| `voice` | Recorded radio lines. | See below. |
| `personality` | What kind of people they are on the radio. | One of the [personalities](#who-they-are), or a list to pick from per pilot. Left out: each pilot gets one that suits the squadron. |
| `conversations` | Exchanges between several pilots. | See [Conversations](#conversations). |
| `radio` | What their radio may do. | See [Keeping the mod's words out](#keeping-the-mods-words-out). |

**Left out or `random`?** A field you leave out follows the mod's settings (F1, NO Aces High), so you can set a
house style there for every squadron that does not choose. `"random"` ignores those settings and picks afresh among
every choice each time the squadron flies (for `introShots`, picked to suit how many of them are still flying).

**Several choices:** `naming`, `color`, `emblemShape`, `introStyle`, `introShots` and `formation` also take a list
separated by commas, and one entry is picked at random each time the squadron flies:
`"introShots": "headon, lead, distant"`, `"color": "#C9B26B, #8A1C1C"`. An entry may be `random`. A misspelt
entry is reported in the squadron menu; if it is picked, that flight uses your settings for that field instead.

### Members

```json
"members": [
  { "callsign": "Vesper 22", "name": "Arkady Ilyin", "lead": true },
  { "callsign": "Vesper 99", "skill": 2.5, "aircraft": ["Ifrit"] }
]
```

- Up to 16 members fly; any after the sixteenth are ignored. Big flights are a spectacle but a much harder fight. For a lone ace, keep just one entry:
  `"members": [ { "callsign": "Phantom", "name": "The One", "lead": true } ]` (a lone ace does not fly a formation).

- `callsign` is what shows on the radio.
- `name` is the pilot's name (the title card can feature the lead).
- `lead` marks the leader. Exactly one member should have it.
- `skill` overrides that pilot's skill. Leave it out to use the tier's value (1.5, 2 or 2.5).
- `aircraft` gives that pilot its own jet, as a priority list like the squadron's (backups after the first). Leave it
  out to fly the squadron's. A mixed flight is fine: the formation lead flies at cruise so slower jets keep up.
- `loadout` gives that pilot its own weapons, written like the squadron's [`loadout`](#loadouts). Leave it out to
  use the squadron's.
- `livery` gives that pilot its own paint, written like the squadron's `livery` (one, or a list with one per jet).
  Leave it out to use the squadron's.
- `number` is the number on that pilot's aircraft in a generated livery. Leave it out to take it from the callsign or the roster.
- `role` sets that pilot's part on a ground mission: `fighter`, `escort`, `cas`, `sead` (radar hunter; `wild weasel`
  works too) or `strike` (`bomber` works too). Leave it out to let the jet, its loadouts and the mission decide.
- `personality`, `lines` and `voice` give that pilot a character, words and recordings of their own: see
  [Who they are](#who-they-are).

### Ground missions

On a `cas` or `strike` mission the flight is a package, each pilot with a role:

- **Radar hunters** (`sead`) carry anti-radiation missiles and jammers. They go for air-defence radars that are switched
  on, the ones on the way in first, from as far out as their missiles reach, then turn off and drop low.
- **Close air support** (`cas`) carries guns, rockets, short-range missiles and bombs. It works the area of the fight:
  first what is fighting its own side's troops, then the guns and SAMs that can shoot back.
- **Strikers** (`strike`) carry stand-off missiles and bombs for the objective: ships, buildings and valuable units,
  air defences in their way first. Bombers (Darkreach, Trident) are always strikers.
- **Escorts** (`escort`) fly above and behind the attackers. They turn on any of your aircraft that comes within 15 km
  of one, and hunt you like a fighter once the attackers are gone.

Attackers leave once their ground weapons are spent. Without a `role`, the lead attacks, one wingman hunts radars
when a jet can carry anti-radiation missiles (three or more pilots), and a fighter-capable wingman escorts. Each
pilot gets the standard loadout that best suits its role (never a nuclear one) unless you give it a `loadout`.

```json
"mission": "strike",
"aircraft": ["Alkyon"],
"members": [
  { "callsign": "Hammer 1", "lead": true },
  { "callsign": "Hammer 2", "role": "sead" },
  { "callsign": "Hammer 3" },
  { "callsign": "Hammer 4", "role": "escort", "loadout": "Missile Truck" }
]
```

### Squadrons built around one aircraft

Mark one member `"vital": true` and the squadron is there for that aircraft.

- Shoot it down and the squadron is beaten, however many of the others are left. Once it has dropped its bombs, or has
  found nothing left to bomb for a minute, everyone goes home.
- It flies to its objective high (4 to 8 km) and straight, and takes its bombs to an airbase.
- The others stay around it. They take on aircraft that come close to it and return when those leave. `"post"` says
  where each flies: `"close"` (on its wings, up to 14 km from it), `"ahead"` (9 km in front, up to 25 km) or
  `"behind"` (back and above, up to 8 km; right for jammers). Without one, radar hunters fly behind and the rest close.
- Give it `"mission": "strike"`, a `loadout` with bombs and `"role": "strike"`. Every member can have its own `aircraft`.

```json
"mission": "strike",
"altitude": "high",
"aircraft": ["Darkreach"],
"members": [
  { "callsign": "Anvil", "lead": true, "vital": true, "role": "strike" },
  { "callsign": "Shield 1", "aircraft": ["Revoker"], "role": "escort", "post": "ahead" },
  { "callsign": "Shield 2", "aircraft": ["Ifrit"], "role": "escort", "post": "behind" }
]
```

A member can bring something different each time. Give it `"packages"` instead of a `loadout`: a list of loadouts with
names. One that fits is picked per flight, never the same one twice running. `"needs": "airbase"` keeps a package for
missions where the other side has an airbase.

```json
"packages": [
  { "name": "Heavy", "needs": "airbase", "loadout": "My Bomb Preset" },
  { "name": "Light", "loadout": "default" }
]
```

Such a squadron always comes with every member: the setting *MaxAcesPerSquadron* does not apply to it.

### Radio lines

Give any of these keys a list of lines; one is picked at random each time, and one that has not been said yet goes
first. A key you give replaces the built-in lines for that moment; keys you leave out use the built-in ones.

Plain lists like this are all you need. Everything after the placeholders below is optional.

| Key | When it is said |
| --- | --- |
| `awacs` | Your side's AWACS warns that the squadron is coming. |
| `allied` | The squadron's own command announces the launch (heard by their side). |
| `intro` | The lead's opening line after the intro. |
| `break` | The flight breaks formation to engage. |
| `snap` | An ace takes a quick shot. |
| `parthian` | An ace fires mid-manoeuvre or over its shoulder. |
| `evade` | An ace dodges a missile. |
| `overshoot` | Someone overshoots an ace. |
| `cover` | An ace comes to help a wingman with someone on its tail. |
| `pincer` | Two aces split to squeeze a target. |
| `intercept` | An ace shoots down an incoming missile. |
| `dark` | The flight switches its radars off. |
| `salvo` | A coordinated squadron fires together at one target. |
| `winchester` | An ace is out of weapons and leaves. |
| `bingo` | An ace is low on fuel and leaves. |
| `splash` | An ace shoots down the hunted pilot or someone flying with them. |
| `aceKill` | An ace shoots down an ace of the rival squadron. |
| `duel` | A squadron's lead reacts when the other side's aces show up. |
| `lowIngress` | An attacker drops low to get under air defences. |
| `hold` | An attacker waits outside a SAM's reach for the radar hunters. |
| `rifle` | A stand-off weapon is launched at a ground target. |
| `magnum` | A radar hunter launches an anti-radiation missile. |
| `escort` | An escort turns on a fighter going for the attackers. |
| `split` | A wingman splits off after someone else (`splitThreat` when it goes for someone on a squadmate's tail). |
| `rejoin` | A split-off wingman comes back to the flight. |
| `groundKill` | An attacker destroys something on the ground. |
| `radarKill` | A radar or SAM site is destroyed. |
| `shipKill` | A ship is destroyed. |
| `wingmanDown` | A wingman is shot down. |
| `leadDown` | The lead is shot down. |
| `firstLoss` | The first loss of a squadron of three or more. |
| `halfStrength` | Half of a squadron of four or more is gone. |
| `severalDown` | Two or more are lost at about the same time. |
| `lastTwo` | Two are left, of four or more. |
| `lastMan` | One is left, of three or more. |
| `newLead` | The next pilot takes command after the lead is lost. |
| `memberDamaged` | An ace has been hit and flies on. |
| `memberSaved` | An ace is rid of someone on their tail, with a squadmate's help. |
| `failedAttack` | Four or more of their missiles in a row have missed. |
| `extendedFight` | The fight has lasted five minutes. |
| `playerDamaged` | The hunted pilot has been hit. |
| `playerMultiKill` | The same pilot shot down two of them within half a minute. |
| `playerGunsKill` | One of them was shot down with guns. |
| `playerDisappeared` | The hunted pilot has been off their scopes for a while (`playerReacquired`: back on them). |
| `playerEjected` | The hunted pilot has ejected. |
| `reinforcementArrival` | AWACS: another squadron joins one that is already up. |
| `rivalWithdraw` | The rival squadron has left (`rivalDefeated`: has been shot down). |
| `objectiveLost` | What a ground mission was after is destroyed. |
| `baseLost` | Their side has lost an airbase (`carrierLost`: a carrier). |
| `nuclearDetonation` | A nuclear weapon goes off within 40 km. |
| `vitalDown` | The aircraft marked `vital` is shot down (instead of `leadDown`). |
| `vitalArrived` | The aircraft marked `vital` is 15 km from its objective. |
| `defeated` | The whole squadron is shot down, or its `vital` aircraft is. |
| `withdraw` | The squadron gives up and leaves. |
| `chatterIngress` | Banter on the way in, now and then, with nothing in particular happening. |
| `chatterFight` | Banter during the fight, now and then. The last one of a flight only makes small talk that was written with `conditions` (say `"lastSurvivor": true`). |
| `chatter` | Banter for both, used when a squadron has no list of its own for that part. How often: settings, *8. Sound* (`AmbientChatter`, `ChatterMinSeconds`, `ChatterMaxSeconds`, `ChatterChance`). |

A loss gets **one** call, however many of these keys it fits, and losses at about the same moment share it. The most
telling one with lines of your own is used, in this order: `vitalDown`, `lastMan`, `leadDown`, `lastTwo`, `severalDown`,
`halfStrength`, `firstLoss`, `wingmanDown`. So `wingmanDown` and `leadDown` are enough if you don't want to write the others.

**Lines for the situation.** Any key can also be written for one situation by adding an ending, and that version is
used first when it fits:

| Ending | When |
| --- | --- |
| `Helo` | A helicopter flight (`introHelo`, `chatterFightHelo`). |
| `Support` | A friendly flight sent to fight the other side's aces, heard by its own side (`alliedSupport`, `duelSupport`). |
| `Cas` | Close air support at the front (`awacsCas`, `introCas`). |
| `Strike` | A strike on a base or a fleet (`awacsStrike`, `introStrike`). |
| `Ground` | Either ground mission (`winchesterGround`, `chatterFightGround`). |
| `Grudge` | The squadron has fought this side before and lost pilots to it (`introGrudge`, `awacsGrudge`). |
| `Rematch` | The squadron has fought this side before (`introRematch`, `awacsRematch`). |

The order is `Grudge`, then `Rematch`, then `Helo`, then `Support`, then `Cas` / `Strike`, then `Ground`, then the plain key. The mod has built-in
lines for these situations, and they come before your plain key, so on a strike your squadron doesn't say its
"you're the one I'm after" intro. To keep your own voice there, give `introStrike` (and the others you care about)
lines of your own.

These words in a line are filled in when it is said:

| Placeholder | Becomes |
| --- | --- |
| `{squadron}` | The squadron's name. |
| `{title}` | The squadron's title. |
| `{unit}` | The squadron's unit. |
| `{designation}` | The squadron's designation (its name if there is none). |
| `{callsign}` | The speaker's callsign, or in the lines about a loss the pilot who went down (in `leadDown` it is the speaker). |
| `{self}` | The speaker's callsign, always. |
| `{lead}` | The callsign of whoever leads now. |
| `{alive}`, `{losses}` | How many of them still fly, and how many were shot down, in words ("three"). |
| `{pilot}` | The speaker's name. |
| `{target}` | The pilot being hunted (for a friendly flight sent against aces: the hostile squadron). |
| `{objective}` | A ground mission's target: an airbase's name, "the fleet (ship)", or "the fight". |
| `{rival}` | The other ace squadron in a squadron-against-squadron fight. |
| `{fallen}` | A pilot the squadron lost the last time it fought this side (grudge lines). |
| `{meetings}` | Which meeting this is: 2 for the second time it has fought this side. |
| `{faction}` | The squadron's side, short (BDF, PALA). |
| `{factionLong}` | The squadron's side, in full. |
| `{country}` | The squadron's country (Boscali, Primeva). |
| `{foe}` | The hunted side, short. |
| `{foeLong}` | The hunted side, in full. |

### Lines with conditions

A line can also be written as an object, with `text` and anything else it needs. Mix them freely with plain ones:

```json
"evade": [
  "Clear.",
  { "text": "Getting predictable.", "weight": 2, "conditions": { "missilesEvadedMin": 3, "confidenceMin": 0.7 } },
  { "id": "evade_last", "text": "I can't keep doing this!", "conditions": { "aliveMax": 2, "stressMin": 0.7 }, "cooldown": 45 }
]
```

| Field | What it does |
| --- | --- |
| `text` | The line. |
| `conditions` | All of them must hold, or the line is not used. |
| `weight` | How often it is picked compared with the others (1). A line with conditions that hold is already preferred a little. |
| `cooldown` | Seconds before the squadron says it again. |
| `id` | A name of its own, for its [recording](#voice-lines). Use each only once. |
| `voice` | Its recording, right here. |

**Numbers** can be written three ways: `"alive": 2` (exactly two), `"aliveMin": 2`, `"aliveMax": 4`.

| Number | What it is |
| --- | --- |
| `alive`, `strength`, `losses` | Pilots still in the fight, how many launched, how many were shot down. |
| `elapsed` | Seconds since they launched. |
| `meetings` | Earlier meetings with this side. |
| `tier` | The squadron's tier. |
| `missilesEvaded`, `kills` | What the speaker has done in this fight. |
| `squadronEvaded`, `squadronKills`, `missedShots` | What all of them have done; `missedShots` counts misses in a row. |
| `confidence`, `stress`, `anger`, `cohesion`, `respect` | The speaker's mood, 0 to 1 (see [Who they are](#who-they-are)). |
| `composure`, `verbosity` | The speaker's traits, 0 to 1. |

**True or false:**

| Condition | True when |
| --- | --- |
| `isLead`, `originalLead` | The speaker leads now; the speaker is the lead they launched with. |
| `leadLost` | The lead they launched with has been shot down. |
| `lastSurvivor` | The speaker is the only one left (never true for a lone ace). |
| `met`, `grudge` | They have fought this side before; they lost a pilot to it. |
| `support` | A friendly flight sent against hostile aces. |
| `rivalUp` | The other ace squadron is still up. |
| `formation` | They are still in formation on the way in. |
| `ejected` | The pilot the line is about got out. (`false` when they did not, as far as anyone saw.) |
| `targetFlying`, `targetDamaged` | About the hunted pilot. |

**Words** match any one of a list, and `"!Wolf 2"` means "not Wolf 2":

| Condition | What it is compared with |
| --- | --- |
| `speaker`, `subject` | The callsign of the speaker; of the pilot the line is about. |
| `flying`, `lost` | Callsigns still in the fight; shot down. Use `"flying": "Wolf 3"` on a line that talks to Wolf 3. |
| `personality` | The speaker's personality. |
| `role` | `lead` or `wingman`, or the job on a ground mission: `fighter`, `escort`, `cas`, `sead`, `strike`. |
| `mission` | `hunt`, `cas` or `strike`. |
| `aircraft` | The speaker's aircraft, or part of its name. |
| `faction` | `BDF` or `PALA`. |
| `rival` | The other ace squadron's name. |
| `lastOutcome` | How the last meeting ended: `withdraw` (they left), `escaped` (you did) or `defeated`. |
| `target` | The hunted pilot's name. |

A mistake in one line is reported in the squadron menu and only that line is left out.

### Who they are

Every pilot has a personality. It decides how much they talk, who speaks up about what, and how the fight gets to them.
It never changes how they fly. Give the whole squadron one, or each pilot their own:

```json
{
  "callsign": "Wolf 2",
  "name": "Anya Sokolova",
  "personality": "protective",
  "composure": 0.85,
  "verbosity": 0.65,
  "lines": {
    "evade": [ { "text": "Still here, Viktor.", "conditions": { "flying": "Wolf 1" } }, "Clean." ],
    "leadDown": [ "Viktor?!", "Wolf One, answer me!" ]
  }
}
```

| Personality | |
| --- | --- |
| `professional` | Short, clear, by the book. |
| `cocky` | Sure of themselves, and says so. |
| `nervous` | Good enough to be here, not sure of it. |
| `veteran` | Has seen all of it before. |
| `aggressive` | Here to win, now. |
| `protective` | Counts the others before anything else. |
| `sardonic` | Dry about everything, this included. |
| `fanatical` | Believes in it. |
| `analytical` | Treats it as a problem to be solved. |
| `taciturn` | Says as little as will do. |
| `autonomous` | A machine: no moods, and none of the mod's lines written for people. |

- The traits `verbosity`, `composure`, `confidence`, `aggression`, `empathy`, `discipline`, `taunting` and
  `sensitivity` (0 to 1) come with the personality; write one next to it to change it.
- A pilot's own `lines` work like the squadron's and are used first; once they have been said, the squadron's join in. A pilot with lines of their own for a loss is the
  likeliest to speak up about it.
- **Moods** start from the personality and move with the fight: losses bring stress and anger, kills and dodged missiles
  confidence, missed shots doubt and respect. Quiet minutes calm them. Use them as conditions, or ignore them.
- A pilot keeps the same personality every time the squadron comes back.

### Conversations

Several pilots can talk to each other. Put exchanges under the key of the moment they belong to:

```json
"conversations": {
  "chatterIngress": [
    {
      "id": "gun_camera",
      "conditions": { "aliveMin": 3 },
      "roles": { "rookie": "wingman", "veteran": "otherWingman" },
      "turns": [
        { "speaker": "rookie", "text": "Anybody actually seen {target} fly?" },
        { "speaker": "veteran", "delay": 1.8, "text": "I saw the gun camera footage." },
        { "speaker": "rookie", "delay": 1.2, "text": "And?" },
        { "speaker": "veteran", "delay": 2.4, "text": "Keep your speed up." }
      ],
      "onSpeakerLost": [
        { "speaker": "rookie", "text": "...Two?" },
        { "speaker": "lead", "text": "Break! BREAK!" }
      ],
      "onCombatStarted": [ { "speaker": "lead", "text": "You're about to find out." } ]
    }
  ]
}
```

- `turns`: up to 12. `delay` is the pause in seconds after the turn before has finished (its recording, or the time it takes to read).
- `roles` give the speakers names; each is cast once, at the start, and keeps the part to the end. A turn's `speaker` can also name one directly:

| Speaker | Who |
| --- | --- |
| `lead`, `originalLead` | Whoever leads now; only the lead they launched with. |
| `wingman`, `otherWingman` | Any wingman; another one. |
| `anyone` | Any pilot not yet in the conversation. |
| `eventActor`, `eventTarget` | Who did what set this off; the pilot it happened to. |
| `Wolf 2`, `member:2` | One pilot, by callsign or by place in the list. |
| `AWACS`, `North Control`, `Wing Command` | A controller: any name that ends in *Control* or *Command*. |

- A conversation is only held when every part can be cast, once per flight unless it says `"oncePerEncounter": false`.
  `weight` and `conditions` work as they do for lines; a turn whose own `conditions` do not hold is skipped.
- One under `chatterIngress`, `chatterFight` or `chatter` comes up now and then (the `ConversationChance` setting). One under any
  other key is held whenever it fits, instead of a line.
- **They get interrupted.** A more important call can come between two turns. When a pilot in it is lost, the rest is not said: the squadron says
  `onSpeakerLost` instead (or `onLeadLost`, if you wrote one and it was the lead), and that takes the place of the usual call about the loss. `onCombatStarted` is for talk on
  the way in when the fight begins, `onInterrupted` for anything else. All four are optional, up to 4 turns each.

### Keeping the mod's words out

The mod fills in for what you leave out. If your squadron should only ever use your words, say so:

```json
"radio": { "fallback": false }
```

| Field | `false` means |
| --- | --- |
| `fallback` | None of the mod's lines for its pilots. A moment you have no line for passes in silence. AWACS and command still speak. |
| `personalityLines` | None of the mod's lines for a personality. |
| `conversations` | None of the mod's conversations (they are only used by squadrons without small talk of their own anyway). |
| `ambient` | No small talk at all. |
| `emotions` | Their mood never changes. |

A squadron with 12 or more keys of its own is taken to have a voice already: the mod still fills the older keys it leaves out, as it always did, but
stays quiet about the newer events (from `firstLoss` on in the table above) and does not use personality lines unless you write a `personality`. `"fallback": true` lets them in.

**Trying it out.** *ACES* on the main menu, page *Radio*: pick your squadron, set off any event or conversation and shoot its pilots down on
paper. Tick *Show moods, waiting lines and how each line was chosen* to see why a line was picked and others were not. *Reload files* picks up your edits. For a look at the real radio in flight, turn on
`RadioWindow` (F1, *9. Experimental and testing*).

## Loadouts

`loadout` takes one of two things.

**A name.** One of the jet's standard loadouts, exactly as the game's loadout menu shows it, or a preset you saved
in the loadout editor (F1 → NO Aces High → *5. Airframes → Loadouts*):

```json
"loadout": "Air Superiority"
```

**A loadout built by station.** Name the weapon for each station you care about:

```json
"loadout": {
  "base": "Air Superiority",
  "fuel": 0.8,
  "stations": {
    "Outer Pylons": "AAM-36 Scimitar",
    "Inner Pylons": "AAM-29 Scythe",
    "Centerline": "empty"
  }
}
```

- `stations`: each key is a station, by the name the loadout editor shows or by its number (`"1"` is the first).
  Each value is a weapon, by its name in the game (full or short), or `"empty"`.
- `base` (optional): a loadout to start from. Stations you don't list keep its weapons. Without a base, every
  station you don't list gets the best air-to-air weapon it can carry.
- `fuel` (optional): 0 to 1. Left out: the base loadout's, otherwise the jet's default.
- If a station blocks another (a centreline tank over two inner pylons, say), the blocked one is left empty.

Station names and weapons differ from jet to jet. The easy way to get them right is the loadout editor: pick the
jet, copy a standard loadout into your presets, change it, then press **Copy as squadron JSON** and paste the result
into your file. The squadron menu checks a loadout against the squadron's first installed jet and says which
station or weapon it doesn't recognise. A loadout that doesn't fit the jet actually flown (a backup jet, say) is
reported in the log, and the aces pick their own.

A member can have its own `loadout`, written the same way.

## Music

Music plays only for the side being hunted, at the game's music volume. There are five slots:

| Slot | When it plays |
| --- | --- |
| `intro` | As the squadron is called in. The intro cutscene and title card wait for it to finish (settings: `IntroWaitsForMusic`, capped by `MaxIntroMusicWait`), so keep it short: about 5-20 seconds. |
| `cutscene` | During the intro cutscene itself. Optional: without it, the intro track carries on. |
| `loop` | The fight. Loops until the squadron is beaten or leaves, so a track that loops cleanly sounds best. |
| `outro` | The squadron is beaten. |
| `escape` | The squadron withdrew. Falls back to `outro`. |

Files can be `.ogg`, `.wav` or `.mp3`. There are three places to put them, used in this order for each slot:

1. **This squadron only.** Put the files in the squadron's folder (a `music` subfolder keeps things tidy) and list them
   in `squadron.json`; the paths are relative to the squadron folder:
   ```json
   "music": { "intro": "music/intro.ogg", "loop": "music/theme.ogg", "outro": "music/defeat.ogg" }
   ```
   **One file for everything.** If your music is a single track (a soundtrack with an intro, a loop section and an
   ending), name it once as `"file"` and give each slot the part of it to play, as `start-end` in minutes:seconds:
   ```json
   "music": {
     "file": "music/soundtrack.ogg",
     "intro": "0:00-0:18",
     "loop": "0:18-2:45",
     "outro": "2:45-3:10"
   }
   ```
   Times can have decimals (`1:02.5`) or be plain seconds (`62.5-100`). Leave the end off (`"2:45-"`) to play to the
   end of the file. A slot can still be its own file, or a part of another file: `"escape": "music/other.ogg@1:02-1:40"`.
   For a seamless loop, cut the `loop` part exactly on the beat where the music repeats.
2. **Every squadron of one side.** Drop files named after the slot (`intro.ogg`, `loop.ogg`...) into
   `BepInEx\config\NOAcesHigh\Music\BDF` or `...\Music\PALA`.
3. **Every squadron.** Drop files named after the slot into `BepInEx\config\NOAcesHigh\Music`.

A slot with no file anywhere is silent and the game's own music carries on. The squadron menu's **Music folder**
button opens the music folder.

Music is streamed from the file as it plays, so a long soundtrack costs nothing to load: no hitch when the squadron
launches, however big the file.

## Voice lines

Recorded radio lines work like music. Put the recordings in a `lines` folder in the squadron's folder and point each
[radio line](#radio-lines) at its recording in a `voice` block. Each key takes a list in the **same order as that
key's text lines**, so the first recording goes with the first line, and so on. The text still shows as a subtitle
(unless subtitles are off in *7. HUD*), and the recording plays with it.

```json
"lines": {
  "intro": [ "I want to understand the enemy.", "Show me how you fly." ],
  "evade": [ "Too slow." ]
},
"voice": {
  "intro": [ "intro1.ogg", "intro2.ogg" ],
  "evade": [ "evade.ogg" ]
}
```

**One file for everything.** As with music, name one recording as `"file"` and give each line the part of it to
play:

```json
"voice": {
  "file": "lines/all-lines.ogg",
  "intro": [ "0:00-0:03.2", "0:04-0:06" ],
  "evade": [ "0:07-0:08" ]
}
```

- Paths are looked up in the squadron folder, then in its `lines` folder, so `"intro1.ogg"` and
  `"lines/intro1.ogg"` both work.
- A line without a recording is fine. Put `null` in its place to skip it: `[ null, "intro2.ogg" ]`.
- Lines play one at a time: one that comes up while another is playing waits its turn, a much more important one cuts it
  off, and one that has waited too long is dropped.
- **By name instead of by place.** Lists go by the order of the lines, so moving a line moves its recording. A line with an `id` can be
  named instead: `"byId": { "evade_last": "evade3.ogg" }`. Or write `"voice": "evade3.ogg"` in the line itself; that is how a conversation's turns get theirs.
- **A voice per pilot.** A member can have a `voice` block too. It goes with that pilot's own lines for a key if they have any, otherwise with the squadron's lines, in that pilot's voice.
- Settings in *8. Sound*: `VoiceLines` (on/off), `VoiceVolume`, and `VoiceRadioFilter` (on by default: thin and
  slightly crunchy, like a radio; turn it off if your recordings already sound like one).
- In multiplayer, players hear the recordings if they have the same squadron installed.
- A recording that cannot be found is reported in the squadron menu.

## Generated liveries

With **4. Squadrons → GeneratedLiveries** on (it is, unless you turn it off), a squadron without a `livery` of its own is painted in game: a scheme in its
`color`, its emblem where it is seen best (the fins, on most aircraft), a number on each nose, and something that sets the leader apart. It works on any aircraft, those
from other mods included. The mod looks at the shape of the aircraft and picks smooth, visible skin for each mark; where
there is none, it leaves the mark out. Every player sees the same paint.

You need to write nothing. Name a `liveryStyle` to choose the scheme, or add a `generatedLivery` block to say more. Every
field is optional:

```json
"generatedLivery": {
  "style": "splinter",
  "palette": { "primary": "#8A96A3", "secondary": "#3E4954", "accent": "#DCE6EE" },
  "emblem": { "placement": "auto", "treatment": "auto", "orientation": "identical", "facing": "right", "sides": "both", "scale": 1.0 },
  "numbers": { "enabled": true, "placement": "auto", "format": "00", "start": 1 },
  "callsigns": false,
  "leaderMarkings": { "style": "rudder" },
  "trim": ["finBands", "antiGlare"],
  "serials": false,
  "personalMarks": false,
  "individualVariation": 0.15,
  "seed": 1234
}
```

| Field | What it does | Values (default first) |
|---|---|---|
| `style` | The scheme. Goes before `liveryStyle`. | Left out or `random`: picked by the squadron's name. Else one from the list below. |
| `palette` | Your own colours. `primary` is the main one, `secondary` the underside (on camouflage: the second colour), `accent` the trim. | From the style and the squadron's `color`. Hex codes such as `"#8A96A3"`. |
| `palette.underside`, `palette.accent2`, `palette.camouflage` | The underside, the second trim colour, and the two or three tones of a camouflage as a list. They go before `primary` and `secondary`. | From the style |
| `trim` | Which extras are painted, as a list. | From the style. `finColour`, `finBands`, `rudder`, `wingtips`, `noseBand`, `noseCone`, `spine`, `chevrons`, `antiGlare`, `tailBand`, `sideStripe`, or `none` |
| `emblem.placement` | Where the emblem goes. A list is tried in order. | `auto` (the fins if they are large enough, else wherever most of it is seen), `stabilizers`, `fuselage`, `nose`, `wings`, `none` |
| `emblem.treatment` | How it is drawn. | `auto` (as it is, with an outline if it would not stand out), `fullColor`, `subdued` (two tones of the paint under it), `contrast` (always outlined) |
| `emblem.orientation` | How the picture lies on the two sides. | `auto` (a crest made by the mod faces the nose, a picture stays as it is), `identical` (the same on both sides; the only safe one for lettering), `mirrored` (turned round on the right side), `forward` (always looks toward the nose) |
| `emblem.facing` | Which way your picture looks as it is drawn, for `forward`. With several pictures, one answer each: `{ "wolf.png": "left", "hawk.png": "right" }`; `"other"` covers the rest. | `right`, `left` |
| `emblem.sides` | On which side. | `both`, `left`, `right` |
| `emblem.scale` | Size, times the usual. | `1.0`, from 0.4 to 1.6 |
| `emblem.design` | A crest put together by the mod, instead of `emblemShape`. An `emblem.png` goes before it. | One of 56 figures (listed under this table), a field (`open`, `disc`, `triangle`, `shield`, `slab`), a frame (`plain`, `line`, `border`) and a device (`bare`, `star`, `bars`, `dots`, `crescent`, `chevron`), such as `"wolf, triangle, line, star"` |
| `emblem.colours` | Its colours. | `lightOnColour`, `colourOnDark`, `darkOnLight`, `lightOnDark` |
| `numbers.enabled` | A number for each pilot. | `true` |
| `numbers.placement` | As for the emblem. | `auto` (nose, then the sides, then the wings) |
| `numbers.format` | One `0` for each digit; other characters are kept. | `"00"`; `"A-000"` gives A-007 |
| `numbers.start` | Number them from here, in the order of `members`. | Left out: the number in the callsign ("Wolf 2", "Copper IV", "Cathedral Three"), or a free one |
| `numbers.convention` | How pilots without a number in their callsign are counted. | `auto` (in the order of `members`), `sequence` (01, 02, 03), `flights` (21, 22, 31, 32), `scattered` |
| `callsigns` | The callsign beside the number. | `false` |
| `serials`, `personalMarks` | A small serial on the body; a small figure of the pilot's own by the cockpit. | `false` for a squadron with written pilots |
| `leaderMarkings.style` | The leader's mark. Its colour is chosen to stand out. | `auto` (from the style), `goldFinCap`, `finCap`, `band`, `rudder`, `spine`, `wingtips`, `tailBand`, `number` (light and dark swapped), `none`. What needs a fin goes round the tail on an aircraft without one. |
| `individualVariation` | How much the shine differs from one aircraft to the next. | `0.15`, from 0 to 1 |
| `seed` | Another number gives another version of the same style. | From the squadron's name |
| `seeds` | The same for one part only: `palette`, `pattern`, `trim`, `crest`, `crestColours`, `numbers`. | `seed` |

The figures of `emblem.design`:

| Family | Figures |
|---|---|
| Plain | `wolf`, `crown`, `serpent`, `eclipse`, `raptor`, `trident`, `moth`, `lantern` |
| Wolves | `fenrir`, `mooncall`, `redhunt`, `warg` |
| Royalty | `regent`, `interregnum`, `paladin`, `heir` |
| Serpents | `ouroboros`, `adder`, `leviathan`, `basilisk` |
| Celestial | `totality`, `occult`, `perihelion`, `fallingstar` |
| Raptors | `firebird`, `osprey`, `strix`, `corvid` |
| Maritime | `riptide`, `keelhaul`, `abyss`, `breach` |
| Insects | `deathwatch`, `glasswing`, `luna`, `vespa` |
| Vigil | `votive`, `beacon`, `vespers`, `reliquary` |
| Martial | `joust`, `armistice`, `breachguard`, `longbow` |
| Mortality | `hourglass`, `requiem`, `gallows`, `briar` |
| Abstract | `redshift`, `parallax`, `northbound`, `blackout` |
| Beasts | `jackal`, `hart`, `foxglove`, `manta` |

The easiest way to write this block is to make the look on the [Liveries page](#the-liveries-page) and press *Copy*.

| Family (of 100) | Styles |
|---|---|
| `conventional` (25) | `squadron` colour on the fins and round the nose; `air-superiority` two greys, small markings; `service` one unit stripe; `plain` bare paint and a larger crest |
| `camouflage` (20) | `splinter`, `blotch`, `digital`, `striped` (wavering bands), `disruptive` (two tones, very large shapes) |
| `low-visibility` (15) | `low-visibility` close greys and a tonal crest; `night` almost black, pale markings |
| `aggressor` (12) | `aggressor` large angular shapes; `bold-splinter` in the squadron's colours |
| `colours` (10) | `ace` near black with bright fins, tips and nose band; `split` colour above, dark below; `spearhead` one broad chevron; `vanguard` a coloured forward third |
| `field-modified` (8) | `field-modified` a shared scheme with replacement panels, different on every aircraft |
| `ceremonial` (6) | `racer` white with stripes and chevrons; `ceremonial` polished white, thin trim |
| `exceptional` (4) | `boss` dark colour, gold and black; `one-wing`; `underside` quiet above, bright below; `diagonal`; `sweep` |

The setting **LiveryMix** changes the shares: `camouflage 40, exceptional 0`. How tough a squadron is plays no part.

Good to know:

- **Your own paint always wins.** A pilot's or squadron's `livery` is never painted over. With a `generatedLivery` block as
  well, the mod paints only what your liveries leave open: aircraft you gave none, and Workshop liveries that are not installed.
- **Who decides, first to last:** a `livery` in the file; a look you saved on the Liveries page; what a returning rival wore; the
  file's `generatedLivery` and `liveryStyle`; the squadron's name. In multiplayer the host's looks go for everyone.
- **Rivals keep their paint.** A made-up squadron you have met comes back in the same colours, with the same crest and the same
  numbers on the pilots who lived, whatever it flies. A new leader in mid-fight is not repainted.
- **Some looks need a certain aircraft.** Where both wings share one piece of texture, `one-wing` and `diagonal` become a chevron.
- **The emblem** may be wide, tall, and have empty space round it: only what shows is measured, and it is never stretched.
- **Aircraft whose paint cannot be changed** (some from other mods) get the emblem and the leader's fin tips only. They
  usually have a number painted on; name a `numbers.placement` to add yours all the same.
- **Far away** the game draws simplified aircraft in plain colours, without liveries of any kind.
- The first time an aircraft type is painted its shape is read, which takes a few seconds in the background. It is
  then kept in `BepInEx\cache\NOAcesHigh`. An introduction waits up to five seconds for the paint.

### The Liveries page

**Aces → Liveries** on the main menu shows any squadron on any aircraft you have, one pilot or the whole flight, next to the
original paint and to what the mod takes each part for. Squadrons from files, made-up ones and those you have met are all there.

- **The look.** Colours, pattern, trim, crest, the crest's colours and numbers can each be locked, or rolled again without
  touching the rest. *Dice* shows the number behind the last roll; the same number with the same locks gives the same look.
  Nothing is kept until you press *Save this look for …*: then that squadron flies like this on every aircraft. *Forget saved look*
  takes it back. *Copy* gives you the block for a squadron file.
- **Marks.** Pick one to see why it is where it is, and to move, turn or resize it. *Save this place* keeps the place for that
  aircraft type, in every squadron. *Never here* keeps it free. The paint is not saved with it.
- **Undo** takes back the last step, saving included. What you try stays while you look at other squadrons and aircraft.

### Marks for an aircraft you made or know well

Saved places are small files, one for each aircraft type, in `BepInEx\config\NOAcesHigh\LiveryProfiles`. The page writes
them; you can also edit them by hand or pass them on. An aircraft mod can bring its own in a folder called
`AcesLiveryProfiles` anywhere under `BepInEx\plugins`. A player's own file goes first, mark by mark.

```json
{
  "profileVersion": 1,
  "aircraft": "UCAV1",
  "spots": [
    { "id": "nose-left", "position": [-0.763, -0.172, 1.768], "normal": [-0.99, 0.13, 0.0], "up": [0.13, 0.99, 0.0], "width": 0.52, "height": 0.34, "depth": 0.3 },
    { "id": "fin-right", "enabled": false }
  ],
  "exclude": [ { "min": [-1, 0, 2], "max": [1, 1, 3] } ]
}
```

Places are in metres from the aircraft's middle: right, up, forward. `width` and `height` are the most a mark may take up. The
usual ids are `fin-left`, `side-left`, `wing-left` for the emblem and `nose-left` for the number, and the same with `-right`. A mark
somewhere unusual says what it is first: `number-side-left`, `emblem-nose-left`, `callsign-nose-left`. `exclude` keeps marks out
of a box, or off a `part` or `renderer` by name. If an update changes the aircraft, a saved place moves with its part; if the
part is gone, the mod finds a new place and says so in the log and on the page.

## Sharing a squadron

Zip the squadron's folder. Whoever receives it unzips it into their own `BepInEx\config\NOAcesHigh\Squadrons`. A mod can
also ship squadrons: any folder called `AceSquadrons` inside `BepInEx\plugins` is scanned the same way.

In multiplayer the host's squadrons are the ones that fly, and everyone should have the same squadron folders so the
emblems and music match.

## Checklist when something does not show up

- **Not in the list at all.** The folder must contain a file named exactly `squadron.json`, and the folder name must not
  start with `_`. Click **Reload files** after changes.
- **Listed in red.** The JSON is broken; the message gives the line. Check the commas and quotes just before it.
- **Yellow notes.** A field or value the mod does not know: usually a typo, and the note suggests the right spelling.
- **"not installed" next to the aircraft.** None of the names in `aircraft` matched an installed jet; check the spelling
  against the name the game's hangar shows.
- **No music.** Check the slot names and file paths against the yellow notes, and that the files play in a media player.
