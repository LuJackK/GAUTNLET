# Rounds, stocks, random maps and lobbies: work plan

Status: December 2026. The plan for getting from today's code to round-based 3-stock elimination on random maps, with lobbies and discovery that work. It is split into tasks that each fit one agent session (each needs roughly 150k to 250k tokens of context: the README, the `AGENTS.md` files and the code it touches). The overall direction is in `GAME_DIRECTION.md`.

## Where it stands

| Task | What | State |
|---|---|---|
| A | Stocks and elimination (server) | Merged into `main`. **Not compiled or tested yet** |
| B | Random maps | Merged into `main`. **Not compiled or tested yet** |
| E | Lobby and discovery hardening | Merged into `main`. **Not compiled or tested yet** |
| CI | Unity CI on GitHub Actions (`docs/CI.md`) | Merged. Needs the `UNITY_LICENSE`, `UNITY_EMAIL` and `UNITY_PASSWORD` secrets before it can run |
| 0 | Verify A, B, E and the round rules in Unity | **Next.** CI does this once the secrets are added, or a machine with Unity 6000.3.2f1 |
| C | Round flow | Rules model (C1) and wiring (C2) done on a branch: `RoundController`, in-match map change, round broadcast, countdown freeze. **Not compiled in Unity**; pure parts tested under dotnet. Open questions below still unanswered: defaults kept |
| D | Match HUD and spectating | Not started. Needs C (reads `RoundController.State`) |
| F | Internet server list | Not started, optional, independent |

A, B and E were written on a machine without Unity. All three were reviewed by reading only. E also compiled its Unity-free files with dotnet and ran LAN discovery over real sockets. `NetProtocol.Version` is 6 after C2 (5 before); `LanDiscovery.Protocol` is 3 (2 before).

```
A ─┐
B ─┼─► 0 (verify) ─► C ─► D
E ─┘                (F any time)
```

## 0. Verify the merged work (next)

1. Open the project in Unity 6000.3.2f1 and fix any compile errors.
2. Close the editor and run the play-mode tests (README, "Running the tests"). New or extended: `StockTests`, `MapPickerTests`, `LobbyTests`, `DedicatedServerTests`, `LoginCheckTests`, `RoundRulesTests`, `RoundFlowTests`.
3. Do the manual multi-machine checklist below.
4. In the editor, line up the build scene lists: Map3 is in no build list (so Random never picks it); Tutorial is in the build profiles but not Build Settings; LobbyHub is in Build Settings but not the profiles (`Assets/Settings/Build Profiles/`).
5. Delete the local feature branches once it checks out (`claude/stocks-elimination-*`, `claude/random-maps-*`, `claude/lobby-discovery-hardening-*`).

### Manual multi-machine checklist (from E)

1. Two PCs on a LAN: Host on A. On B, Join lists the game within about a second, with the right map, player count and "in lobby". B joins and appears in the hub.
2. Windows firewall: allow the prompt for private networks. With the rule removed, B gets an empty list but can still join by IP.
3. Password: A sets one; B's list shows `[password]`. A wrong password gives "Wrong password.", the right one gets in. Clearing it on A removes the marker.
4. Team game with 2 teams: B switches team in the hub, colours change on both screens. After Start match, Switch team is disabled and teams stay put.
5. The owner changes map, max players, teams, friendly fire and palette; each shows on B. Kicking B sends B to the menu with the reason.
6. Join mid-match from a third PC: it loads the map. With stocks this player plays until their first lost stock, then watches until the next round. Return to lobby brings everyone back to the hub.
7. Leaving: B's Main Menu goes to the menu with no message; A's Close lobby sends B to the menu with "Lost the connection…".
8. Different builds: B on another commit sees A greyed out as "other build (…)"; typing A's address gives the build-mismatch message.
9. Cancel: join an unreachable IP, Cancel on Connecting… returns at once. After joining a game on another port, typing an IP without a port uses 7770.
10. Dedicated server `-server -lobby -lan -port 7771` plus a Host on the same PC: both are listed (with the network up). Hosting on a port a server already holds shows "Could not host: UDP port … is already in use".
11. Ownership on the `-lobby` server: first joiner owns it; when they leave the next joiner owns it; if everyone leaves mid-match or during the map load, the next joiner lands in the hub.
12. Kill a server: it drops off the list within about 4 s. With two adapters (Wi-Fi plus Ethernet or VPN) the game is listed once and joinable.
13. Stocks: in a match, ring out three times; the character disappears and does not come back. Random map: host with Random twice in a row and check the map changes.
14. Rounds (C2): two players, host a lobby and start. Both see the top line count down with no characters, then both spawn. Ring the other player out three times: "wins the round", a pause, the next map, a new countdown. Win twice: "wins the match", then everyone is back in the hub. On a `-server` without `-lobby` the match restarts on the next map instead. A third player joining mid-countdown is spawned with the others at the fight.

