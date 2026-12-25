# Changelog

## Unreleased: Colors of War

- **Generated liveries, done over.** A squadron without a livery of its own now gets a proper one: a scheme in its colour,
  its emblem, a number for every pilot and something that sets the leader apart. The emblem is sharp, the right way up and in its
  own proportions, on both sides. It used to be stamped where the aircraft's texture happened to have room.
- **On any aircraft, those from other mods included.** The mod studies the shape of the aircraft and finds the places itself.
  Where there is no good place, it leaves the mark out.
- **25 schemes instead of nine**, in eight families: plain service paint, five kinds of camouflage, low visibility, aggressors,
  squadron colours, patched-up field paint, parade white and a few you will remember. *LiveryMix* sets how often each turns up.
- **Leaders look different** in more ways than one: a cap, a band, a painted rudder, a spine, wingtips, or the number the other way round.
- **Crests put together from parts:** 56 figures, from wolves to lighthouses, on five fields, made to be read small. Your own emblems are untouched.
- **Emblems can face the nose.** Say which way your picture looks and it is turned round on the other side, so that the wolf always
  runs forward. The Grey Wolves do, and so does every crest the mod makes.
- **Rivals keep their paint.** A squadron that comes back has the same colours, crest and numbers, whatever it flies.
- **A Liveries page in the Aces menu:** any squadron on any aircraft, alone or as a whole flight. Lock what you like and roll the
  rest again, save a look for a squadron, see why each mark is where it is, move it and keep it there. With undo.
- **For squadron makers:** a `generatedLivery` block for colours, emblem, numbers, callsigns and more. Files you already have work
  unchanged, and a `livery` you chose is never painted over. See the squadron guide.
- **For aircraft makers:** a mod can bring the best places for marks on its aircraft in a folder called `AcesLiveryProfiles`.
- Still off by default: *5. Variants, GeneratedLiveries*.

## Unreleased: Open Frequency

- **One radio.** Every line now goes through one place that decides who speaks, when, and whether it is still worth
  saying. Lines take turns, important calls go first and can cut into small talk, late ones are dropped, and nobody
  talks after being shot down. Three aces lost at once get one call, not three.
- **Pilots with a personality.** Every ace has one of eleven, the same each time the squadron returns. It decides how much
  they talk, what they speak up about and how the fight gets to them. It does not change how they fly.
- **Conversations.** Aces talk to each other, on the way in and in the fight, and break off when something happens to one
  of them. Cathedral and Grey Wolves have their own.
- **They notice more:** the first loss, half the flight gone, the last two, the last one, a new lead taking over, being hit, being
  saved, missiles that keep missing, a long fight, losing sight of you, your guns, two kills in quick succession,
  a lost airbase or carrier, a nuclear detonation.
- **For squadron makers:** lines with conditions, weights, waiting times and names, lines and a voice for each pilot,
  personalities, conversations, and a switch that keeps the mod's own words out. Squadron files you already have work
  unchanged. See the squadron guide.
- **A Radio page in the Aces menu**, on the main menu: pick a squadron and hear how it talks. Set things off, hold its
  conversations, shoot its pilots down on paper. For squadron makers it also shows how each line was chosen.
- New settings in *8. Sound*: `RadioConversations`, `ConversationChance`, `RadioSpacing`, `RadioSpeakerCooldown`,
  `RadioQuietAfterLoss`, `RadioPriorities`.
- **UI Plus 0.5.0:** the aces' radio is back in its subtitles (it had fallen back to the message feed), and each line now stays up
  for as long as the radio gives it. Our items in its HUD layout editor take the selection properly again.
- Fixes for Leviathan.

## 1.6.0

Needs Nuclear Option 0.35. 1.5.1 was never released on its own, so its changes, listed below this section, are new too.

- **Up to 20 squadrons a mission, counted per side.** `MaxEncountersPerMission` used to be one count for the whole
  mission with a ceiling of 3. It now goes to 20, and each side has its own count and its own waiting times. The default
  is 4 (it was 1). A value you already have saved is kept.
