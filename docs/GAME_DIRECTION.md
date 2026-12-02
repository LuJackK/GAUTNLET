# Game direction

Status: proposal, November 2026. Nothing here is built yet unless it says so. The ideas below can be swapped, combined or dropped; the point is to give the next few months of work one direction instead of several half-directions.

## In one paragraph

GAUNTLET becomes a first-person **platform fighter**. You win by knocking the enemy player, or the enemy team, off the stage, not by draining their health. Damage builds up and makes every hit launch you further. A match is a few rounds; each round is a 3-stock elimination on a new stage, and between rounds you change your build. Everyone shares one base kit (movement, rocket glove, parry), and asymmetry comes from loadouts, augments and the power-ups players fight over on the stage, not from separate hero kits.

## Decisions

| | Decision |
|---|---|
| Genre | Platform fighter: ring-outs, stocks, damage scales knockback |
| Win condition | Eliminate the enemy player or team (run out of stocks) |
| Characters | One shared base kit. No hero kits. Asymmetry through loadouts, augments and power-ups |
| Modes | Free-for-all and teams. The lobby already supports both (teams off, or 2 to 4) |
| Match structure | Several rounds of 3-stock elimination; the map changes each round; build customisation between rounds |
| MOBA | Parked (see the end) |

## The problem this direction has to solve

In the current version fights sometimes turn into a monotone slugfest: when both players pick the same playstyle, they trade the same hits until one runs out. Separate hero kits would fix that but cost a lot of design and balance work for a small team. Instead, every system below is judged by one question: **does it make two players with the same base kit play differently, or fight over something other than each other?**

Levers, roughly from cheapest to most expensive:

- Knockback and ring-outs themselves. Position matters (who is near the edge), so a fight is about space, not only about trading hits.
- The rocket fist, which creates windows where one player is disarmed.
- On-stage objectives and power-ups that pull players apart and make them choose where to be.
- Between-round augments that push builds in different directions.
- Loadouts: choosing variants of base abilities (see Loadouts).

## Damage and knockback

- Each player has an accumulated damage value instead of health. It starts at zero each stock.
- A hit's knockback grows with the target's damage: something like `knockback = base + damage × scaling`, with `base` and `scaling` set per attack. The exact curve is a tuning question; it should stay a simple formula of values that already live in `MoveData` and config, so it is deterministic.
- A player is out when they cross the stage's blast zone (a volume around the stage), not when their damage reaches a number.
- **Damage is shown by the colour of the player's name**, shifting from neutral toward a hot colour as damage rises. This has to read against every palette, including Colour-blind safe; a number or bar next to the name may still be needed.
- The player can see the exact percentage of damage they took

### Hitstun ("ragdoll") and recovery

- A launching hit takes control away for a window: the player flies and cannot act. After the window they can use abilities to recover (jump, dash, rocket, jetpack, wall jump, mantle).
- The window can be dynamic: longer with more damage or a stronger hit, shorter with augments, capped so it never feels like losing control for good.
- Open: can the launched player influence their trajectory at all during hitstun (a little steering, like directional influence in other fighters)? Some influence makes being launched feel less helpless; none is simpler and easier to keep deterministic.
- Open: what happens when a launched player hits a wall or floor: bounce, slide, stop, or a timed input to recover ("tech")? Bounce surfaces already exist in movement.

### Why this is the biggest risk

Knockback has to work with prediction and rollback, and it has to interact sensibly with every movement option. This could block the whole direction if it gets too complicated, so it should be prototyped first.

What the code does today (see `MOVEMENT.md`):

- Knockback from melee and blasts is applied on the host only (`SurfCharacter.ApplyKnockback`), on a fresh tick, and the hit player learns of it from the next reconcile. Every hit costs a correction. In a game where most hits launch someone, that will be most of the corrections in a match.
- Everything the next tick depends on has to live in `MoveData`.

What that means for the design:

- The "ragdoll" must be a **simulation state in `MoveData`** (hitstun timer, launch velocity, any bounce count), stepped by the movement code. The floppy body is presentation only: `CharacterRenderer` can play a ragdoll or tumble animation, but no PhysX ragdoll may feed back into the simulation.
- The launch should be one velocity set at hit time, after which ordinary movement code (gravity, drag, collision) carries the player. Fewer special cases in flight means fewer places for machines to disagree.
- Wall detection and mantle start are already the most fragile code for determinism (`SurfController.DeadlockWalls.cs`). Letting a launched player wall-jump or mantle out of hitstun adds more threshold tests at high speed. Either keep wall and mantle off during hitstun, or take a paired capture specifically for launched players hitting walls.
- Decide early whether hitstun cancels an active dash, slide, melee charge, slam or jetpack, and write it down as a rule, not per-ability exceptions.