## What A, B and E built

### A. Stocks and elimination

- `Assets/Scripts/Multiplayer/Match/`: `StockLedger` (pure rules), `MatchState` (server owner, sent to clients as `MatchStateBroadcast`), `MatchTypes` (`MatchPlayer`, `EliminationReason`). Stocks are not in `MoveData`.
- `NetworkedCharacter.CheckBlastZoneServer` calls `ServerHandleRingOut`. On the last stock the character is despawned. `PlayerSpawnService` asks `MatchState.MaySpawn` and has `ServerSpawnMissing()`.
- Stocks count only in a match. In the hub, or while a scene loads, a ring-out just respawns. Ring-outs cost a stock in both combat modes; a Health-mode death does not.
- A late joiner plays with full stocks until their first lost stock in that round, then watches until the next round (this keeps direct play and the no-lobby dedicated server working).
- Leaving while still in the round counts as eliminated. If a disconnect leaves nobody alive, a new round starts (a safety net; C can replace it).
- Eliminated players have no character and so no camera until D.

API on `MatchState.Instance`:

- `ServerResetStocks()`: new round in the same scene; respawns everyone without a character. Loading a new map during a match also starts a new round.
- `StartingStocks`: default 3, 1 to 99.
- Server events: `PlayerEliminatedServer(MatchPlayer)`, `StockLostServer`, `StocksResetServer`.
- Queries (any peer): `IsAlive`, `AliveCount`, `GetAlivePlayers`, `GetAliveTeams`, `Players`, `IsLocalOut`.

### B. Random maps

- `LobbySettings.mapMode`: Specific, Random or Pool, with `mapPool`. `LobbyStateBroadcast.currentMap` is new.
- `MapPicker` (`Lobby/`): server-only, seedable, never the map just played while there is another. Random picks any build map except Tutorial, LobbyHub, the menu and `Assets/Scenes/Dev/`. It ignores player and team counts (all maps share spawn points); a `canHost` filter is there for later.
- UI: the owner's map button cycles maps, then Random, then the pool; the menu's map select has a Random card. The lobby and Join list show "Random" until the match loads, then the map.
- Server: `-map random`, `-mappool Map1,Map2`.
- API: `Lobby.ServerPickNextMap(previous)` (pass `Lobby.LastMap`; null if nothing fits), `Lobby.CurrentMap`, `Lobby.ServerStartMatch()` / `ServerStartMatch(string map)` (lobby phase only). **There is no method to change map mid-match yet; C adds it.**
- Map1 to Map3 each have 2 spawn points open to any team and no blast zone of their own (it is fitted). In large or team games players stack on the two points; more spawn points (and team ones) are an editor job.

### E. Lobby and discovery hardening

Fixed: Cancel while connecting; a join's port sticking for the next Host or join; hosting on a taken port failing silently; team switches mid-match; an emptied `-lobby` server stuck in a match; names with rich-text tags or control characters; the host's stale password field. Discovery replies now carry `hasPassword`, `build` and `netProtocol`; the Join list marks password, other-build and loading games.

Still open (candidates for a later small task):

- With no network adapter up, Windows lists only one of two servers on the same machine (documented).
- When the host closes the session, players see "Lost the connection" rather than "the host closed the session".
- An emptied `-lobby` server keeps the last owner's settings and map for the next group. Decide whether it should reset to its command-line settings.
- No ban after a kick: a kicked player can rejoin at once.

## C. Round flow

Needs 0 done and the open questions answered.

- A server `RoundController` that runs the match:
  1. Round start: reset stocks (`MatchState.ServerResetStocks`, or implicitly by loading the map), countdown.
  2. Fight until one player (free-for-all) or one team is left (`GetAlivePlayers` / `GetAliveTeams`, `PlayerEliminatedServer`). Handle ties: the last two rung out on the same tick.
  3. Round-end pause; award the round.
  4. Next map from `Lobby.ServerPickNextMap(Lobby.LastMap)` (or the same map when the mode is Specific).
  5. Repeat until someone reaches the rounds needed.
  6. Results, then `Lobby.ServerReturnToLobby()`. A server without a hub restarts the match instead.