- **Several squadrons at once.** The new `SquadronsAtOnce` setting is how many each side may have in the air: 2 by
  default, up to 6. They still launch one at a time, from different directions, and each gets its own introduction,
  held until the one before it is over. A squadron already fighting you keeps fighting while the next is introduced, and
  there is no camera cut while an enemy ace is within 20 km. The health bars and gauge follow the nearest squadron and
  say how many more are up; music stays with one squadron and passes to the next. Friendly support counts for its side.
- **Entry altitudes.** Squadrons can come in low over the terrain, where hills, the horizon and ground clutter work
  against radar, at a middling height as before, or high, at 7 to 9.5 km. The new `EntryAltitude` setting picks one or
  mixes them (the default), and a squadron can ask for its own with `"altitude"` in its `squadron.json`.
- **Entrances that respect the ground.** Low flights follow the terrain ahead of them, and their entrance moves only go
  up: bomb burst and peel-off climb away, and the mirror, which needs height, becomes a vertical climb.
- **An on/off button for one mission**, at the top of the F1 page and of the Aces menu's settings. Set it in flight or in
  the menus before you start. It stops new squadrons, friendly support included, and goes back to normal after the
  mission. If some are already up, a second button sends them home.
- **New squadron: Cathedral**, of the 7th Autonomous Tactical Evaluation Group. Six Hammerhead drones with nobody
  aboard, flying as one. They carry four missiles each and no guns.
