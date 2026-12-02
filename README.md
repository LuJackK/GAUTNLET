# GAUNTLET

A multiplayer first-person melee arena game in Unity 6 (6000.3.2f1), networked with FishNet. Movement starts from Deadlock's movement rules and is tuned from there; heavy melee and parry are the game's own mechanics.

## How a tick runs

1. The menu hosts a lobby or joins one (`GameSession`, `Lobby`). The lobby is the `LobbyHub` scene, where everyone can already move and fight. The lobby owner starts the match, which loads the map for everyone, and can bring everyone back to the hub. With a map scene open in the editor, pressing Play starts a local host on it directly, with no lobby.
2. `PlayerSpawnService` spawns each player once the hub or the map is up and they have loaded it, on a spawn point (their team's, if the scene has any) and in their colour, and again after every scene change.
3. Each FishNet tick, `NetworkedCharacter` collects the owner's `InputFrame` (`LocalInputCollector`) and runs it through FishNet's replicate call, on the owner and on the host.
4. `SurfCharacter.SimulationTick` applies the input to `MoveData`: parry and melee state, crouch stance, then `SurfController.ProcessMovement`, then melee hits (host only).
5. The host sends its `MoveData` back each tick. The owner restores it and FishNet replays the inputs since (`NetworkedCharacterPredictionReconcileService`, `RollbackManager`).
6. `CharacterRenderer` and the VFX and sound controllers read `MoveData`. They never write it.

Everything the next tick depends on lives in `MoveData`. That is the rule that makes prediction and rollback work.

## Where things are

| Path | What |
|---|---|
| `Assets/Scripts/Gameplay/Player/Movement/` | The simulation: `SurfCharacter*` and `SurfController*` (partial classes split by concern), `MoveData`, `MovementConfig` |
| `Assets/Scripts/Gameplay/` | Input, combat hitboxes, pickups, presentation |
| `Assets/Scripts/Multiplayer/Lobby/` | The lobby (players, teams, rules, match start) and LAN discovery |
| `Assets/Scripts/Multiplayer/Player/` | Prediction, reconcile, spawning, ownership |
| `Assets/Scripts/Multiplayer/Player/Diagnostics/` | Paired LAN capture recorder (F9 panel) |
| `Assets/Scripts/Multiplayer/Server/` | The dedicated (server-only) process |
| `Assets/Scripts/Multiplayer/World/` | World rollback experiment; not wired into live play |
| `Assets/Scripts/Shared/` | Collision sweeps |
| `Assets/Scripts/UI/` | Menus, overlays and settings (UI Toolkit, one persistent panel: `UIRoot`); the uGUI HUD readouts in `Hud/`. How to add a screen: its `AGENTS.md` |
| `Assets/UI/` | The Arena UI kit (styles, placeholder art, the artist list `ASSETS.md`) and `Gauntlet/Gauntlet.uss`, the game's own styles |
| `Assets/Tests/ReplayHarness/` | Play-mode tests |
| `Assets/Resources/NetworkManager.prefab` | The session's configuration: transport, player prefab, spawnable prefabs, player materials and colour palettes, music |
| `Assets/Prefabs/Player/Player.prefab` | The player. Movement tuning lives on it |
| `Assets/Prefabs/` | `Effects/`, `Pickups/`, `Environment/`; `Unused/` holds prefabs nothing references |
| `Assets/Scenes/` | `MenuScreen`; `Maps/` (playable, and `LobbyHub`, the lobby scene); `Dev/` (gym and test scenes); `Recovery/` (old editor recovery scenes; four of them reference the deleted FishNet demo NetworkManager and open with a missing prefab) |
| `Assets/Art/`, `Assets/Audio/` | Models, materials, textures, shaders, animations; music and sound effects |
| `Tools/NetcodeDiagnostics/` | `trace_report.py`, the capture analyzer |
| `Tools/Server/` | Rented test server (setup, systemd unit, deploy) and tester builds on itch.io; see its `README.md` |
| `Research/DeadlockMovement/` | Where the movement baseline comes from |

Each of `Gameplay`, `Multiplayer`, `Shared` and `UI` has an `AGENTS.md` with the detail for that folder.

## Scenes and startup

- The NetworkManager is a prefab in `Resources`, created on demand by `GameSession.EnsureNetworkManager()`. No scene contains one. To change the player prefab, edit the PlayerSpawner on that prefab.
- A map is a scene with `SpawnPoint` objects. It needs no player, camera, EventSystem or bootstrap object. Press Play with it open and you are hosting it alone. A spawn point's `Team` (0 to 3) reserves it for that team in a team match; -1 is open to anyone. A map with no team points spawns everyone anywhere. A player who leaves the map's blast zone (`BlastZone`) is rung out. In the hub they just respawn; in a match it costs one of their stocks (3 by default), and with none left they are eliminated: their character is removed and they do not respawn until the next round (`MatchState`). A map without a blast zone gets one fitted around its level geometry (`MOVEMENT.md`, "Blast zones").
- To make a map hostable from the menu, add it to the build's scene list and to the `MapCatalog` on the `MenuController` object in `MenuScreen` (name and preview image). The lobby owner's map button cycles through every scene in the build's list except `MenuScreen` and `LobbyHub`, then **Random**, then the session's pool if it has one (`-mappool`).
- **Random** (on the map button, and as a card in the menu's map select) lets the server pick the map when the match starts (`MapPicker`): any map in the build except `Tutorial` and anything under `Assets/Scenes/Dev/`, never the map just played while there is another. A pool does the same from a chosen list. The lobby, and the Join list, show "Random" until the match loads, then the map picked. Every map can take any number of players (players share spawn points), so the pick does not look at the player or team count.
- `LobbyHub` (`Assets/Scenes/Maps/`) is built by **GAUNTLET > Blockout > Rebuild Lobby Hub**, or `-executeMethod BlockoutKit.BuildLobbyHubBatch`: a walled square with a stage, corner platforms, boxes, a bounce pad and two spawn points per team on each side. It is in the build's scene list but not in the map select list.
- Escape closes the top menu or dialog; with none open over gameplay it opens the pause menu (Resume, Lobby, Return to lobby for the lobby owner during a match, Settings, Main menu, Quit). Tab opens the lobby overlay in the hub; during a match it is the scoreboard instead: the round, each team or player with their stocks, round wins and ping, the lobby owner marked with a gold crown, and Leave (the rules are fixed once the match starts, so it does not show them).
- **Settings** (main menu and pause menu): mouse sensitivity, invert look, field of view, key bindings (two keys per action), display mode, resolution, v-sync, frame limit, quality, and master, music, effects and interface volume. They apply and save at once (PlayerPrefs, `GameSettings` and `KeyBindings`).

## Sessions, lobbies and teams

- **Host** picks a map, then opens a lobby: the host and everyone who joins arrive in the lobby hub with characters, and can move and fight there (team-mates cannot hurt each other, as in a match). **Tab** opens the lobby overlay: the roster, teams and rules; everyone can set their name and, in a team game, their team (in the lobby only; teams are fixed once the match starts). The **lobby owner** also sets the rules (map, max players 2 to 32 (default 8), teams (off, or 2 to 4)), kicks players, and presses **Start match**, which loads the map for everyone and respawns them there. During the match the owner's Escape menu (and the Tab overlay) has **Return to lobby**, which brings everyone back to the hub (`Lobby.ServerReturnToLobby`, which the end of a match calls too).
- Who owns the lobby: on a player host, the host; on a dedicated server in lobby mode (`-lobby`), the first player to join, and when the owner leaves, the next player by join order; nobody when the lobby is empty (`LobbyRoster.UpdateOwner`). Every change is a request to the server, the host's own included, and the server ignores (and logs) one from anyone but the owner.
- Leaving a session, or being kicked or disconnected, from the hub or a map goes back to the main menu with the reason.
- **Join** opens the server browser. Games on the local network show up by themselves (UDP broadcast on port 47777), with an address field for anything else (`address` or `address:port`; a host name works as well as an IP; without a port it is the game's own, 7770). Each game shows its map, players, mode and state; one that needs a password is marked `[password]` (type it in the password field on the same screen first), and one running another build or protocol is greyed out with its build. On Windows, two servers on one machine are both listed only while a network adapter is up: with no network, only one of them answers.
- **Join test server** connects to the rented test server, whose address is set once on the `TestServerConfig` component of the NetworkManager prefab (`-testserver host:port` overrides it, `-jointestserver` presses the button at start). The password field next to it is remembered and sent with every join. Setting up that server and giving testers a build: `Tools/Server/README.md`.
- Every connection passes a login check first (`GauntletAuthenticator`): the same network protocol (`NetProtocol.Version`, bumped by hand when the network format changes), the same build (the git short hash, `-dirty` for uncommitted changes, shown in the menu's bottom-right corner; the editor is `editor` and may join any build of the same protocol, except a dedicated server without `-allowmismatch`), the join password if there is one, and room in the session. A refusal is shown on the menu with the reason ("The server runs build abc1234, you have def5678", "Wrong password", "The server is full"). A connection that has not passed within 5 seconds is dropped, and one address gets 5 attempts per 10 seconds. A player host sets the password on the lobby screen.
- The server bounds every remote client's input before simulating it (stick range, pitch limit, yaw wrap, press edges, the sender's own character; `InputSanitizer`) and kicks a connection after 30 corrected frames. Input a real client produces passes unchanged.
- Someone joining during the lobby phase is sent to the hub; someone joining a match in progress is sent the map and spawned into it while nobody has lost a stock yet; after that they watch (no character) until the next round. Leaving a match counts as being eliminated. A dedicated server's match runs from the start, unless it is started with `-lobby`.
- A match is played in rounds (`RoundController`). Each round starts with a countdown (3 s) during which nobody has a character; everyone is spawned when it ends. The last player (or team) with stocks wins the round; if the last ones are rung out on the same tick, the round is a draw and scores nothing. After a pause (4 s) the next round loads the next map: the same one again with a specific map, a new pick with Random or a pool. The first to win 2 rounds (the default) wins the match; after the results (6 s) everyone goes back to the hub, or, with no hub (a dedicated server without `-lobby`, direct play), a new match starts. Someone playing alone has no countdown and no round end: the round restarts when a second player arrives or when they run out of stocks. Stocks and rounds are lobby rules (`LobbySettings.stocks`, `rounds`, `roundWinRule`: first to N or best of N); there is no lobby screen control for them yet, only `-stocks`, `-rounds` and `-bestof` on a server. Only the Tab scoreboard shows the round (no HUD readout yet).
- In a free-for-all each player wears their own colour of the palette (by lobby slot); in a team game everyone on a team wears the team's colour. Hits from team-mates do nothing.
- Palettes are on `PlayerMaterialManager` (NetworkManager prefab). With none authored, three are built in (Classic, Colour-blind safe, Neon); every session uses the first (`PlayerMaterialManager.DefaultPalette`). A colour with no materials of its own is made by recolouring the template player set (`PlayerColorizer`); Classic's blue and red are the authored sets.
- The player limit is enforced by the transport. 32 is the most we claim to support: every player's state goes to every other player each tick, so bandwidth grows with the square of the count.

## Documents

- `docs/GAME_DIRECTION.md`: where the game is heading (platform fighter, knockback and ring-outs, rounds and builds, stage objectives). A proposal, not a description of the current code.
- `docs/CI.md`: the GitHub Actions workflow (play-mode tests, Linux server build) and its one-time setup.
- `docs/ROUNDS_PLAN.md`: the work plan for rounds, stocks, random maps and lobbies: what is done, what is next, and the open questions.
- `MOVEMENT.md`: the movement system, how to tune it, and how to add state safely.
- `MOVEMENT_DETERMINISM_PHASE1_RUNBOOK.md`: how to take a paired LAN capture. What it has shown so far, and how to read the result, is under Determinism in `MOVEMENT.md`.
- `NETWORK_IMPLEMENTATION_OPTIONS.md` and `WORLD_ROLLBACK_IMPLEMENTATION.md`: the open netcode architecture question.
- `docs/LAN_NETCODE_DIAGNOSTICS_PLAN.md`: the plan behind the paired capture tool.
- Superseded plans and audits are no longer in the working tree. They are in git history under `docs/legacy/` and do not describe the current code.

## Running a dedicated server

A server-only process has no local player. It listens, loads the map, and simulates whoever joins; clients join it by address (or with Join test server). It does not answer LAN searches unless started with `-lan`. To run one on a rented Linux machine, see `Tools/Server/README.md`.

Any player build is a server when started with `-server`:

```bash
Builds/Server-Windows/GAUTNLET.exe -batchmode -nographics -server -logFile - -port 7770 -map Map1-a -maxplayers 16 -teams 2
```

| Argument | Default | |
|---|---|---|
| `-server` | | Required, except in a Unity Dedicated Server build |
| `-port <n>` | 7770 (the transport's) | UDP port to listen on |
| `-map <scene>` | `Map1-a` | Must be a scene in the build. `-map random`: the server picks a map from the build at start (and for each later match in `-lobby`, never the same one twice in a row) |
| `-mappool <A,B,...>` | none | Comma-separated maps to pick from at random, as `-map random` does. Every one must be a playable scene in the build. Not together with `-map random` |
| `-maxplayers <n>` | 8 | 1 to 32 |
| `-name <text>` | `GAUNTLET server` | Name shown in LAN searches |
| `-teams <n>` | 0 (free-for-all) | 0, or 2 to 4 |
| `-stocks <n>` | 3 | Stocks per player per round, 1 to 99 |
| `-rounds <n>` | 2 | Rounds a player or team must win to win the match (first to N), 1 to 99 |
| `-bestof <n>` | | Best of N instead: at most N rounds, ends as soon as nobody can catch the leader (sudden death on a shared lead). Not together with `-rounds` |
| `-password <text>` | none | Join password. The `GAUNTLET_PASSWORD` environment variable does the same without putting it on the command line. Never logged |
| `-lan` | off | Answer LAN searches (UDP 47777). Leave it off on an internet server |
| `-nodiscovery` | | Do not answer LAN searches; the default now, kept so old command lines work, and wins over `-lan` |
| `-allowmismatch` | off | Let editor clients past the build check (the protocol must still match) |
| `-diagnostics` | off | Allow the paired capture tool's sockets and threads (development builds only; the capture tool does not exist in release builds) |
| `-lobby` | off | Start in the lobby hub and wait: the first player to join owns the lobby, sets the rules and map, and starts the match. `-map` is the map the lobby starts with. Without it the match runs from the start, as before |

The process exits with code 1 if it cannot start (bad argument, unknown map, port in use). Once clients can join it logs `[DedicatedServer] Ready.` with its build id, port, whether a password is set and whether diagnostics are on (the deploy check waits for this line).

Builds: **Tools > Dedicated Server** in the editor, or from a shell with the editor closed:

```bash
"C:/Program Files/Unity/Hub/Editor/6000.3.2f1/Editor/Unity.exe" -batchmode -quit -projectPath . -executeMethod DedicatedServerBuild.BuildBatch -serverBuildTarget windows -logFile -
```

`-serverBuildTarget windows` builds the ordinary player plus `run-server.bat` into `Builds/Server-Windows`. `linux` (the default) makes a Unity Dedicated Server build in `Builds/Server-Linux`, which needs no flags; it switches the editor's active platform to Linux and needs the Linux Dedicated Server Build Support module.

The Windows client for testers: **Tools > Client > Build Windows Client**, or `-executeMethod ClientBuild.BuildBatch` (into `Builds/Client-Windows`). Every build writes its build id into the player and next to it as `build-id.txt`.

## Running the tests

Close the editor first, then:

```bash
"C:/Program Files/Unity/Hub/Editor/6000.3.2f1/Editor/Unity.exe" -batchmode -nographics -projectPath . -runTests -testPlatform PlayMode -testFilter Fragsurf.ReplayHarness -testResults TestResults/run.xml -logFile TestResults/run.log
```

```bash
python Tools/NetcodeDiagnostics/test_trace_report.py
```

GitHub Actions runs the play-mode tests on every push and pull request to `main` (`.github/workflows/unity.yml`); the one-time license setup is in `docs/CI.md`.

The tests cover what would break silently: the rollback and reconcile contract, the state wire format, the collision motor, and one case per movement mechanic. Whether two machines stay in sync is checked with a paired capture, not a unit test: follow the runbook, then run `trace_report.py` with `--gate` on the two bundles.