Suggested spike before any content work: add damage, the knockback formula, a hitstun state and a blast zone to the gym, launch players into walls, ledges and platforms, then run a paired LAN capture through `trace_report.py --gate`. If that passes with no class B or C divergences, the direction is safe to build on.

## Stages

- Ledges and platforms. Most platforms can be **jumped up through** from below (one-way platforms).
- Dropping down through a platform: unknown whether it is feasible yet. Needs an input (crouch on a platform?) and a rule for when the platform stops colliding, kept in `MoveData`.
- Blast zones on every side. Because the game is first person in 3D, players need to know where the edges are and how close they are to them: visible boundaries, edge warnings, maybe a cue when you are launched toward one.
- Open: the camera during hitstun. Spinning a first-person camera with the body will be disorienting; keeping it steady and showing the tumble another way is probably better.
- World geometry is assumed static by replay today. Moving platforms or stage hazards that move would need world rollback first (`WORLD_ROLLBACK_IMPLEMENTATION.md`).

## Teams and free-for-all

- Team games already colour players by team. Area attacks (rocket blasts, slam shockwaves, crate impacts) also need team colour, so players can tell at a glance whether a blast can hurt them.
- There is no friendly fire rule: a team-mate's hit does nothing. Open: should a team-mate's hit still cause knockback? Knocking an ally to safety (or off the stage) is interesting, but should be a rule, not an accident.

## Rocket fist (new base ability)

Launch the metal fist out of the rocket glove. Only the fist flies; the glove stays on.

- **Charge.** Holding before release charges the shot. Charging increases one of: blast radius, velocity, damage or range. Open: does the charge scale one fixed stat, or is the stat a loadout choice (one player's fist is a slow wide blast, another's a fast long sniper shot)? The loadout version is a cheap source of asymmetry.
- **Without the fist**, the melee charge does no damage, or only a little. The glove's rockets still work, so the player can still propel themselves with it.
- **Getting it back.** The fist lands and stays where it is. Walk close to it to pick it up. The pickup range grows the longer it has been lying there, and after long enough it flies back to the player by itself.
- **Cooldown.** The launch has its own cooldown, and picking the fist up does not reset it. So a quick pickup gives back melee damage, not another shot.
- We already have an existing implementation for the rocket launch and explosion with knockback. 

Why it helps: firing the fist is a commitment. It opens a window where the shooter is disarmed, gives the other player a reason to push in, and gives the shooter a reason to move toward a spot on the stage. Two players with the same kit end up in different states.

Netcode: the fist can follow the existing rocket pattern: its state (`attached / flying / landed / returning`, position, velocity, timer) lives in its owner's `MoveData` and is stepped with a sphere cast against world geometry. Hitting players stays host-only, like the rocket.

Open:

- Does the rocket fist replace the current experimental Rocket ability, or sit next to it?
- Can other players interact with a landed fist (punch it away, stand on it, pick it up to deny it)?

## Loadouts

A loadout is a few choices made before a round from variants of the base abilities, not a different character. Examples:

- Which stat the rocket fist's charge scales.
- Punch variant: the standard punch or the charge punch.
- One movement option chosen from a short list (jetpack, extra air jump, stronger dash).
- One ability slot from the experimental set (slam, rocket).

This overlaps with augments. A possible split: loadouts change *what* you have, augments change *how good* it is.

## Rounds and augments (match progression)

- A match is several rounds. Each round is a 3-stock elimination on a new stage.
- Between rounds every player customises their build with augments. Augments can:
  - make certain power-ups stronger when picked up on the stage,
  - grant a power-up permanently or at the start of each stock,
  - improve base abilities, movement or damage,
  - unlock new abilities (see below).
- Open: how augments are earned (everyone picks one each round, the loser of a round picks extra, a shop with round currency) and whether they are visible to opponents. Catch-up for the player losing the match is worth considering so one bad round does not decide the match.

## On-stage objectives and power-ups

Power-ups on the stage give players something to fight over besides each other. The pickup system already exists (`Assets/Scripts/Gameplay/Pickups/PICKUP_SYSTEM_ARCHITECTURE.md`): spawn locations with timers and pools, touch or punch claiming, and buffs like shield, parry break, jetpack fuel and fast melee. These ideas build on it:

- **Spawn pads.** A visible pad where a power-up will appear, so everyone knows where to go and roughly when. The existing `PickupSpawnLocation` already does most of this; it needs a visible pad and a countdown.
- **Drop crates.** Crates fall from above at random spots, with an indicator on the ground showing where they will land. Being under one when it lands does damage and a lot of knockback. Once landed, a crate can be a punchable that holds a power-up.
- **Punchable objectives with parry interaction.** An objective that is claimed or damaged by punching it (`IPunchable` already supports this). Parrying next to it blocks punches on it: if a player is parrying while touching or overlapping the objective when someone else punches it, the punch is parried. The parry's range could extend to cover the objective. This makes guarding an objective a real role, and gives parry a use beyond reacting to a player.
- Random pickups, a slot machine like qualtity to activate gambling addictions in our players, with high rolls giving insane rewards. slots spin in the top bar. 

