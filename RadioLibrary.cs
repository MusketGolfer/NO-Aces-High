using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace NOAcesHigh;

/// <summary>
/// The mod's own words beyond RandomNames.DefaultLines and Factions.Lines: lines for the newer events, lines for each personality,
/// and a few conversations. Written in the same form as a squadron's file, and read by the same code.
/// </summary>
internal static class RadioLibrary
{
    private static readonly Dictionary<string, List<RadioLine>> Generics = new();
    private static readonly Dictionary<(Side, string), List<RadioLine>> Sided = new();
    private static readonly Dictionary<string, Dictionary<string, List<RadioLine>>> Personal = new(System.StringComparer.OrdinalIgnoreCase);
    internal static readonly Dictionary<string, List<RadioConversation>> Talks;

    static RadioLibrary()
    {
        var problems = new List<string>();
        foreach (var p in RandomNames.DefaultLines) Generics[p.Key] = Wrap(p.Key, p.Value, "built in");
        foreach (var p in RadioScript.Lines(JObject.Parse(EventLines), null, "built in", "built-in lines", problems))
        {
            if (!Generics.TryGetValue(p.Key, out var list)) { Generics[p.Key] = p.Value; continue; }
            foreach (var l in p.Value) l.Index += 100;
            list.AddRange(p.Value);
        }
        foreach (var side in Factions.Lines)
            foreach (var p in side.Value) Sided[(side.Key, p.Key)] = Wrap(p.Key, p.Value, $"built in, {side.Key}");
        foreach (var p in JObject.Parse(PersonalityLines).Properties())
            Personal[p.Name] = RadioScript.Lines(p.Value, null, $"built in, {p.Name}", $"built-in {p.Name} lines", problems);
        Talks = RadioScript.Conversations(JObject.Parse(BuiltInTalks), problems, "built in");
        var others = RadioTest.Parse(JObject.Parse("{ \"aliveMin\": 2 }"), "built-in lines", problems);
        foreach (var l in Generics.Values.Concat(Sided.Values).Concat(Personal.Values.SelectMany(p => p.Values)).SelectMany(l => l))
            if (ToOthers.Contains(l.Text)) l.Conditions = (l.Conditions ?? new List<RadioTest>()).Concat(others).ToList();
        foreach (var p in problems) Plugin.Log.LogWarning("Built-in radio: " + p);
    }

