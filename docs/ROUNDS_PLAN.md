# Rounds, stocks, random maps and lobbies: work plan

Status: December 2026. The plan for getting from today's code to round-based 3-stock elimination on random maps, with lobbies and discovery that work. It is split into tasks that each fit one agent session (each needs roughly 150k to 250k tokens of context: the README, the `AGENTS.md` files and the code it touches). The overall direction is in `GAME_DIRECTION.md`.

## Where it stands

| Task | What | State |
|---|---|---|
| A | Stocks and elimination (server) | Merged into `main`. **Not compiled or tested yet** |
| B | Random maps | Merged into `main`. **Not compiled or tested yet** |
| E | Lobby and discovery hardening | Merged into `main`. **Not compiled or tested yet** |
| 0 | Verify A, B and E in Unity | **Next.** Needs a machine with Unity 6000.3.2f1 |
| C | Round flow | Not started. Needs 0, and answers to the open questions below |
| D | Match HUD and spectating | Not started. Needs C |
| F | Internet server list | Not started, optional, independent |

A, B and E were written on a machine without Unity. All three were reviewed by reading only. E also compiled its Unity-free files with dotnet and ran LAN discovery over real sockets. `NetProtocol.Version` is 5 after the merge; `LanDiscovery.Protocol` is 2.

```
A ─┐
B ─┼─► 0 (verify) ─► C ─► D
E ─┘                (F any time)
```

## 0. Verify the merged work (next)

1. Open the project in Unity 6000.3.2f1 and fix any compile errors.
2. Close the editor and run the play-mode tests (README, "Running the tests"). New or extended: `StockTests`, `MapPickerTests`, `LobbyTests`, `DedicatedServerTests`, `LoginCheckTests`.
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

## C. Round flow (next big task)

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