- Add an in-match map change to `Lobby` (InMatch to InMatch) by generalising `LoadPlayScene`, keeping the `PlaySceneLeaving` / `PlaySceneReady` despawn and respawn around it.
- Add `stocks` and `roundsToWin` to `LobbySettings` (owner-editable, sanitized), feed `MatchState.StartingStocks`, and `-stocks` / `-rounds` server arguments. Bump `NetProtocol.Version`.
- Send round state (round number, score per player or team, phase: countdown, fighting, round over, match over) to clients in a broadcast, like `MatchStateBroadcast`, so D can draw it.
- **Countdown freeze, the determinism trap:** either spawn characters when the countdown ends, or freeze them from a start tick broadcast to every peer so client and host agree. Not a client-only input gate: the host would still move the player and every round start would cost a correction.
- Replace A's "nobody alive, new round" safety net with the real flow. Everyone leaving mid-round, and the owner leaving mid-match, must still end somewhere sane.
- Tests: win detection in free-for-all and teams, ties, everyone leaving, owner leaving, map change between rounds.
- Show rounds and stocks in the discovery reply (`LanServerInfo`, bump `LanDiscovery.Protocol`).

### C1. The rules model (done)

`Assets/Scripts/Multiplayer/Match/RoundRules.cs` and `RoundLedger.cs`, tested by `Assets/Tests/ReplayHarness/RoundRulesTests.cs` (23 tests). Plain C# with no Unity or FishNet, like `StockLedger`. Compiled and run under dotnet only (a scratch NUnit project that compiles `LobbyTypes.cs`, `MatchTypes.cs`, `StockLedger.cs` and the new files against a one-line `IBroadcast` stand-in); not yet in Unity.

- `RoundSettings`: `winRule` (`FirstTo` or `BestOf`), `rounds` (the N, 1 to 99), `stocks`, `tieRule` (`Draw`: no point, the round counts as played; `Replay`: same round again), `mapPolicy` (`RepeatSpecific` or `AlwaysRepick`), `countdownTicks`, `roundOverTicks`, `resultsTicks`. `Default(tickRate)`: first to 2, 3 stocks, draw, Specific repeats, 3 s / 4 s / 6 s. `Sanitized()` like `LobbySettings`. These are placeholders until the open questions are answered.
- `RoundLedger` (server): phases `Countdown → Fighting → RoundOver → Intermission → Countdown …` or `→ MatchOver`, all in server ticks. A side is a player (free-for-all) or a team. A round is contested when two or more sides are present as the fight starts; it ends when one side or none is alive (none: a tie between the sides alive on the previous update). Best of N ends as soon as the leader cannot be caught, and goes to sudden death if the top is shared after N. An uncontested round (one player, one team, or an empty server) never ends: the lone side plays on, and the round restarts from its countdown when a second side arrives or the lone side is out. A free-for-all leaver keeps their wins on the board but cannot win; a reused client id starts from zero. Team wins survive any member leaving. Everyone leaving ends the match with no winner (a match nobody has joined yet waits).
- `RoundRules.NextMap(settings, mode, specificMap, lastMap, pick)`: Specific with `RepeatSpecific` repeats; otherwise `pick(mode, lastMap)` (Specific re-picks as Random), falling back to the last map when the picker finds nothing.

### C2. Wiring (done, not compiled in Unity)

What was built, and where it differs from the plan below:

- `Match/RoundController.cs` (one per process, `GameSession.EnsureNetworkManager`). It syncs with the lobby lazily (`ServerSync`: from `PlaySceneReady`, every pre-tick and the spawn gate, whichever comes first), so the order of `PlaySceneReady` handlers does not matter. A new play scene in a match is `StartMatch` (ledger in None or MatchOver) or `BeginCountdown` (Intermission). The roster is mirrored every tick rather than from connection events.
- Ticks: the ledger is updated on `TimeManager.OnPreTick`, not `OnPostTick`: ring-outs are checked in each character's `OnPostTick`, and updating before the next tick is what guarantees every ring-out of a tick is counted before the round is judged (two outs on one tick are a tie whatever the handler order).
- Countdown freeze: option 1 (spawn at countdown end), with one change: only a **contested** countdown (two or more sides present) holds characters back. A lone player (direct play, the tutorial, the first joiner of an empty server) keeps their character, so solo play and the existing tests are unchanged. Characters are despawned when a hold starts and spawned when it ends (`ServerUpdateHold`). No `MoveData` change.
- Stocks: `MatchState` keeps its automatic reset on a new scene; `RoundController` calls `ServerResetStocks` for `RoundRestarted`, `ReplayRound`, and at `FightStarted` only when a lone player used up their stocks during the countdown. The countdown starts before the reset, so the reset's spawns are held.
- A's safety net (new round when a disconnect leaves nobody alive) is gone. A lone player who is out now restarts the round at once (`RoundRestarted`); `StockTests` was changed to expect that.
- Settings: `LobbySettings.stocks`, `rounds`, `roundWinRule`, `roundTieRule`, `roundMapPolicy` (0 means default, so settings built field by field keep first to 2 and 3 stocks); `RoundSettings.FromLobby`. `MatchState.StartingStocks` reads the lobby. Server: `-stocks`, `-rounds` (first to N), `-bestof` (best of N). The owner can change them with `SetSettings`; no lobby screen control yet (D).
- `Lobby.ServerChangeMap(map)` and `ServerPickNextMap(previous, mode)`. The same map again is **not** a reload, unlike the plan: FishNet does not load a global scene that is already loaded (`SceneManager.CanLoadScene`, no stacking), so it is played in place (despawn, then `ServerBeginMatch` on the same scene; pickups and moved objects are not reset). `Lobby.PlaySceneVersion` counts every scene declared ready, so `RoundController` sees the in-place restart, and calls `ServerResetStocks` itself there since `MatchState` only resets for a new scene handle. A map that fails to load falls back to the hub, or without one to the map just played. If `ServerChangeMap` refuses, the round is played on the current map.
- `RoundStateBroadcast` (in `MatchTypes.cs`) as planned, plus `contested`. A stand-in OnGUI line on `RoundController` (`showReadout`) draws it until D.
- Discovery: `LanServerInfo.stocks`, `rounds`, `bestOf`, `round`. The dedicated server's Ready line logs rounds and stocks.
- Tests: `RoundFlowTests` (hosted lobby plus a roster-only "bot": contested countdown holds, round won, next round on the other pool map, match won, back to the hub; a leaver hands the round over and a first-to-1 match ends), `RoundRulesTests` (settings), `DedicatedServerTests` (arguments). Not run in Unity.

The plan as it was written:

A server `RoundController` (in `Match/`, created next to `MatchState` by `GameSession.EnsureNetworkManager`) owns a `RoundLedger` and is the only thing that calls it.

**Events in:**