    /// <summary>Said to squadmates: not for an ace who came alone, or is the only one left.</summary>
    private static readonly HashSet<string> ToOthers = new()
    {
        "All flights, this one's mine. Stay on my wing.", "New wingmen, same grudge. {target}, you're mine.",
        "{squadron}, stay low. Use the hills. We hit them before they know we're there.", "Nap of the earth, everyone. If you can see the horizon, you're too high.",
        "{squadron}, on me. We're here for the ground war. Anything that flies at us is a bonus.", "Attack run on the line. Pick your targets and don't waste a bomb.",
        "Package, check in. Target is {objective}. Escorts, keep the fighters off us.", "{objective}. In, drop, out. Nobody goes sightseeing.",
        "We hit {objective} and we hit it hard. Radar hunters first, then the rest of us.", "Strike package, stay tight. Escorts, anything comes at the bombers, you kill it.",
        "Tighten it up. We do this clean.", "Stay off the radio unless it matters.", "Nobody gets ahead of me on this one.", "{squadron}, check in. ...Good.",
        "Check your switches. Masters arm, on.", "Anyone else's hands shaking? ...Good. Mine neither.", "Remember the brief. We stay together until I say otherwise.",
        "Check your ordnance. We're not flying all this way to bring it home.", "Escorts, stay high. Strikers, follow me down.", "Watch for SAM launches. If your warner lights up, you go low.",
        "Remember, the ground's the mission. Don't get dragged into a dogfight.", "Radar hunters, you're up first. Nobody goes in until their radars are dark.",
        "Heavy jets fly like bricks. Don't do anything clever until the bombs are gone.", "Friendlies are close to the targets. Check your aim.",
        "{objective}, twenty minutes. Stay tight.", "They'll have fighters up over {objective}. Escorts, that's your problem.", "Release point in sight soon. Nobody breaks formation early.",
        "Watch that ridge line. Stay under it.", "Treetops, people. They can't shoot what they can't see.", "Remember, they're aces. Don't treat them like anyone else.",
        "Keep the pressure on. Don't let them breathe.", "Watch your six, I'm not losing anyone today.", "Stay with me. Don't chase.", "Don't get greedy. Pick your shot.",
        "Energy, people. Whoever runs out first loses.", "Stop showing off and kill something.", "Keep it tight. Call your targets.", "For {fallen}! Keep on them!",
        "Remember what they did to {fallen}. Make it count.", "Keep hitting them. They can't hold that position forever.", "Watch the smoke, it's hiding a SAM. Go around.",
        "Good hits! Come around for another pass.", "Strikers, don't get fixated. Check your altitude.", "Fighters closing on the package! Escorts, get on them!",
        "Triple-A's thick down there. Stay out of the gun envelope.", "Pop up, fire, back down. Don't hang there.", "They've got air defence on the hill. Mask behind the ridge.",
        "They're good. We're better. Keep at it.", "Don't let {target} pull you away from each other.", "One of theirs is smoking. Stay on it!", "Watch their lead. That one's the dangerous one.",
        "{squadron}, break formation. Weapons free.", "Splitting up. Don't let them get behind you.", "Here they come. Spread out and pick a target.",
        "Target area. Package, split up. Radar hunters, you're in first.", "Push, push. Strikers, find your targets. Escorts, cover them.",
        "Spread out along the ridge. Engage when you have a shot.", "Break up. Find your own firing positions.", "Lights out, everyone. Emitters off.",
        "Their air defence is up. Down in the weeds, everyone.", "Holding outside the SAM ring. Radar hunters, clear us a path.", "Waiting on SEAD. Somebody kill that SAM.",
        "Nothing's connecting. Get closer before you shoot.", "They're dodging everything. Change it up.", "That one landed. Stay on them.", "Guns! Stay out of their gunsight!",
        "{target} closed to guns. Keep your distance.", "I've lost them. Anyone have eyes on {target}?", "{target}'s off my scope. Stay sharp.", "Longest fight I've had in years. Watch your fuel.",
        "That's the last of {rival}. Check yourselves over.", "{rival}'s finished. Good work, all of you.", "We've lost an airfield behind us. Keep your heads in this one.",
        "Keep your spacing. Call your shots.", "Fuel and weapons, keep an eye on both.", "{callsign}'s gone. Close it up, keep fighting.", "We lost Lead! Keep your heads, keep fighting!", "Lead is down! ...Hold it together!", "Lead's down. We've trained for this. Close up.", "{callsign}'s gone. Grieve later.", "I've lost {callsign}. Keep your eyes outside.", "Lead? Lead! ...What do we do now?", "{callsign} is down. Continue the mission.", "We've lost {callsign}. Adjust and carry on.", "No... Lead's gone. Make them pay for it!", "Lead's hit! ...They got the boss. I'm in command.", "Lead node lost. Authority reassigned.", "{callsign} not responding. Reallocating.",
        "We lost {callsign}! Stay focused, stay on the target!", "Did everybody see that?", "Try to leave some for the rest of you.",
        "Check my left side for me? Something feels off.", "Where'd they go? Does anyone see them?", "That's one. Don't admire it.", "Eat something when we land. You always forget.",
        "Let them come to you.", "Get in there! Don't let them turn!", "Closer! Get closer!", "I'm all right. Check on the others.", "Clean. Is everyone still with me?",
        "Everybody comes home. That's the only plan I care about.", "Sing out if you've got a problem. Any problem.", "Count off when you can. I like hearing it.", "Nobody goes in alone.",
        "Somebody remind me why I signed up twice.", "Remember who we're doing this for.", "Press on! They break before we do!", "Give them nothing!",
        "High ground on the left. Remember it.", "They turn the same way every time. Use it.",
    };

    /// <summary>Whether every line named above still exists as written (self-test).</summary>
    internal static List<string> ToOthersMissing()
    {
        var all = new HashSet<string>(Generics.Values.Concat(Sided.Values).Concat(Personal.Values.SelectMany(p => p.Values)).SelectMany(l => l).Select(l => l.Text));
        return ToOthers.Where(t => !all.Contains(t)).ToList();
    }