Open: whether objectives are worth fighting over in free-for-all, where a third player can punish the two fighting over a crate. That may be fine; it is how free-for-all platform fighters play.

## New abilities

Abilities that could come from power-ups or augments rather than being in every base kit:

- **Slam down.** Drop straight down hard, like a crate, and hit everything below on landing (in the spirit of a down-special that turns the character into a falling weight). The experimental Slam (R, hold and release) already dives and sends a shockwave; this could be a variant of it that drops vertically, falls faster, and launches hard. It is also a recovery risk: used off the stage, it is a fast way to lose a stock.

More will come; the rule for adding one is the same as above: it should make players play differently, and its state must fit in `MoveData`.

## Parked: MOBA

A MOBA with neutral objectives and allied NPCs was considered. A lane-and-tower MOBA is not the direction. Some of its pieces can still appear in the platform fighter: neutral objectives (crates, punchables) are already part of this proposal, and allied NPCs could come later as a power-up or a mode. Revisit only if the platform fighter does not work out. Guilty gear 2 Overture

## Distribution, playtesting and server hosting

The design above only gets validated by playing it with other people, often. Today that means sending builds around and playing on a LAN. The goal is a setup where anyone with a link can join a test, and a new build reaches every tester without them downloading a patch.

### Goals

- Testers join from a link, with nothing to install, and always get the newest build.
- There is always a server online to join, not only when one of us is hosting.
- Getting a build to testers is one command or one push, not a manual job.
- The LAN workflow keeps working for determinism captures and local play.

### A browser (WebGL) build

Very appealing for iteration: refreshing the page is the update. But it is not just a build target switch, and several parts of the current code will not run in a browser:

| Issue | Why | What to do |
|---|---|---|
| Transport | Browsers cannot open UDP sockets. Tugboat (the current transport, UDP) does not work in WebGL. | Use a WebSocket transport (FishNet's Bayou) for browser clients. The server listens on both through Multipass, which is already in the project, so desktop clients keep Tugboat. Check that Bayou supports the FishNet version in the project. |
| No browser hosting | A browser cannot accept incoming connections, so a WebGL player can never be the host. | Browser players always join a dedicated server. The dedicated server already exists (`-server`, Linux build). |
| Secure WebSockets | A page served over HTTPS (itch.io, any real host) may only connect to `wss://`, so the server needs a TLS certificate and a domain name. | Terminate TLS on the server or behind a reverse proxy (Caddy or nginx with a Let's Encrypt certificate) in front of Bayou. |
| TCP, not UDP | WebSockets run over TCP. One lost packet holds back everything after it until it is resent, so under packet loss state arrives in bursts and there are more and bigger corrections. On a good connection this is mostly fine; on Wi-Fi or long distances it is noticeably worse than UDP. | Accept it for playtests, and measure it (corrections per minute, desktop vs browser on the same server). WebRTC data channels would allow UDP-like unreliable delivery but need a third-party transport and a signalling server; only worth it if WebSockets turn out to be a problem. |
| Threads and sockets in our code | WebGL has no `System.Threading` threads and no `System.Net.Sockets`. `LanDiscovery` (UDP broadcast and a thread), `NetcodeTraceRecorder` (writer thread) and `SessionCaptureCoordinator` (sockets, threads) use both. | Leave them out of the WebGL build with `#if !UNITY_WEBGL`. A browser cannot find LAN games anyway; it joins a known server address or a server list fetched over HTTP. |
| Determinism | The browser client runs WebAssembly, with PhysX compiled for wasm, against a native server. That pairing has never been captured. Because the server has authority, a mismatch shows up as corrections, not as a split game, but it would be extra corrections all the time. | Take a paired capture with a browser client against a native server once it runs. The recorder cannot write files in a browser as it is now, so it needs to upload its bundle over HTTP or WebSocket instead. |
| Input | First-person mouse look needs pointer lock, and the browser always releases pointer lock on Escape. Our Escape overlay clashes with that. Browsers also block audio until the first click. | Open the overlay when pointer lock is lost, and lock the pointer again on click. Start audio from a "click to play" screen. |
| Performance and size | WebGL is single-threaded and slower than a desktop build, and memory is limited. URP works, but heavy post-processing and shadows may need a lighter quality tier for the web. Builds are large, and Brotli compression needs the web server to send the right headers (itch.io handles this). | Add a web quality setting. Measure frame rate in the gym and the biggest map before committing. |

Recommendation: **spike it before committing** (a day or two). Build the gym for WebGL with Bayou, run the Linux dedicated server with Multipass (Tugboat + Bayou) on a cheap VPS, put the WebGL build on itch.io (private page), and play a match desktop vs browser over the internet. Look at three things: does it run at a playable frame rate, does mouse look feel right, and how do corrections compare with a desktop client. If any of those fail, keep the browser build for casual "try it" tests and run serious tests on desktop.

Desktop builds stay in any case. They are the reference for feel and determinism, and they are the fallback if WebGL does not work out.

### Desktop builds without manual patches

Even without WebGL, testers do not need to download a build by hand each time:

- **itch.io with butler**: `butler push` uploads only what changed, and the itch app updates installed testers automatically. Private or restricted pages work for closed tests. The WebGL build can go on the same page.
- **Steam Playtest** later, when there is a store page: automatic updates and an easy way for strangers to sign up.

### Server hosting

- **Where**: a small Linux VPS (Hetzner, OVH, DigitalOcean or similar). A few euros a month is enough for one or two playtest servers at 8 players. Pick a region close to most testers; a second region can come later.
- **What runs**: the existing Linux Dedicated Server build (`DedicatedServerBuild.BuildBatch -serverBuildTarget linux`), run as a service so it restarts after a crash or reboot. Docker is optional, but it makes redeploying and running several servers on one box (different ports and maps) simpler.
- **Ports**: Tugboat's UDP port (7770) for desktop clients, and a TCP port for Bayou behind TLS for browser clients. Open both in the VPS firewall.
- **Finding the server**: LAN discovery does not reach across the internet. Short term, a fixed address in the Join screen (or a "Join test server" button) is enough. Later, a tiny server list: each server sends a heartbeat to a small HTTP endpoint, and clients fetch the list.
- **Version matching**: a client and a server from different builds will break each other in confusing ways. Send a build version when connecting and reject mismatches with a clear message ("the server has a newer build, refresh the page").
- **Logs**: keep the server's log (`-logFile`) on disk, so a bug report from a tester can be matched to what the server saw.
- **Out of scope for now**: matchmaking, accounts, servers that start on demand. Hosted services (Edgegap, Unity Multiplay or similar) cover those if they are ever needed.

### Automating it

- A GitHub Actions workflow builds the WebGL client and the Linux server on a push to a playtest branch, or on a tag. GameCI provides Unity build actions; it needs a Unity license stored as a repository secret.
- The workflow pushes the client to itch.io with butler, copies the server build to the VPS and restarts the service. Clients and server go out together, so versions always match.
- Until that exists, a local script that does the same steps is fine.

### Order

This runs alongside the gameplay work below, not after it:

1. Version check on connect, and the "join test server" address.
2. Dedicated Linux server on a VPS, desktop clients over Tugboat, desktop builds through itch.io and butler. That alone is enough for remote playtests.
3. WebGL spike: Bayou through Multipass, TLS, `#if` guards on the LAN and capture code, pointer lock and audio. Decide whether to keep it from the spike's results.
4. CI build and deploy.
5. Server list, more regions, only once there are enough testers.

## Suggested order

0. **Playtest pipeline**, in parallel with everything below: see Distribution, playtesting and server hosting.
1. **Knockback spike.** Damage value, knockback formula, hitstun state, blast zones, in the gym. Paired LAN capture must pass `--gate`. This decides whether the direction holds.
2. **Stage basics.** One-way platforms, ledges, blast zone visuals, damage colour on names. Rework one map into a stage.
3. **Stocks and rounds.** 3-stock elimination, round end, map change between rounds, in free-for-all and teams.
4. **Rocket fist.** Replace or join the experimental rocket.
5. **Stage objectives.** Spawn pads, then drop crates, then punchable objectives with the parry rule. A prototype of the drop crate as a punchable with the parry rule is in `Gameplay/Objectives/` (December 2026; `PICKUP_SYSTEM_ARCHITECTURE.md`, "Drop crates").
6. **Between-round builds.** Augments first, loadouts once there is enough to choose from.
7. **New abilities** through augments and power-ups, starting with slam down.

## Open questions

- Knockback curve, hitstun length and how it scales; how much (if any) control during hitstun.
- What a launched player does on hitting a wall or floor.
- Drop-through platforms: possible, and with what input?
- How far the name colour can carry damage, versus also showing a number.
- Rocket fist: fixed charge stat or loadout choice; replaces the rocket or not; can others interact with a landed fist.
- How augments are earned and whether they are public.
- Friendly knockback with friendly fire off.
- Number of rounds in a match and how a match is won (most rounds, first to N).
- Whether the browser build is good enough for real playtests, or only for casual ones (decided by the WebGL spike).
- Server region for the first remote playtests.
