# GAUNTLET

A multiplayer first-person melee arena game in Unity 6 (6000.3.2f1), networked with FishNet. Movement starts from Deadlock's movement rules and is tuned from there; heavy melee and parry are the game's own mechanics.

## How a tick runs

1. `MenuController` starts a host or client and loads the map.
2. `PlayerSpawnService` gives each spawned player an authoritative spawn pose.
3. Each FishNet tick, `NetworkedCharacter` collects the owner's `InputFrame` (`LocalInputCollector`) and runs it through FishNet's replicate call, on the owner and on the host.
4. `SurfCharacter.SimulationTick` applies the input to `MoveData`: parry and melee state, crouch stance, then `SurfController.ProcessMovement`, then melee hits (host only).
5. The host sends its `MoveData` back each tick. The owner restores it and FishNet replays the inputs since (`NetworkedCharacterPredictionReconcileService`, `RollbackManager`).
6. `CharacterRenderer` and the VFX and sound controllers read `MoveData`. They never write it.

Everything the next tick depends on lives in `MoveData`. That is the rule that makes prediction and rollback work.

## Where things are

| Path | What |
|---|---|
| `Assets/Scripts/Gameplay/Player/Movement/` | The simulation: `SurfCharacter`, `SurfController*`, `MoveData`, `MovementConfig` |
| `Assets/Scripts/Gameplay/` | Input, combat hitboxes, pickups, presentation |
| `Assets/Scripts/Multiplayer/Player/` | Prediction, reconcile, spawning, ownership |
| `Assets/Scripts/Multiplayer/Player/Debug/` | Paired LAN capture recorder (F9 panel) |
| `Assets/Scripts/Multiplayer/World/` | World rollback experiment; not wired into live play |
| `Assets/Scripts/Shared/`, `Assets/Scripts/UI/` | Collision sweeps; menus and HUD |
| `Assets/Tests/ReplayHarness/` | Play-mode tests |
| `Tools/NetcodeDiagnostics/` | `trace_report.py`, the capture analyzer |
| `Research/DeadlockMovement/` | Where the movement baseline comes from |

Each of `Gameplay`, `Multiplayer`, `Shared` and `UI` has an `AGENTS.md` with the detail for that folder.

## Documents

- `MOVEMENT.md`: the movement system, how to tune it, and how to add state safely.
- `MOVEMENT_DETERMINISM_PLAN.md` and `MOVEMENT_DETERMINISM_PHASE1_RUNBOOK.md`: the host-advantage investigation and how to take a paired capture.
- `NETWORK_IMPLEMENTATION_OPTIONS.md` and `WORLD_ROLLBACK_IMPLEMENTATION.md`: the open netcode architecture question.
- `CLEANUP_PLAN.md`: the November 2026 cleanup and what is left of it.
- `docs/legacy/`: superseded plans and audits. They do not describe the current code.

## Running the tests

Close the editor first, then:

```bash
"C:/Program Files/Unity/Hub/Editor/6000.3.2f1/Editor/Unity.exe" -batchmode -nographics -projectPath . -runTests -testPlatform PlayMode -testFilter Fragsurf.ReplayHarness -testResults TestResults/run.xml -logFile TestResults/run.log
```

```bash
python Tools/NetcodeDiagnostics/test_trace_report.py
```

The tests cover what would break silently: the rollback and reconcile contract, the state wire format, the collision motor, and one case per movement mechanic. Whether two machines stay in sync is checked with a paired capture, not a unit test: follow the runbook, then run `trace_report.py` with `--gate` on the two bundles.
