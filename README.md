# GAUNTLET

A multiplayer first-person melee arena game in Unity 6 (6000.3.2f1), networked with FishNet. Movement starts from Deadlock's movement rules and is tuned from there; heavy melee and parry are the game's own mechanics.

## How a tick runs

1. `MenuController` starts a host or client and loads the map. With a map scene open in the editor, pressing Play starts a local host on it directly (`GameSession`).
2. `PlayerSpawnService` gives each spawned player an authoritative spawn pose.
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
| `Assets/Scripts/Multiplayer/Player/` | Prediction, reconcile, spawning, ownership |
| `Assets/Scripts/Multiplayer/Player/Diagnostics/` | Paired LAN capture recorder (F9 panel) |
| `Assets/Scripts/Multiplayer/Server/` | The dedicated (server-only) process |
| `Assets/Scripts/Multiplayer/World/` | World rollback experiment; not wired into live play |
| `Assets/Scripts/Shared/`, `Assets/Scripts/UI/` | Collision sweeps; menus and HUD |
| `Assets/Tests/ReplayHarness/` | Play-mode tests |
| `Assets/Resources/NetworkManager.prefab` | The session's configuration: transport, player prefab, spawnable prefabs, player materials, music |
| `Assets/Prefabs/Player/Player.prefab` | The player. Movement tuning lives on it |
| `Assets/Prefabs/` | `Effects/`, `Pickups/`, `Environment/`; `Unused/` holds prefabs nothing references |
| `Assets/Scenes/` | `MenuScreen`; `Maps/` (playable); `Dev/` (gym and test scenes); `Recovery/` (old editor recovery scenes; four of them reference the deleted FishNet demo NetworkManager and open with a missing prefab) |
| `Assets/Art/`, `Assets/Audio/` | Models, materials, textures, shaders, animations; music and sound effects |
| `Tools/NetcodeDiagnostics/` | `trace_report.py`, the capture analyzer |
| `Research/DeadlockMovement/` | Where the movement baseline comes from |

Each of `Gameplay`, `Multiplayer`, `Shared` and `UI` has an `AGENTS.md` with the detail for that folder.

## Scenes and startup

- The NetworkManager is a prefab in `Resources`, created on demand by `GameSession.EnsureNetworkManager()`. No scene contains one. To change the player prefab, edit the PlayerSpawner on that prefab.
- A map is a scene with `SpawnPoint` objects. It needs no player, camera, EventSystem or bootstrap object. Press Play with it open and you are hosting it alone.
- To make a map hostable from the menu, add it to the build's scene list and to `MapSelectScreen` on the `MenuController` object in `MenuScreen`.
- Escape opens the overlay everywhere (Resume, Main Menu, Quit; in the main menu just Resume and Quit).

## Documents

- `MOVEMENT.md`: the movement system, how to tune it, and how to add state safely.
- `MOVEMENT_DETERMINISM_PHASE1_RUNBOOK.md`: how to take a paired LAN capture. What it has shown so far, and how to read the result, is under Determinism in `MOVEMENT.md`.
- `NETWORK_IMPLEMENTATION_OPTIONS.md` and `WORLD_ROLLBACK_IMPLEMENTATION.md`: the open netcode architecture question.
- `docs/LAN_NETCODE_DIAGNOSTICS_PLAN.md`: the plan behind the paired capture tool.
- Superseded plans and audits are no longer in the working tree. They are in git history under `docs/legacy/` and do not describe the current code.

## Running a dedicated server

A server-only process has no local player. It listens, loads the map, and simulates whoever joins; clients join it from the menu like any host (`address` or `address:port` in the join field).

Any player build is a server when started with `-server`:

```bash
Builds/Server-Windows/GAUTNLET.exe -batchmode -nographics -server -logFile - -port 7770 -map Map1
```

| Argument | Default | |
|---|---|---|
| `-server` | | Required, except in a Unity Dedicated Server build |
| `-port <n>` | 7770 (the transport's) | UDP port to listen on |
| `-map <scene>` | `Map1` | Must be a scene in the build |
| `-maxplayers <n>` | the transport's | |

The process exits with code 1 if it cannot start (bad argument, unknown map, port in use). It logs `[DedicatedServer] Ready.` once clients can join.

Builds: **Tools > Dedicated Server** in the editor, or from a shell with the editor closed:

```bash
"C:/Program Files/Unity/Hub/Editor/6000.3.2f1/Editor/Unity.exe" -batchmode -quit -projectPath . -executeMethod DedicatedServerBuild.BuildBatch -serverBuildTarget windows -logFile -
```

`-serverBuildTarget windows` builds the ordinary player plus `run-server.bat` into `Builds/Server-Windows`. `linux` (the default) makes a Unity Dedicated Server build in `Builds/Server-Linux`, which needs no flags; it switches the editor's active platform to Linux.

## Running the tests

Close the editor first, then:

```bash
"C:/Program Files/Unity/Hub/Editor/6000.3.2f1/Editor/Unity.exe" -batchmode -nographics -projectPath . -runTests -testPlatform PlayMode -testFilter Fragsurf.ReplayHarness -testResults TestResults/run.xml -logFile TestResults/run.log
```

```bash
python Tools/NetcodeDiagnostics/test_trace_report.py
```

The tests cover what would break silently: the rollback and reconcile contract, the state wire format, the collision motor, and one case per movement mechanic. Whether two machines stay in sync is checked with a paired capture, not a unit test: follow the runbook, then run `trace_report.py` with `--gate` on the two bundles.