| Source | Call |
|---|---|
| `Lobby.PlaySceneReady` for the first map of a match (`ServerStartMatch`, or `ServerBeginMatch` on a no-lobby server or direct play) | `StartMatch(settings, Lobby.Settings.teamCount, tick)`, then `AddPlayer` for each `LobbyRoster` player |
| `Lobby.PlaySceneReady` for a later round's map | `BeginCountdown(tick)` |
| Roster join / leave during the match (`Lobby`'s connection handlers) | `AddPlayer(clientId, team)` / `RemovePlayer(clientId)` |
| Every server tick (`TimeManager.OnPostTick`, after characters simulate and `CheckBlastZoneServer` has run) | `Update(tick, alive)`, `alive` from `MatchState.GetAlivePlayers` (free-for-all) or `GetAliveTeams` (teams). Updating every tick, not only on `PlayerEliminatedServer`, is what makes "out on the same tick" a tie |
| `PlaySceneLeaving` to the hub, session end | `Stop()` |

**Events out:**

| `RoundEvent` | Server does |
|---|---|
| `FightStarted` | Lift the countdown freeze (below) |
| `RoundRestarted`, `ReplayRound` | `MatchState.ServerResetStocks()` (same scene), then for `ReplayRound` `BeginCountdown(tick)` |
| `RoundWon`, `RoundDrawn` | Nothing beyond the broadcast; characters stay where they are for the pause |
| `NextRound` | `map = RoundRules.NextMap(settings, Lobby.Settings.mapMode, Lobby.Settings.map, Lobby.LastMap, (mode, prev) => Lobby.ServerPickNextMap(prev, mode))`, then `Lobby.ServerChangeMap(map)`. Its `PlaySceneReady` calls `BeginCountdown`. The same map again is a full reload too: simpler than a second path, and it resets the stage |
| `MatchWon`, `MatchAbandoned` | Nothing beyond the broadcast (results screen) |
| `ResultsOver` | With a hub: `Lobby.ServerReturnToLobby()`. Without (no-lobby dedicated server, direct play): restart: `NextMap`, `ServerChangeMap`, `StartMatch` on its `PlaySceneReady` |

**What `Lobby` and `MatchState` need:**

- `Lobby.ServerChangeMap(string map)`: InMatch to InMatch. Generalise `LoadPlayScene(map, toMatch: true)` so it accepts InMatch, keeping `PlaySceneLeaving` (despawn everyone) and `PlaySceneReady` (respawn) around it, setting `LastMap`/`CurrentMap`, and keeping E's "emptied `-lobby` server returns to the hub" check after it.
- `Lobby.ServerPickNextMap(previous, MapMode mode)`: an overload that picks with a given mode, so Specific with `AlwaysRepick` can pick as Random.
- `LobbySettings` gains `stocks`, `rounds`, `roundWinRule`, `roundTieRule`, `roundMapPolicy` (owner-editable, sanitized through `RoundSettings.Sanitized`); the phase lengths stay seconds in code (`RoundSettings.Default(tickRate)`) until someone wants them editable. `MatchState.StartingStocks` reads `stocks`. Server arguments `-stocks`, `-rounds`, `-bestof`. Bump `NetProtocol.Version`.
- Remove A's safety net in `MatchState` (a disconnect leaving nobody alive starts a new round): the uncontested-round restart and `MatchAbandoned` replace it.
- `MatchState` must not start its own round on a scene change while `RoundController` runs a match, or the two would reset stocks twice; let `RoundController` call `ServerResetStocks` on the new scene instead, or keep MatchState's automatic reset and drop the explicit one. Decide when wiring.

**Round-state broadcast:** `RoundStateBroadcast { phase, round, roundsPlayed, phaseStartTick, phaseEndTick, lastOutcome, lastWinner, lastTied[], matchWinner, teams, scores: RoundScore[], settings: RoundSettings }`, sent by the server on every event and to each joiner, like `MatchStateBroadcast`. Ticks, not seconds, so every client counts down against its own `TimeManager.Tick` and the HUD (D) shows the same number on every screen.

**Countdown freeze:** characters must not move during `Countdown`, and host and client must agree on that every tick, or each round start costs every player a correction. Two ways, both deterministic:

1. Spawn at countdown end: during `Countdown` nobody has a character (`MatchState.MaySpawn` is false while the round phase is Countdown), and `FightStarted` calls `PlayerSpawnService.ServerSpawnMissing()`. Simplest, no `MoveData` change; players watch the countdown from a fixed or spectator camera (D).
2. Spawn at countdown start, frozen until a start tick: the server sends `fightStartTick` (= `PhaseEndTick`) in the broadcast and in the spawn, the simulation reads it from `MoveData` (a new field: reconcile payload, serializer, trace state, protocol bump) and ignores movement input before that tick. Players see the map from their own character during the countdown.

Never a client-only input gate: the host would still simulate the player's real input during the countdown, and the client would be corrected at every round start. Recommendation: (1) first, since it needs no simulation change; (2) when D wants players on the stage during the countdown.

**Tests for the wiring:** a play-mode test on the gym with two hosted players (or a driven `RoundController` with fake alive lists): a round won on ring-outs, a map change between rounds, `ResultsOver` returning to the hub, everyone leaving mid-round, the owner leaving mid-match.

## D. Match HUD and spectating

Needs C.

- Stock icons per player, countdown, round won and lost banner, round score, results screen.
- A spectator camera for eliminated players and waiting late joiners (they have no character today): follow a living player, cycle with a key.
- Lobby screen controls for stocks, rounds and the map pool (the pool can today only come from `-mappool`).
- `Assets/Scripts/UI/` and the camera only. Presentation reads state and never writes it.

## F. Internet server list (optional)

LAN discovery does not cross the internet. A small HTTP heartbeat service in `Tools/Server/`, dedicated servers posting their info to it, and `ServerBrowserScreen` fetching the list. `GAME_DIRECTION.md` puts this after there are enough testers.

## Open questions (answer before C)

- How many rounds, and how a match is won: most rounds out of N, or first to N.
- Does a team-mate's hit cause knockback when friendly fire is off? (Today a team-mate's hit does nothing at all in Knockback mode.)
- Countdown length and round-end pause length.
- What a late joiner does in a round-based match: watch until the next round (A's current rule after a first lost stock), or join at once.
- Whether Specific map mode repeats the same map every round, or rounds always pick from Random or the pool.
- Rules C1 chose that are easy to change (`RoundLedger`): a tie is a draw that scores nothing (or a replay); best of N with a shared top goes to sudden death; a free-for-all leaver cannot win the match; a lone player or team plays on with no round end instead of winning by forfeit.
