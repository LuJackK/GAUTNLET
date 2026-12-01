# Multiplayer

FishNet-backed player flow: spawning, ownership, prediction and reconcile, and the capture tooling. The simulation itself is in `Gameplay/Player/Movement/`; this folder synchronizes it.

The model today is server authority with owner prediction. The server is either a player host (server plus its own client, started from the menu) or a dedicated server-only process (`Server/`); "host" below means whichever one it is. Whether to replace the model is an open question (`NETWORK_IMPLEMENTATION_OPTIONS.md`).

## Layout

- `Lobby/`: `Lobby` holds the session's rules (`LobbySettings`), roster (`LobbyRoster`: slot, team, name, join order and owner per connection), phase (`LobbyPhase`: Lobby, Loading, InMatch) and play scene. The server owns it and sends all of it to every client as a FishNet broadcast whenever it changes (`LobbyStateBroadcast`, with `inHub` and `hubEnabled`). Clients change things with `LobbyRequestBroadcast`: name and team about themselves; `SetSettings`, `StartMatch`, `ReturnToLobby` and `Kick` only from the lobby owner. Every request, the host's own lobby screen included, goes through `ServerHandleRequest`, which ignores and logs owner-only requests from anyone else. Ownership (`LobbyRoster.UpdateOwner`, tested): the player host; on a dedicated server in lobby mode the earliest joiner still present; nobody when empty, or on a dedicated server outside lobby mode. No networked object is involved, so it works before any scene is loaded. With a hub (`ServerConfigure(..., lobbyInHub: true)`: `HostLobby` and `-lobby`) the server loads `LobbyHub` as a global scene when it starts, and the lobby phase is played there with characters. `ServerStartMatch` loads the map (`ReplaceScenes.All`), `ServerReturnToLobby` loads the hub again; each raises `PlaySceneLeaving` first (PlayerSpawnService despawns everyone) and `PlaySceneReady` once the new scene is up (everyone is spawned). `CharactersMaySpawn` is the rule: a match, or the lobby phase while the hub is up. `ServerBeginMatch` declares a match in an already-loaded scene (dedicated server default, direct play). A client whose session ends while it is in a scene the session loaded goes back to the menu (`GameSession.ReturnToMenu`; tests turn it off with `ReturnToMenuWhenSessionEnds`). The max player count is applied to the transport, plus `SpareConnections` so a joiner of a full game is told so by the login check. `LanDiscovery.cs`: `LanAdvertiser` (server, answers on UDP 47777 with a JSON `LanServerInfo`) and `LanBrowser` (client, broadcasts the question and collects answers). Discovery is best-effort: if the port cannot be opened the game still runs and joining by address still works.
- `GameSession.cs`: where a session starts. `HostLobby` (server plus local client, in the lobby hub), `HostMatch` (map first, then the local client; the tutorial; no hub), `Join` (resolves a host name first), `Leave`, `ReturnToMenu`. `EnsureNetworkManager` also binds the `Lobby` and creates `PlayerSpawnService`. `EnsureNetworkManager()` instantiates `Assets/Resources/NetworkManager.prefab` if no NetworkManager exists; the menu, the dedicated server and direct play all use it, so no scene holds a NetworkManager. The prefab carries the transport, the PlayerSpawner (player prefab), the spawnable prefabs, `PlayerMaterialManager` and `SceneMusicPlayer`. It is a variant of FishNet's demo NetworkManager prefab, so `Assets/FishNet/Demos/Prefabs/` must stay. Direct play: when a scene with `SpawnPoint`s is loaded and no NetworkManager exists, `GameSession` starts a local host on it.
- `Auth/`: the login check and build identity. `GauntletAuthenticator` is a FishNet `Authenticator` on the NetworkManager prefab: the client sends `JoinRequestBroadcast` (build id, `NetProtocol.Version`, password) before it is authenticated, the server decides with `JoinCheck` (pure, tested) and answers `JoinResponseBroadcast` with the reason, then raises `OnAuthenticationResult`. A player host's own client carries a per-session token and always passes. A connection that has not passed in 5 s is dropped; `ConnectionRateLimiter` allows 5 attempts per address per 10 s. The password and the editor-client rule come from the `Lobby` (`ServerSetAccess`, `ServerSetPassword`; never broadcast). `BuildIdentity` reads `Resources/BuildId.txt`, which `Assets/Editor/BuildIdentityStamp.cs` writes for the length of a build. `JoinStatus` keeps why the last join or session ended for the menu. `TestServerConfig` (also on the prefab) holds the Join test server address.
- `Player/NetworkedCharacter.cs`: the `NetworkBehaviour`. Tick subscription, the `[Replicate]` and `[Reconcile]` calls, health, respawn, parry outcomes. `RunInputs` passes a remote client's input through `InputSanitizer` (`Gameplay/Player/Input/`) on the server before it is simulated, and `CreateReplicateData` does the same to the owner's own input before predicting, so both sides run the same frame; `ServerInputGuard` counts corrected frames per connection and kicks at 30. In Knockback mode (`MovementConfig.combat.mode`) it holds the damage percentage instead (`DamagePercent`, a server-owned SyncVar reset on every spawn) and launches hit players (`ApplyKnockbackHitServer`, then `LaunchServer`, which also starts hitstun through `SurfCharacter.ReceiveLaunch` and tells the owner the launch and its hitstun with `LaunchedTargetRpc`); health is then unused and never respawns anyone. In both modes, after each host tick and before the reconcile, `CheckBlastZoneServer` respawns a player who has left the blast zone (`BlastZone`, a ring-out) and raises the static `RingedOutServer` first.
- `Player/NetworkedCharacterPredictionData.cs`: the replicate (input) and reconcile (state) payloads.
- `Player/NetworkedCharacterPredictionReconcileService.cs`: resolves the input for a tick, runs it, builds the host's reconcile data, applies it on clients, and interpolates remote players.
- `Player/RollbackManager.cs`, `RollbackStateHistory.cs`: predicted `MoveData` per tick (256-tick ring) and baseline restore.
- `Player/NetworkedCharacterOwnershipGateController.cs`: holds local input and aiming off until ownership and the spawn pose are settled.
- `Player/NetworkedCharacterCameraOwnershipGuard.cs`: only the local player's camera and audio listener are active. `PlayerCamera` does nothing while its `Camera` is disabled.
- `Player/Spawning/`: `PlayerSpawnService` (auto-created, persistent) and `SpawnPoint`. A scene with spawn points is a map; that is all a scene needs to be playable. The service, not FishNet's `PlayerSpawner`, spawns characters: it reads the player prefab from the `PlayerSpawner` on the NetworkManager prefab and removes that component, because it spawns on connect. A connection is spawned once `Lobby.CharactersMaySpawn` holds (a match, or the hub during the lobby phase), it has loaded its start scenes and it is in the play scene. On `PlaySceneLeaving` it despawns every character, and on `PlaySceneReady` it spawns everyone in the new scene. The service also sets the character's team, palette and colour (`NetworkedCharacter.SetAppearanceServer`) and picks team spawn points.
- `Server/`: `DedicatedServer` starts the server with no local client when the process is launched with `-server` (or is a Unity Dedicated Server build), loads the map as a global scene, caps the frame rate and logs joins. `DedicatedServerOptions` reads `-port`, `-map`, `-maxplayers`, `-name`, `-teams`, `-friendlyfire`, `-palette`, `-password` (or `GAUNTLET_PASSWORD`), `-lan`, `-nodiscovery`, `-allowmismatch`, `-diagnostics`, `-lobby`; they become the lobby's settings and the login check's rules. LAN discovery is off unless `-lan`. By default there is no lobby phase; with `-lobby` it starts in the hub, waits for an owner to start, and goes back to the hub by itself when everyone leaves a match. Built by `Assets/Editor/DedicatedServerBuild.cs`. Usage is in the README; running it on a rented machine is in `Tools/Server/README.md`.
- `Player/Diagnostics/`: the paired capture tool. `SessionCaptureCoordinator` (F9 panel, pairing, bundle transfer), `NetcodeTraceRecorder`, `TraceMovementState`, `TraceBuildStamp`. `DiagnosticsPolicy`: on a dedicated server the coordinator is not created (so no listeners or threads) unless the process has `-diagnostics`. Players and LAN hosts are unchanged.
- `World/`: world rollback experiment (`WorldSnapshot`, `WorldRollbackHistory`, `WorldCombatResolver`) and `WorldMovementSerializer`. None of it is wired into live play; tests exercise it. The serializer's field list is what tests compare `MoveData` and the trace state against. See `WORLD_ROLLBACK_IMPLEMENTATION.md`.

