# Changelog

## Unreleased

- **Designed ace liveries** (settings, *GeneratedLiveries*). Squadrons without a livery of their own
  get one designed for them instead of a tinted stock one:
  - Mostly bold ace schemes: dark with coloured fins, wingtips and nose; two-tone splits; white racers with stripes
    and chevrons; boss liveries in the squadron colour. Sometimes realistic camouflage: greys, splinter, blotch,
    digital.
  - Painted around the jet itself. The mod learns where each part of the texture sits on the aircraft (once per jet,
    in the background, kept on disk), so stripes, fin flashes and camouflage land where they should, mirrored left and
    right, over the jet's own panel lines.
  - The squadron emblem is painted where the jet carries its faction markings (found on its stock livery, in pairs),
    else in the classic insignia spots.
  - 2048 pixels. The painting and mip levels are made on a worker thread, so a launch does not stutter for it. The
    first flight of a jet type keeps its stock paint while the mod learns its shape.
  - A squadron.json can pick its look: `"liveryStyle": "boss"` (and so on).
- **Less stutter when aces launch.** The launch froze the game for 420-450 ms. Squadron emblems are now painted
  entirely off the main thread (that alone was 115 ms), and the flight spawns one aircraft a frame with the radio,
  music and intro set up a frame after the last; the worst frame is now 130-270 ms, most of it the game's own cost
  of creating an aircraft. A log line now lists any frame over 40 ms in the 25 s after a launch, with what came just
  before it, for chasing what is left.
- **Ground missions: close air support, air-defence suppression and strike packages.** Aces no longer only hunt
  pilots. A flight whose jets can attack the ground may come for your side's forces instead (*1. Encounters →
  AttackMissionChance*, 30% by default; bombers always do):
  - *Close air support* works the area of the fight, first what is fighting its own side's troops, then the guns
    and SAMs that can shoot back. *Strikes* go for your side's objective nearest their way in (a base, its ships and
    buildings).
  - The flight flies as a package. Radar hunters (SEAD) go after air-defence radars that are on, the ones on the way
    in first, firing anti-radiation missiles from stand-off range, then turning off and dropping low. Attackers follow.
    Fighters escort them from above and behind, and turn on any of your aircraft that comes within 15 km of one.
  - Each pilot gets the standard loadout that suits its part (never a nuclear one): the Alkyon's SEAD and Tusko
    loadouts, a Brawler's AGMs and rockets, a Darkreach's cruise missiles. Attackers leave once their ground weapons
    are spent.
  - Squadrons can set it: `"mission": "cas"`, `"strike"`, `"hunt"` or `"random"` (or a list), and a pilot's `"role"`
    (`fighter`, `escort`, `cas`, `sead`, `strike`). See *Ground missions* in the squadron guide.
  - Bombers such as the Darkreach and Trident are now in the default airframe list; *3. Tactics → GroundAttack*
    turns the whole feature off for random flights.
  - *Ships and convoys.* A strike can go for a fleet at sea as its objective, following the ships as they move, and
    each pilot then picks weapons that get through a warship's armour (the Darkreach's anti-ship missiles, the
    Alkyon's Tuskos). Vehicles on the move count as a convoy worth hitting.
  - Against air defences: attackers hold outside a SAM's reach while their radar hunter works, come in low under one
    their weapons cannot outrange, and turn off and drop low after each stand-off shot.
- **Friendly aces (rare).** When an ace squadron launches against your side, there is a small chance (*1. Encounters →
  FriendlySupportChance*, 2% by default) that a friendly ace squadron comes to support you: one of your side's
  handmade squadrons of about the same size if any are in rotation, else one matched to the hostile flight's size and tier. It hunts the
  hostile aces, the two squadrons fight it out, and it leaves once they are gone. Behind it, more than one squadron
  can now be up at once.
- **Helicopter aces.** Aces can fly helicopters (tick them in the airframe checklist). They come in close (12 km),
  low and at a helicopter's speed instead of a jet's entry, fly close air support near the fight unless their
  squadron says otherwise, leave instead of landing mid-fight, and skip the jet-only manoeuvres and flight-control
  limits.
- **Fix: aces ejecting for no reason.** With nothing left to fight (say, after shooting you down), the game sends an
  AI pilot home to land after 15 s, and if no airbase can take its jet the pilot simply ejects. Aces now leave for
  the map edge instead of trying to land. Aces also no longer eject from an intact jet for "flying backwards" (a
  tail-slide after a post-stall manoeuvre); losing a wing or going into the sea still counts.
- **Fix: aces flying into the sea or the ground.**
  - An ace diving at the ground too steep and fast to pull out in time now pulls up wings-level with nearly all the
    g its airframe takes, whatever it was doing. Before, the everyday g cap held it to a gentle pull.
  - With no target, the game's AI flies at a point on the ground (the nearest objective or airbase), which at speed
    is a dive at the deck. Aces now hold at least 1,000 m above the ground until they have something to fight.
  - Very fast in thick air (past about 1,080 km/h at sea level), aces no longer fly their own manoeuvres. Worked hard
    at 1,300 km/h low over the sea, jets departed: the load killed the pilot or tore the wings off. Rudder and roll
    rate are also toned down above about 610 km/h, and the high-speed g cap now holds at any angle of attack.
- **Breakup log lines** now include the jet's body rates, stick, height and dive angle.
- **Guns defence.** An ace with someone behind it and aiming now does something about it. It breaks hard across
  their line of fire, then (tier 2 and up) jinks in rolling reversals so the aim never settles, chopping the power
  to force an overshoot when they close fast. Reaction time drops with the tier. Before, aces at any tier often flew
  on while a pursuer 1-1.5 km behind held a gun solution. In testing, hits taken in tail chases fell by half.
- **Energy fighting.** Aces now weigh their jet against yours: who turns better, who climbs better, who has the
  energy. They refuse a turning fight with a jet that out-turns them and extend to come back instead, and commit to
  the turn against one they out-turn. They pick one-circle or two-circle at the merge, and use high and low yo-yos
  to avoid overshooting or to close the angle. On the defensive they choose the escape that suits: take it vertical
  against a jet they out-climb (tier 3; the energy trap), dive away against one that beats them at both, or break
  and jink. Jinks no longer bleed an ace slow.
- **Aces use the terrain** (tier 2 and up; *3. Tactics → TerrainTactics*). With a missile coming or someone on their
  tail, they dive for cover and fly low behind ridges, where missiles and guns cannot see them. From tier 3, with
  someone close behind down low, they may lead them at a ridge and pull up late.
- **Tier 3 reversals start from 1 km** instead of 1.5 km, closing a gap where a fast ace with a pursuer 1-1.5 km
  behind had nothing to do.
- **Testing: spawn modes.** *4. Squadrons* has a spawn mode for its Spawn buttons: at you (as before), hunting a side
  (BDF or PALA, AI aircraft included, no player needed in the air), hunting your selected targets, friendly (on your
  side, hunting the enemy), or 3 km ahead or behind you, facing you or flying away, with no intro, for close-range
  testing.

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
