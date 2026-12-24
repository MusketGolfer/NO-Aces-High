# Grey Wolves  •  Field guide

Viktor Halden taught Anya Sokolova to find the pass home by following a road that no longer appears on the map. Mika Venn painted the road on the mess wall and keeps adding a mark for every safe return. The kettle, the ridge and the duty board give the pilots a shared life. Anyone can say the ambient lines. Only the lead has the opening speech.

## Your first edit

1. Back up this folder outside the scanned directories. For a new flight, copy it into the Squadrons folder, change the folder name and the squadron name inside squadron.json. Give your people new callsigns.
2. Change the first entry in emblem to three-voices.png. The first file that exists wins. The other choices are north-star.png, winter-watch.png and courier.png. Remove emblem to try the generated shield. With GeneratedLiveries enabled, the splinter scheme uses the flight color.
3. Change intro to two short sentences in two separate quoted entries. Each launch picks one. A list of lines does not play as a conversation.
4. Reload files, check for warnings and spawn while flying. Reintroduce other edits one at a time. For a quiet test, leave the flight out of rotation.

## Read the active file from the top down

The Wolves can fly for either faction because faction is omitted. Setting "faction" to "BDF" or "PALA" locks allegiance. The 12th designation is fictional. Keep the spelling Grey Wolves for compatibility with this pack.

The mod rolls one of the listed intro shots, formations and altitude choices per launch. Aircraft work differently. Revoker gets first refusal and Ifrit is the backup. The loadout sets fuel and leaves station selection to the mod. Wolf 2 has a skill override. Wolf 3 takes extra fuel. Free wingmen can leave to help or engage another aircraft.

The active pool also holds examples for ground, rotor and vital events. These are dormant on the ordinary hunt. There is a plain chatter fallback, masked by the two phase-specific pools. To hear it, remove chatterIngress and chatterFight and test on a first meeting. Support, mission and history can select other keys.

In wingmanDown, {callsign} identifies the lost aircraft. Elsewhere it identifies the speaker. The job of {target} changes on support missions. {fallen} describes a prior loss to that side, so avoid claiming the hunted player personally killed them. The filename stays unchanged when editing a line.

## Fly the other examples

The six files in Examples are complete alternatives. Save your working squadron.json elsewhere, then copy one example over it **as squadron.json** in this directory. Keep the artwork here. Reload after each swap. The alternatives have the same identity and are intended for separate tests. Restore the original after testing. Avoid duplicate live copies.

| File | What to watch |
| --- | --- |
| 01-Mirror | Two jets. Watch the inversion. The mirror sets its own positions, so changing the formation makes no difference to it. |
| 02-Salvo | Three hunters. Coordinated firing takes over from the free-wingman setting. The salvo line belongs here. |
| 03-Strike | Three Alkyons with striker, radar hunter and escort roles. The squadron fuel override is absent so the role can drive weapons selection. |
| 04-Rotors | Chicane with Kukri backup. Low CAS uses Helo lines before Cas, and both before Ground. Try a first encounter to avoid Rematch taking precedence. |
| 05-Heavy | Mercator with two Hammerheads. The lead is vital. The forward and close posts differ. The lead has two packages, takes a different one each time and names its drones. Demolition requires an airbase. |
| 06-Close-support | Two CAS pilots and an escort. Compare with 03 and 04. |

## Optional changes requiring local assets or installation choices

These are independent JSON fragments. Merge properties into the appropriate object, replacing duplicate keys. Add actual files before enabling media. All five music slots are optional. Only the hunted side hears them.

**Animated crest.** Supply a directory called beacon with transparent frames 0001.png, 0002.png and so on. Use equal dimensions. Replace the static emblem property.

```json
{"emblem":"beacon","emblemFps":12}
```

**Individual paint.** Add the following to Wolf 2 for a local livery made for the Revoker. Replace WolvesBlue with the installed directory. For builtin paint use {"livery":{"builtin":2}} after checking the index. See Vermilion for Workshop paint and MISTER X for airframe-specific alternatives.

```json
{"livery":{"aircraft":"Revoker","appdata":"WolvesBlue"}}
```

**Named loadout.** Replace loadout with the exact name of a preset you have saved, for example {"loadout":"Northern Patrol"}. For station overrides use the loadout editor's Copy as squadron JSON command. Station names depend on the airframe. Example 05 shows both empty and occupied stations.

**Single or shared recording.** In the shipped hunt, intro has two entries. This voices only the first. Record the fixed opening about the ridge. The second uses a changing target name and stays text-only. Use the first block OR the second with your actual timestamps.

```json
{"voice":{"intro":["lines/ridge.ogg",null]}}
```

```json
{"voice":{"file":"lines/wolves.ogg","intro":["0:00-0:04",null]}}
```

**Music.** Start with loop alone. Short intro cues can delay the card. The ranges below illustrate syntax for a hypothetical cue you own. They are not edit points for the music recommendations.

```json
{"music":{"intro":"music/call.ogg","cutscene":"music/pass.ogg","loop":"music/patrol.ogg","outro":"music/down.ogg","escape":"music/home.ogg"}}
```

```json
{"music":{"file":"music/suite.ogg","intro":"0:00-0:09","loop":"0:09-2:41","outro":"2:41-","escape":"music/home.ogg"}}
```

**More variation.** Try {"mission":"hunt, strike","formation":"vic, random","color":"#9AA5B1, #6292A8"} on an aircraft with both roles available. Remove explicit loadouts and roles first. For generated pilots omit members. The parent README lists the entire vocabulary and fallback order.