## Flow

1. On each tick the owner gathers an `InputFrame` and calls `RunInputs` (`[Replicate]`). The host runs the same input when it arrives.
2. `RunReplicate` resolves the input. If none arrived for the tick, it repeats the last held controls with press edges cleared, seeded from `MoveData.lastInput`.
3. `RollbackManager.SimulatePredictedTick` runs `SurfCharacter.SimulationTick` and records the result.
4. After each host tick, `CreateReconcile` sends the host's `MoveData` for that character.
5. On a client, `ApplyReconcile` rebuilds the state, and `RollbackManager.RestoreAuthoritativeState` loads it. FishNet then replays the owner's inputs since that tick through `RunReplicate`. Every reconcile restores; there is no threshold.
6. Remote players are shown from interpolated host states, not simulated locally.
7. A respawn advances `MovementEpoch`. Inputs and reconciles from the previous life are rejected.

## Rules

- Spawn players only through `PlayerSpawnService`, and do not bring back a working `PlayerSpawner`: characters exist only while `Lobby.CharactersMaySpawn` holds (never in a lobby without a hub, never while a scene loads).
- Change the play scene only through `Lobby` (`ServerStartMatch`, `ServerReturnToLobby`), so characters are despawned and respawned around it. Round-end code should call `ServerReturnToLobby`.
- Session changes (rules, start, return, kick) go through `Lobby.ServerHandleRequest` so the owner check applies; do not call `ServerApplySettings` from UI.
- Team checks (friendly fire) are server-side, in `NetworkedCharacter.PlayerHurtboxComponent_OnTakeHit`. They skip damage and parry outcomes; in Health mode blast knockback from a team-mate still applies. In Knockback mode the launch is part of the hit, so a team-mate's hit does nothing at all.
- The damage percentage is not in `MoveData` and must not be: only the host reads it, at hit time. A launch is never predicted; the hit player gets it from the next reconcile. Hitstun is the opposite: it is in `MoveData` (`hitstunTicks`, `hitstunBufferedPresses`, `hitstunHeldLock`) and the reconcile payload, because the simulation reads it every tick. Only the host sets it, in `LaunchServer`, in the same state change as the launch.
- FishNet owns input history and replay. Do not add a second replay loop.
- Replay passes run with gameplay side effects off.
- The reconcile payload must carry every `MoveData` field the simulation reads. A missing field keeps its mispredicted value after a correction. No test catches this; a capture shows it as a class C episode.
- Do not enable `LocalInputCollector` or `PlayerAiming` directly; go through the ownership gate.
- Prediction must be enabled on the player's `NetworkObject`.
- Valid input must come out of `InputSanitizer` unchanged; its tests pin that. If the camera's pitch limit on the player prefab grows, raise `InputSanitizer.MaxPitch100` with it (a test checks).
- Bump `NetProtocol.Version` whenever a broadcast, payload, SyncVar or the spawnable prefab list changes shape.
- Nothing secret goes in the repository: join passwords live in the lobby (player host) or in the server's env file.