- **Coordinated squadrons** (`"coordinated": true` in a squadron's file; Cathedral has it): the flight shares out its
  targets, several jets fire at one target so that the missiles arrive together, and nobody spends a missile on a
  target that already has enough on the way.
- **New squadron: Leviathan**, the Strategic Airlift and Experimental Weapons Group. One Mercator
  transport, with four Hammerheads and two Medusas that are there only to get it through. Shoot the Mercator down and the
  squadron is beaten. All seven always come, whatever *MaxAcesPerSquadron* says.
- **Squadrons built around one aircraft** (`"vital": true` and `"post"` in a squadron's file): the other members hold
  posts around it, take on what comes near and go back. See the squadron guide.
- **Packages** (`"packages"` in a squadron's file): a pilot can have several loadouts, and comes with a different one that
  fits the mission each time.
- An ace leaving low over the ground climbs clear of the hills on its way out.
- With *UnlimitedPower* on, an ace's weapons have the power to fire even on a jet that would need an extra power unit for them.
- A handmade squadron can fly drones by name (`"aircraft": ["Hammerhead"]`). Random squadrons still leave them out
  unless you tick the Hammerhead under *5. Airframes*.
- **Aces no longer give up before the fight.** A squadron whose own radars had not found you inside *VectorUntilKm* turned
  for home after 15 seconds. Now it stays while you are flying, and after 10 seconds without a track its ground control
  gives it a new position (at once for a coordinated squadron).
- Friendly support no longer turns for home before the fight when the squadron it was sent against flies dark.
- The typewriter title card finishes typing before it fades.
- Long squadron and unit names on the title card shrink to fit the screen instead of running off its edges.
- Friendly support sent against a squadron is never better than tier 3.
- Squadrons react to the aces sent against them. They break formation when those get within range; before, they flew
  straight on until one of them fired.
- The warning list in the squadron menu shows proper bullets instead of stray characters.
- Difficulty presets set the new limits: Rookie 1 squadron at a time, Veteran 1, Ace 2, Nightmare 3.
- **New emblems** for Umbra Solis, Vermilion Team, Cathedral and Leviathan, drawn for them in place of the generated
  ones. The rivals page now shows a squadron's own artwork too.
- **The built-in squadrons, rewritten.** Grey Wolves, Umbra Solis, Vermilion Team, MISTER X, Cathedral and Leviathan have
  new radio scripts, with lines for rematches, grudges, friendly support and other aces.
  - Grey Wolves has four new emblems, a named third pilot and its own entrances. Its folder holds a guide for squadron
    makers (`START-HERE.md`) and six example squadrons to try.
  - Vermilion Team is now a coordinated squadron. Umbra Solis and Grey Wolves split up freely in a fight.
  - Those three and MISTER X always come to hunt you, never on a ground mission.
  - `MUSIC.md` suggests free music for each squadron. No music is included.
- **Medal conditions in the Aces menu.** Point at a medal on the Record page to see what earns it, and the date if you have it.
  Pointing at a kill marking names the squadron.

## 1.5.1

- **Works with Nuclear Option 0.35.** Loadouts, ace flying, breakups, music, cameras and the ground war follow the
  game's changes. This version needs 0.35; stay on 1.5.0 for older versions of the game.
- **Aces no longer come apart for no reason.** A lead breaking out of formation (or any ace finishing a manoeuvre) got
  a sudden full pull or push as the game's fly-by-wire took over again, enough to snap an undamaged Compass. The
  hand-over is smooth now, missile breaks at high speed no longer shake the jet, and the lead holds its heading for a
  moment at the break instead of rolling into its wingman.
- The new 3D cockpit HUD no longer shows over the entrance cutscenes.
- Loadout presets find a gun again after its number of rounds changes ("120mm Cannon (20 rounds)" now matches the
  60-round pod), and a preset marked for aces says in the log what it could not fit.
- The mirror entrance no longer gets called off halfway, leaving an empty sky, when a Revoker's wingman swings wide.
- Boss music gives way properly to the game's new area music, and comes back after it.
- Cargo jets and drones are no longer picked as ace airframes, and cargo or vehicle loads are not used as ace loadouts.
- Another mod's patch left over from an older game version can no longer switch off parts of Aces High: it is taken out
  and named in the log.

## 1.5.0

- **Twice the emblems.** Fourteen new emblem frames (star, octagon, gear, chevron, laurel, skull, compass rose, banner,
  aviator wings, propeller, reticle, dagger, comet, anchor) and eight new centre motifs (crown, flame, arrows, eye,
  propeller, crosshair, skull, four-point star). Existing squadrons keep their emblems.
- **Twice the names.** Every word list behind random squadron names, titles, callsigns, places and pilots has doubled.
- **The radio knows what the aces are doing.**
  - On a strike or close air support, AWACS, the intro, the banter, the break and the sign-offs talk about the
    target and the front, not about hunting you. Helicopter flights and friendly aces get their own lines too.
  - New calls: kills on you and on rival aces, ground, radar and ship kills, going low under SAMs, holding for the
    radar hunters, "rifle" and "magnum" launches, escorts turning on fighters, and each lead's word when the other
    side's aces arrive.
  - Most existing moments have more lines.
  - Squadron makers can write lines for each situation (`introStrike`, `chatterFightHelo`, `alliedSupport` and so on)
    and use `{objective}` and `{rival}`.
- **Entrances.** Three new intros in which the aces fly a move for the camera: a bomb-burst (the formation comes
  head-on and fans out in every direction), a peel-off (one jet after another rolls away out of the formation) and a
  vertical (a pass, a climb together and a burst apart at the top), and the mirror (two-ships only): the pair converge
  head-on, the wingman rolls inverted over the lead, canopy to canopy, and the two corkscrew round each other one full
  turn before running for the fight. Bombers and other big jets get the peel-off instead. They join the random
  rotation; squadrons can pick `bombburst`, `peeloff`, `vertical` or `mirror` as their `introShots`. The
  entrance shots keep a tight frame, so the jets fly out of it rather than shrinking.
- **The Aces menu.** An ACES button on the main menu opens your record and medals, the installed squadrons, your
  rivals (with who is still flying and who you shot down), and the settings most players want. The F1 window keeps
  every setting and the testing tools.
- **Wingmen think for themselves.** Once the fight is on, a wingman may split off: after someone on a squadmate's
  tail, after the target's own wingmen so the lead gets the target alone, or after an unguarded support aircraft.
  At most half of them go, a lead in trouble calls them back, and they rejoin when their target is down, far away,
  or after a while. Tier sets how readily they go; squadrons can set `"wingmen": "pack"` or `"free"`.
- **Rivals.** A random squadron you drive off or let get away is remembered and may come back for a rematch
  (*RivalReturnChance*, 25%): its survivors, replacements for the pilots you shot down, and a tier better if you made
  it pay. A squadron you wipe out never returns. Every squadron that has fought you before has rematch lines, and
  grudge lines naming a pilot you shot down.
- **Multiplayer.** Modded clients now keep every flight the host launches, not just the last one: friendly ace
  flights show up for them, and players on the aces' own side get the aces' looks (designed liveries) too.
- **Friendly aces talk to you.** A friendly ace flight's radio was heard only by the side it fought; it is now heard
  by your side, without the red enemy chevrons, and banters like any other flight.
- Fixed: a random squadron in an attack jet whose loadouts all carried bombs could fail to spawn (this also stopped
  some friendly support flights).
- Fixed: an attack ace could be given a loadout with nothing for its own mission (an Alkyon on close air support with
  only anti-radar missiles) and head home the moment it arrived.
- The lightning-bolt emblem carries a small star in its corner instead of a second, smaller bolt.

## 1.4.0

**New**
- **Ground missions.** Aces may come for your side's forces instead of you (*AttackMissionChance*, 30%; bombers
  always): close air support near the fight, or a strike on your nearest base or fleet. The flight flies as a
  package: radar hunters (SEAD) take out air-defence radars, attackers stay outside SAMs they cannot outrange or come
  in low under them, and escorts turn on anyone who goes for the attackers. Ships, convoys, the Alkyon, Darkreach,
  Trident and Brawler are all handled. Squadrons can set `"mission"` and each pilot's `"role"`.
- **Friendly aces (rare).** A 2% chance (*FriendlySupportChance*) that a friendly ace squadron joins to fight the
  hostile one, squadron against squadron. More than one squadron can now be up at once.
- **Helicopter aces.** They come in close and low, fly close air support, and leave instead of landing.
- **Designed ace liveries** (*GeneratedLiveries*). Mostly bold ace schemes, sometimes realistic camouflage, painted
  around each jet at 2048 px over its own panel lines, with the squadron emblem where the faction markings sit.
  Made in the background; the first flight of a jet type keeps its stock paint while the mod learns its shape.
  Squadrons can pick a `"liveryStyle"`.
- **Smarter dogfighting.** Guns defence against someone behind (breaks, jinks, reversals from 1 km at tier 3);
  energy fighting (one- or two-circle, yo-yos, extend, the vertical energy trap); terrain use (hiding behind ridges,
  valley running, baiting pursuers into the ground).

**Fixed**
- Aces ejecting from healthy jets after shooting you down (they leave instead of trying to land).
- Aces flying into the sea or the ground: a proper pull-up, holding height with no target, and no violent
  manoeuvres at extreme speed in thick air (jets were departing at 1,300 km/h).
- Much less stutter when aces launch (420-450 ms down to 130-270 ms): emblems are painted off the main thread and
  the flight spawns one aircraft a frame.

**Testing**: spawn modes in *4. Squadrons* (hunt a side or your targets, friendly, 3 km ahead or behind).

## 1.3.1

- **Music: cutscene follows the intro straight on.** When a squadron's intro music ends a moment before its
  cutscene starts, the `cutscene` section now carries on at once instead of jumping to the loop and back.

## 1.3.0

- **Aces keep their wings.** Aces no longer tear their own wings off in fast, hard pulls; the Compass was the worst
  offender. The g an ace may pull now falls with speed, since the same g that is safe at 800 km/h snaps a wing at
  1000 km/h. The cap holds whether the ace or the game's own AI is flying, and the joint-load governor steps in
  earlier. An ace about to hit the ground may still pull close to the limit.
- **Why an ace went down.** Every lost ace gets a `Loss:` line in the log: shot down (and by whom), hit by a blast
  or collision, broke up under its own g, or hit the ground. The line also gives damage credit, speed, height, g and
  its last hits and lost parts.
- **Add-on jets built only for players can be aces.** Aircraft without the autopilot the game's AI flies through
  (the PW-Mk1, for one) used to sit with no pilot; aces in them now get one and fight. An airframe profile can be
  set by hand in `airframe-profiles.json` (mark it with a `HandSet` note) for jets the flight survey cannot measure.
- **Health bars wait for the intro.** The aces' health bars appear once their intro is over, not while it is queued
  or playing.

## 1.2.1

- **On NOMM.** NO Aces High is now packaged for the Nuclear Option Mod Manager (NOMNOM registry). Each release also carries
  `NOAcesHigh-nomm.zip`, the same mod with its files at the top of the archive.
- **UI Plus and ArcadeCam are now optional.** The mod runs without them: the threat gauge, health bars and subtitles are
  drawn plainly over the screen when UI Plus isn't installed. With UI Plus, everything works as before.
- **MISTER X** no longer ships with third-party Ace Combat files: he flies under his own MISTER X emblem and without
  music. Add your own music to his folder if you have it.

## 1.2.0

Everything since 1.1 (v0.9.7).

### Intros
- **Smoother camera.** The "Tails" pan now glides along the fins in the order they sit across the formation, on a smooth
  curve, instead of jumping from jet to jet (it was most noticeable in finger-four and box formations).
- **Framing fits the flight.** The formation-from-behind shot now backs off and zooms to fit the whole squadron, from a
  two-ship to a sixteen-ship.
- **Three new intro shot lists**, also in the random rotation:
  - **Escort:** riding behind the lead with the wingmen in frame, a rack focus from a wingman's wingtip onto the lead,
    then straight down on the formation.
  - **Silhouette:** the flight crossing the sun, a slow push-in onto the lead's canopy, then the formation from behind.
  - **Overhead:** straight down on the formation as it turns beneath the camera, a beam pass, then riding behind the lead.

### Aces
- **Ambient radio chatter.** Aces now talk now and then without anything in particular happening: banter on the way in
  and during the fight, never during the intro or over another radio call. Squadrons can write their own
  (`chatterIngress`, `chatterFight`, or `chatter` for both); timing and chance are in *8. Sound*.
- **Smarter running dark.** A flight only switches its radars and jammers off when that will actually take it off the
  scope: no radar or spotter of yours can see it and it isn't inside any of your radars' coverage. Under an AWACS, ship
  or ground radar, it now stays lit, since going dark there changed nothing.

### Random squadrons
- **Five new naming traditions:** Mercenary contractors ("Sable Company"), Legions ("Fulminata", Roman-numeral
  callsigns), Honour Guards ("The Iron Guard", heraldic callsigns), Experimental test units ("Sigma Flight", "Project
  Nightjar") and Militias ("Coast Irregulars"). Each side favours its own.
- **Three times the names:** every word list behind squadron names, titles, callsigns, places and pilot names has
  roughly tripled, so random squadrons repeat far less often.
- **Eight new emblem frames** (diamond, hexagon, delta, cross, sunburst, patch, lightning roundel, spade), each with one
  of eight centre motifs: 64 new designs.
- **Redesigned roundel:** a notched gold bezel, a domed disc in the squadron colour, and the same centre motifs.

### Look and feel
- **Sharp emblems.** Generated emblems are now painted at four times the resolution (in the background, so no hitch),
  and all emblems stay crisp when drawn small.
- **New HUD defaults:** the health bars are narrower (66% of the screen) and slimmer, and the threat gauge sits lower so
  it no longer overlaps UI Plus's default subtitle position. Your own placement is kept if you have moved them.

### Squadrons
- **Grey Wolves** keep their roundel emblem (now in the new design).

### For squadron makers
- The squadron guide lists the new `naming` traditions, `emblemShape` frames, `introShots` lists and chatter line keys.