    internal static bool IsToOthers(string text) => ToOthers.Contains(text);

    private static List<RadioLine> Wrap(string key, IEnumerable<string> texts, string from) =>
        texts.Select((t, i) => new RadioLine { Key = key, Index = i, Text = t, From = from }).ToList();

    /// <summary>The mod's lines for a key: a side's own more often than those for anyone.</summary>
    internal static List<RadioLine> Generic(string key, Side side, System.Random rng)
    {
        Sided.TryGetValue((side, key), out var sided);
        Generics.TryGetValue(key, out var any);
        return sided is { Count: > 0 } && (any == null || rng.NextDouble() < 0.65) ? sided : any;
    }

    internal static bool Has(string key, Side side) => Generics.ContainsKey(key) || Sided.ContainsKey((side, key));

    internal static List<RadioLine> For(string personality, string key) =>
        Personal.TryGetValue(personality, out var lines) && lines.TryGetValue(key, out var l) && l.Count > 0 ? l : null;

    internal static int Count => Generics.Values.Concat(Sided.Values).Concat(Personal.Values.SelectMany(p => p.Values)).Sum(l => l.Count);

    // ---- lines for events ------------------------------------------------------------------------------------

    private const string EventLines = @"{
      ""wingmanDown"": [
        { ""text"": ""{callsign}, get out of there! ...No chute. Damn it."", ""conditions"": { ""ejected"": false } },
        { ""text"": ""{callsign} is out, I see the chute."", ""weight"": 2, ""conditions"": { ""ejected"": true } },
        { ""text"": ""{callsign} punched out. Somebody mark the spot."", ""weight"": 2, ""conditions"": { ""ejected"": true, ""aliveMin"": 2 } },
        { ""text"": ""They got {callsign}. ...Just me, then."", ""conditions"": { ""aliveMax"": 1 } },
        { ""text"": ""{callsign}? ...All right. I'll finish it alone."", ""conditions"": { ""aliveMax"": 1 } }
      ],
      ""leadDown"": [
        { ""text"": ""Lead ejected! Good chute. Keep fighting!"", ""weight"": 2, ""conditions"": { ""ejected"": true, ""aliveMin"": 2 } },
        { ""text"": ""Lead's down. ...I'm on my own up here."", ""conditions"": { ""aliveMax"": 1 } },
        { ""text"": ""Lead's gone. Then it's down to me."", ""conditions"": { ""aliveMax"": 1 } }
      ],
      ""firstLoss"": [
        ""{callsign} is down. ...All right. Now it counts."",
        ""They got {callsign}. Nobody else. Hear me? Nobody."",
        ""We've lost {callsign}. Tighten it up."",
        { ""text"": ""{callsign} is out, good chute. That was a warning. Take it."", ""conditions"": { ""ejected"": true } }
      ],
      ""halfStrength"": [
        ""That's half of us."",
        ""We're at half strength. Stop feeding them."",
        ""{alive} left. Pair up, and stay paired up.""
      ],
      ""severalDown"": [
        ""They're picking us apart! Everyone defensive!"",
        ""What just happened? Who's still flying? Check in!"",
        ""That was more than one. {alive} of us left. Regroup!""
      ],
      ""lastTwo"": [
        ""It's you and me now."",
        ""Two left. Don't lose sight of me."",
        ""Just the two of us. Watch my tail and I'll watch yours.""
      ],
      ""lastMan"": [
        ""...Anybody? Anybody on this frequency?"",
        ""They're all gone. It's just me."",
        ""I'm the last one. Fine. Come on, then."",
        { ""text"": ""No, no, no... come on..."", ""weight"": 2, ""conditions"": { ""stressMin"": 0.75 } }
      ],
      ""newLead"": [
        ""This is {self}. I have the lead. Form on me."",
        ""{self} has command. Same plan. Keep at it."",
        ""All right, listen up, I'm lead now. Close in on me.""
      ],
      ""memberDamaged"": [
        ""I'm hit! Still flying."",
        ""Took a hit. Controls are heavy, but she's answering."",
        ""Damage here. I can still fight."",
        { ""text"": ""Hit again! She won't take another one of those!"", ""conditions"": { ""stressMin"": 0.6 } }
      ],
      ""memberSaved"": [
        ""They're off me. I owe you one."",
        ""Clear. Thanks for that."",
        ""I'm clean. Good timing.""
      ],
      ""failedAttack"": [
        ""That's another miss. What does it take?"",
        ""Nothing's connecting. Get closer before you shoot."",
        ""They're dodging everything. Change it up."",
        { ""text"": ""How many missiles is that now?"", ""conditions"": { ""missedShotsMin"": 6 } }
      ],
      ""playerDamaged"": [
        ""Hit! {target} is trailing smoke."",
        ""That one landed. Stay on them."",
        ""They're hurt. Finish it.""
      ],
      ""playerMultiKill"": [
        ""That's two in one pass. Who is this?"",
        ""They're going through us. Break up, don't give them a line!"",
        ""{target} isn't slowing down. Nobody goes in alone.""
      ],
      ""playerGunsKill"": [
        ""That was guns. They got in that close?"",
        ""Guns! Stay out of their gunsight!"",
        ""{target} closed to guns. Keep your distance.""
      ],
      ""playerDisappeared"": [
        ""I've lost them. Anyone have eyes on {target}?"",
        ""No contact. They're down in the terrain somewhere."",
        ""{target}'s off my scope. Stay sharp.""
      ],
      ""playerReacquired"": [
        ""There you are."",
        ""Got them again. Same as before."",
        ""Contact regained. That's {target}.""
      ],
      ""playerEjected"": [
        ""They punched out. Leave the chute alone."",
        ""{target} ejected. That's that."",
        ""Good chute. It's over for them.""
      ],
      ""extendedFight"": [
        ""How is this still going?"",
        ""Longest fight I've had in years. Watch your fuel."",
        { ""text"": ""{target} just doesn't stop."", ""conditions"": { ""respectMin"": 0.3 } }
      ],
      ""reinforcementArrival"": [
        ""AWACS: Another group inbound. Second ace emblem: {squadron}."",
        ""AWACS: They're sending more. {squadron} is joining the fight.""
      ],
      ""rivalWithdraw"": [
        ""{rival}'s running. Let them."",
        ""They're pulling out. Eyes back on the job.""
      ],
      ""rivalDefeated"": [
        ""That's the last of {rival}. Check yourselves over."",
        ""{rival}'s finished. Good work, all of you.""
      ],
      ""objectiveLost"": [
        ""{objective} is finished. That's what we came for."",
        ""Target's gone. Anything else is extra.""
      ],
      ""baseLost"": [
        ""We've lost an airfield behind us. Keep your heads in this one."",
        ""One of our bases is gone. Nothing we can do about it from here.""
      ],
      ""carrierLost"": [
        ""They sank the carrier. ...They sank the carrier."",
        ""The carrier's gone. There are people in that water.""
      ],
      ""nuclearDetonation"": [
        ""Flash! Don't look at it!"",
        ""That was a nuke. That was a damned nuke."",
        ""Shockwave coming. Hold on to something.""
      ],
      ""withdrawCalled"": [
        ""AWACS: {squadron} is turning away. They're leaving."",
        ""AWACS: {squadron} is outbound. You're clear.""
      ]
    }";

    // ---- lines for personalities ------------------------------------------------------------------------------

    private const string PersonalityLines = @"{
      ""professional"": {
        ""evade"": [""Missile defeated. Continuing."", ""Defended. Back on the attack.""],
        ""snap"": [""Fox two."", ""Shot away.""],
        ""splash"": [""Splash one."", ""Kill confirmed.""],
        ""wingmanDown"": [""{callsign} is down. Continue the mission."", ""We've lost {callsign}. Adjust and carry on.""],
        ""chatterFight"": [""Keep your spacing. Call your shots."", ""Fuel and weapons, keep an eye on both.""],
        ""lastMan"": [""I'm alone up here. Continuing.""]
      },
      ""cocky"": {
        ""evade"": [
          ""Too slow, buddy."",
          { ""text"": ""Getting predictable."", ""weight"": 2, ""conditions"": { ""confidenceMin"": 0.7, ""missilesEvadedMin"": 3 } },
          { ""text"": ""Another one defeated. They're persistent."", ""conditions"": { ""missilesEvadedMin"": 3, ""stressMin"": 0.4 } }
        ],
        ""snap"": [""Oh, that's a gift."", ""Say cheese.""],
        ""overshoot"": [""Thanks for the view."", ""And there you go, right past me.""],
        ""splash"": [""Did everybody see that?"", ""Next one, please.""],
        ""chatterIngress"": [""Try to leave some for the rest of you."", ""I've already picked the paint for this kill mark.""],
        ""chatterFight"": [
          { ""text"": ""Is it me, or is this easy?"", ""conditions"": { ""lossesMax"": 0, ""stressMax"": 0.4 } },
          { ""text"": ""All right. They can fly. I said it."", ""conditions"": { ""respectMin"": 0.35 } }
        ],
        ""wingmanDown"": [""{callsign}? ...No. No, that's not funny."", ""They got {callsign}. All right. Playtime's over.""],
        ""lastMan"": [""Just me? ...Then I'd better be as good as I say.""]
      },
      ""nervous"": {
        ""evade"": [
          ""That was close. That was really close."",
          ""Okay. Okay. I'm still here."",
          { ""text"": ""I can't keep doing this!"", ""weight"": 2, ""conditions"": { ""stressMin"": 0.75 } }
        ],
        ""snap"": [""Firing! I think I had it!""],
        ""chatterIngress"": [""Is it always this quiet before?"", ""Check my left side for me? Something feels off.""],
        ""chatterFight"": [
          ""Where'd they go? Does anyone see them?"",
          { ""text"": ""How many missiles do they have?!"", ""weight"": 2, ""conditions"": { ""lossesMin"": 2, ""stressMin"": 0.6 } }
        ],
        ""wingmanDown"": [""{callsign}'s gone! {callsign}'s gone!"", ""They were right next to me. {callsign} was right next to me.""],
        ""leadDown"": [""Lead? Lead! ...What do we do now?""],
        ""lastTwo"": [""Please don't leave me out here.""],
        ""lastMan"": [""No, no, no... come on..."", ""Is anybody there? Please, anybody.""]
      },
      ""veteran"": {
        ""evade"": [""Seen that one before."", ""Still works, that turn.""],
        ""snap"": [""There's the shot.""],
        ""splash"": [""That's one. Don't admire it."", ""Down they go.""],
        ""chatterIngress"": [""Eat something when we land. You always forget."", ""Every one of these starts quiet.""],
        ""chatterFight"": [
          ""Let them come to you."",
          { ""text"": ""Haven't met one like this in a while."", ""conditions"": { ""respectMin"": 0.35 } }
        ],
        ""wingmanDown"": [""{callsign}'s gone. Grieve later."", ""I've lost {callsign}. Keep your eyes outside.""],
        ""leadDown"": [""Lead's down. We've trained for this. Close up.""],
        ""lastMan"": [""Been here before, too.""]
      },
      ""aggressive"": {
        ""evade"": [""Missed! Now it's my turn!"", ""That all? Turning in on you!""],
        ""snap"": [""Eat this!"", ""Shot out! Stay there!""],
        ""splash"": [""Burn!"", ""One! Who's next?""],
        ""chatterIngress"": [""Come on, come on. How much further?""],
        ""chatterFight"": [""Get in there! Don't let them turn!"", ""Closer! Get closer!""],
        ""wingmanDown"": [""{callsign}! I'll tear them apart!"", ""They're going to answer for {callsign}. Right now.""],
        ""lastMan"": [""Just you and me, {target}. Good.""]
      },
      ""protective"": {
        ""evade"": [""I'm all right. Check on the others."", ""Clean. Is everyone still with me?""],
        ""cover"": [""I'm coming. Just hold on."", ""Leave them alone. Look at me.""],
        ""chatterIngress"": [""Everybody comes home. That's the only plan I care about."", ""Sing out if you've got a problem. Any problem.""],
        ""chatterFight"": [""Count off when you can. I like hearing it."", ""Nobody goes in alone.""],
        ""wingmanDown"": [""{callsign}, talk to me! {callsign}!"", ""I should have been there. {callsign}'s down.""],
        ""firstLoss"": [""{callsign}! ...Stay close, all of you. Please.""],
        ""leadDown"": [""Lead! ...Answer me, Lead!""],
        ""lastMan"": [""I couldn't keep a single one of them.""]
      },
      ""sardonic"": {
        ""evade"": [""How thoughtful. They sent me one."", ""Another one for the scrapyard.""],
        ""snap"": [""Here. You dropped this.""],
        ""splash"": [""Well, that's their day ruined."", ""One down. Try to contain your excitement.""],
        ""chatterIngress"": [""Lovely day to be shot at."", ""I was told there'd be medals.""],
        ""chatterFight"": [""This is going well, by some definition of well."", ""Somebody remind me why I signed up twice.""],
        ""wingmanDown"": [""{callsign}'s down. ...No, I've got nothing. Damn it.""],
        ""lastMan"": [""Oh, good. The quiet I always wanted.""]
      },
      ""fanatical"": {
        ""evade"": [""Not my day to die. Not for you."", ""You cannot touch us.""],
        ""snap"": [""Judged.""],
        ""splash"": [""One less against us."", ""As it should be.""],
        ""chatterIngress"": [""Every kilometre of this sky is ours."", ""Remember who we're doing this for.""],
        ""chatterFight"": [""Press on! They break before we do!"", ""Give them nothing!""],
        ""wingmanDown"": [""{callsign} gave everything. So will I."", ""{callsign} is down. It will not be for nothing.""],
        ""lastMan"": [""One is enough.""]
      },
      ""analytical"": {
        ""evade"": [""Defeated. It lost me at the last turn."", ""They're firing from too far out. Noted.""],
        ""snap"": [""Good geometry. Firing.""],
        ""splash"": [""That confirms it. Same mistake every time.""],
        ""chatterIngress"": [""High ground on the left. Remember it."", ""Expect them low. I would be.""],
        ""chatterFight"": [
          ""They turn the same way every time. Use it."",
          { ""text"": ""They change something after every pass. That's unusual."", ""conditions"": { ""respectMin"": 0.3 } }
        ],
        ""wingmanDown"": [""{callsign} is lost. That changes the numbers.""],
        ""lastMan"": [""The numbers don't favour me. Continuing anyway.""]
      },
      ""taciturn"": {
        ""evade"": [""Clear."", ""Missed.""],
        ""snap"": [""Firing.""],
        ""splash"": [""One."", ""Down.""],
        ""chatterIngress"": [""...Ready.""],
        ""chatterFight"": [""Behind you. Mine now."", ""Quiet.""],
        ""wingmanDown"": [""{callsign}. ...Damn."", ""...{callsign}'s down.""],
        ""lastMan"": [""...""]
      },
      ""autonomous"": {
        ""evade"": [""Intercept avoided.""],
        ""snap"": [""Release.""],
        ""splash"": [""Target removed.""],
        ""wingmanDown"": [""{callsign} not responding. Reallocating.""],
        ""leadDown"": [""Lead node lost. Authority reassigned.""],
        ""withdraw"": [""Task ended. Returning.""],
        ""winchester"": [""Stores expended. Returning.""],
        ""bingo"": [""Fuel at reserve. Returning.""]
      }
    }";

    // ---- conversations ----------------------------------------------------------------------------------------

    private const string BuiltInTalks = @"{
       ""chatterIngress"": [
        {
         ""id"": ""built-gun-camera"",
         ""conditions"": {
          ""mission"": ""hunt"",
          ""met"": false,
          ""aliveMin"": 3
         },
         ""roles"": {
          ""rookie"": ""wingman"",
          ""veteran"": ""otherWingman""
         },
         ""turns"": [
          {
           ""speaker"": ""rookie"",
           ""text"": ""Anybody actually seen this one fly?""
          },
          {
           ""speaker"": ""veteran"",
           ""text"": ""I saw the gun camera footage."",
           ""delay"": 1.4
          },
          {
           ""speaker"": ""rookie"",
           ""text"": ""And?"",
           ""delay"": 0.8
          },
          {
           ""speaker"": ""veteran"",
           ""text"": ""Keep your speed up."",
           ""delay"": 1.8
          }
         ],
         ""onSpeakerLost"": [
          {
           ""speaker"": ""rookie"",
           ""text"": ""...Hello? Say again?"",
           ""delay"": 0.6
          },
          {
           ""speaker"": ""lead"",
           ""text"": ""Forget it. Break! BREAK!"",
           ""delay"": 0.3
          }
         ],
         ""onCombatStarted"": [
          {
           ""speaker"": ""veteran"",
           ""text"": ""You're about to see for yourself."",
           ""delay"": 0.2
          }
         ]
        },
        {
         ""id"": ""built-radio-discipline"",
         ""conditions"": {
          ""aliveMin"": 2
         },
         ""roles"": {
          ""talker"": ""wingman""
         },
         ""turns"": [
          {
           ""speaker"": ""talker"",
           ""text"": ""Lead, permission to say something stupid?""
          },
          {
           ""speaker"": ""lead"",
           ""text"": ""You've never asked before."",
           ""delay"": 0.9
          },
          {
           ""speaker"": ""talker"",
           ""text"": ""Never mind, then."",
           ""delay"": 1.0
          }
         ],
         ""onCombatStarted"": [
          {
           ""speaker"": ""lead"",
           ""text"": ""Save it. They're here."",
           ""delay"": 0.2
          }
         ]
        },
        {
         ""id"": ""built-fuel-check"",
         ""conditions"": {
          ""aliveMin"": 2
         },
         ""roles"": {
          ""a"": ""wingman""
         },
         ""turns"": [
          {
           ""speaker"": ""lead"",
           ""text"": ""Fuel state.""
          },
          {
           ""speaker"": ""a"",
           ""text"": ""Enough to get there."",
           ""delay"": 0.8
          },
          {
           ""speaker"": ""lead"",
           ""text"": ""And back?"",
           ""delay"": 0.7
          },
          {
           ""speaker"": ""a"",
           ""text"": ""...Enough to get there."",
           ""delay"": 1.3
          }
         ]
        },
        {
         ""id"": ""built-again"",
         ""conditions"": {
          ""met"": true,
          ""aliveMin"": 2
         },
         ""roles"": {
          ""a"": ""wingman""
         },
         ""turns"": [
          {
           ""speaker"": ""a"",
           ""text"": ""It's the same one as last time, isn't it?""
          },
          {
           ""speaker"": ""lead"",
           ""text"": ""It is."",
           ""delay"": 1.0
          },
          {
           ""speaker"": ""a"",
           ""text"": ""Good."",
           ""delay"": 1.2
          }
         ]
        }
       ],
       ""chatterFight"": [
        {
         ""id"": ""built-count"",
         ""conditions"": {
          ""aliveMin"": 3,
          ""lossesMin"": 1
         },
         ""roles"": {
          ""a"": ""wingman"",
          ""b"": ""otherWingman""
         },
         ""turns"": [
          {
           ""speaker"": ""lead"",
           ""text"": ""Check in.""
          },
          {
           ""speaker"": ""a"",
           ""text"": ""Here."",
           ""delay"": 0.5
          },
          {
           ""speaker"": ""b"",
           ""text"": ""Still here."",
           ""delay"": 0.4
          },
          {
           ""speaker"": ""lead"",
           ""text"": ""...All right. Keep going."",
           ""delay"": 1.6
          }
         ],
         ""onSpeakerLost"": [
          {
           ""speaker"": ""lead"",
           ""text"": ""Say again? ...Say again!"",
           ""delay"": 0.6
          }
         ]
        },
        {
         ""id"": ""built-good"",
         ""conditions"": {
          ""aliveMin"": 2,
          ""respectMin"": 0.35
         },
         ""roles"": {
          ""a"": ""wingman""
         },
         ""turns"": [
          {
           ""speaker"": ""a"",
           ""text"": ""They're not supposed to be this good.""
          },
          {
           ""speaker"": ""lead"",
           ""text"": ""Nobody told them that."",
           ""delay"": 1.0
          }
         ]
        }
       ]
      }";
}
