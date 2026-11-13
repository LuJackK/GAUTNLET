# Multiplayer

FishNet-backed player flow: spawning, ownership, prediction and reconcile, and the capture tooling. The simulation itself is in `Gameplay/Player/Movement/`; this folder synchronizes it.

The model today is host authority with owner prediction. Whether to replace it is an open question (`NETWORK_IMPLEMENTATION_OPTIONS.md`).

## Layout

- `Player/NetworkedCharacter.cs`: the `NetworkBehaviour`. Tick subscription, the `[Replicate]` and `[Reconcile]` calls, health, respawn, parry outcomes.
- `Player/NetworkedCharacterPredictionData.cs`: the replicate (input) and reconcile (state) payloads.
- `Player/NetworkedCharacterPredictionReconcileService.cs`: resolves the input for a tick, runs it, builds the host's reconcile data, applies it on clients, and interpolates remote players.
- `Player/RollbackManager.cs`, `RollbackStateHistory.cs`: predicted `MoveData` per tick (256-tick ring) and baseline restore.
- `Player/NetworkedCharacterOwnershipGateController.cs`: holds local input and aiming off until ownership and the spawn pose are settled.
- `Player/NetworkedCharacterCameraOwnershipGuard.cs`: only the local player's camera and audio listener are active.
- `Player/Spawning/`: `PlayerSpawnService` (auto-created, persistent) and `SpawnPoint`.
- `Player/Debug/`: the paired capture tool. `SessionCaptureCoordinator` (F9 panel, pairing, bundle transfer), `NetcodeTraceRecorder`, `TraceMovementState`, `TraceBuildStamp`. `NetcodeDebugEngine` is an older log and scenario helper, kept for now.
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

- FishNet owns input history and replay. Do not add a second replay loop.
- Replay passes run with gameplay side effects off.
- The reconcile payload must carry every `MoveData` field the simulation reads. A missing field keeps its mispredicted value after a correction. No test catches this; a capture shows it as a class C episode.
- Do not enable `LocalInputCollector` or `PlayerAiming` directly; go through the ownership gate.
- Prediction must be enabled on the player's `NetworkObject`.

## Known issues

From the November 2026 captures (`MOVEMENT_DETERMINISM_PLAN.md`):

- A correction reaches the joinee about 11 ticks after the divergence.
- When the joinee's frame stalls, the host substitutes inputs and can run the joinee's ticks twice.
- Melee hits and pickups are host-only, so each one costs the joinee a correction.

## Where to start

- Prediction or reconcile bugs: `NetworkedCharacterPredictionReconcileService`, then the payloads, then take a capture.
- Spawn, respawn or ownership races: `PlayerSpawnService`, `NetworkedCharacterOwnershipGateController`.
- Remote player facing: `ApplySpectatorPresentationYawFromCurrentState` in `NetworkedCharacter`.
- Camera or input leaking onto remote players: `NetworkedCharacterCameraOwnershipGuard`.
- Taking a capture: `MOVEMENT_DETERMINISM_PHASE1_RUNBOOK.md`.