## Known issues

From the November 2026 paired captures (see Determinism in `MOVEMENT.md`):

- A correction reaches the joinee about 11 ticks after the divergence.
- When the joinee's frame stalls, the host substitutes inputs and can run the joinee's ticks twice.
- Melee hits and pickups are host-only, so each one costs the joinee a correction. The same holds for what the experimental blasts (rocket, slam) do to other players: damage and knockback are applied on the host and reach the victim as a correction.

## Where to start

- Prediction or reconcile bugs: `NetworkedCharacterPredictionReconcileService`, then the payloads, then take a capture.
- No player appears, or two NetworkManagers: `GameSession`, then `PlayerSpawnService.SpawnWhenReady` (lobby phase, start scenes, match scene).
- Lobby state not reaching a client, wrong team or player count, wrong owner: `Lobby`, then `LobbyRoster.UpdateOwner`.
- Nobody spawns in the hub, or characters left over after a scene change: `Lobby.CharactersMaySpawn`, `LoadPlayScene`, then `PlayerSpawnService.DespawnAll`.
- A game missing from the Join list: `LanDiscovery.cs` (a firewall on UDP 47777, or the adapter list).
- Spawn, respawn or ownership races: `PlayerSpawnService`, `NetworkedCharacterOwnershipGateController`.
- Remote player facing: `ApplySpectatorPresentationYawFromCurrentState` in `NetworkedCharacter`.
- Camera or input leaking onto remote players: `NetworkedCharacterCameraOwnershipGuard`.
- Dedicated server start-up, arguments or exit codes: `Server/DedicatedServer.cs`.
- A join refused or dropped: the server log's `[Auth]` lines, then `Auth/GauntletAuthenticator.cs` and `JoinCheck`.
- Taking a capture: `MOVEMENT_DETERMINISM_PHASE1_RUNBOOK.md`.
