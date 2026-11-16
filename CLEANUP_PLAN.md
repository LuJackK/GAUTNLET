# Codebase cleanup: draft inventory

Date: 2026-11-13. Status (2026-11-16): phases 1 to 4 are done, and so is phase 5 apart from the renames. The sections below are the original plan, kept as a record.

Still open:

- **Paired capture.** Phase 4's exit check, one capture through `trace_report.py --gate`, has not been run. The trace schema is now 2 and the wire version 5, so both PCs need a fresh build. The capture will also cover the ability and dedicated-server work that landed after the cleanup.
- **Renames (phase 5).** The `Fragsurf` namespace and the `Surf*` class names are unchanged. The new names are not chosen yet.

Done on 2026-11-16:

- **FishNet demos.** `Assets/FishNet/Demos/` is deleted. `Assets/Resources/NetworkManager.prefab` was a variant of the demo NetworkManager; it is now a standalone prefab without the demo HUD canvas (which was disabled). The demo prefabs are out of `DefaultPrefabObjects.asset`. Four of the scenes in `Assets/Scenes/Recovery/` still point at the demo NetworkManager and will show a missing prefab if opened.
- **`NetcodeDebugEngine` (D3).** Deleted. It was on no scene or prefab and nothing created it, so every call into it returned immediately.
- **Phase 5 layout.** `Multiplayer/Player/Debug/` is now `Diagnostics/`. `SurfCharacter.cs` is split into partial files (`.Melee.cs`, `.Presentation.cs`, `.Standalone.cs`) with no code changes.

Differences from the plan as written: `MOVEMENT_OVERHAUL.md` went to `docs/legacy/` and `MOVEMENT.md` is new; the replay harness was deleted (D6), so `ReplayHarnessPlayModeTests` is gone and the two tests that used its environment build a plain character; the standalone simulation path in `SurfCharacter` stays because offline play uses it.

## Direction

- One movement model: the Deadlock model. It is the baseline to tune from for game feel.
- Heavy melee and parry are GAUNTLET's own mechanics and stay. They currently live inside the legacy movement path and get moved out of it, not removed.
- The world-rollback scaffolding and the networking options are an ongoing experiment and stay.
- Old approaches are deleted, not kept behind flags. Git history is the archive.
- Old docs and plans move to `docs/legacy/`. They are kept, but out of the way.
- Tests cover only what would do real damage if it broke silently.

Safety net for every step: the play-mode tests that remain, plus one paired LAN capture through `trace_report.py --gate` at the end of each phase that touches simulation code. The baseline is 17,053 compared ticks, 99.6% bit-identical, with no nondeterminism.

## Decisions (answered 2026-11-13)

| # | Question | Decision |
|---|---|---|
| D1 | Deadlock number tests | Trim to about one per mechanic. Code defaults stay frozen as the Deadlock baseline; feel is tuned on the prefab's serialized values. |
| D2 | Correction gate | Delete, with its tests. |
| D3 | `NetcodeDebugEngine` and `NetcodeDiagnosticsHUD` | Not answered. The HUD reads the correction gate and is in no scene, so it goes with D2. The engine stays until decided. |
| D4 | Scenes outside the build | Keep all of them, including `Assets/_Recovery/`. |
| D5 | Legacy-only tuning (Source air strafe, legacy coyote) | Delete with the legacy model. |
| D6 | Replay harness and standalone replay | The harness is not used. Delete it and the standalone replay entry point it drives. |

## Phase 1: Docs (no code risk)

Move to `docs/legacy/` (all describe superseded approaches or finished work):

| File | Last changed | Why legacy |
|---|---|---|
| `FISHNET_NETWORKING_MIGRATION_PLAN.md` | 2026-03 | Migration done |
| `SERVER_CLIENT_REFACTOR_PLAN.md` | 2026-03 | Superseded |
| `MOVEMENT_SYNC_FIXES.md` | 2026-03 | Pre-overhaul fixes |
| `NETWORK_SYNC_REWORK_PLAN.md` | 2026-03 | Superseded |
| `GAME_LOOP_DOCUMENTATION.md` | 2026-03 | Describes the old loop |
| `CODEBASE_READING_GUIDE.md` | 2026-04 | Describes the old structure |
| `NETCODE_BASELINE_CHECKLIST.md` | 2026-04 | Superseded by the capture tool |
| `NETCODE_DEBUG_PROGRESS.md` | 2026-04 | Finished debugging log |
| `NETCODE_MULTI_AGENT_SPRINT_BOARD.md` | 2026-04 | Finished sprint |
| `DETERMINISTIC_REPLAY_HARNESS_PLAN.md` | 2026-04 | Harness built |
| `ROLLBACK_AUDIT.md` | 2026-09 | Audit of a baseline that has since been fixed |
| `RELIABLE_CHARACTER_ROLLBACK.md` | 2026-09 | Follow-up to that audit, done |
| `LAN_NETCODE_DIAGNOSTICS_PLAN.md` | 2026-09 | Tool built; the runbook replaces it |

Stay at the root as current:

- `MOVEMENT_DETERMINISM_PLAN.md` and `MOVEMENT_DETERMINISM_PHASE1_RUNBOOK.md`, updated with the capture results.
- `NETWORK_IMPLEMENTATION_OPTIONS.md` and `WORLD_ROLLBACK_IMPLEMENTATION.md` (the ongoing experiment).
- `MOVEMENT_OVERHAUL.md`, rewritten as `MOVEMENT.md` once the legacy model is gone: Deadlock model, melee, parry, and the simulation contract only.
- This file, until the cleanup is finished.

Write new:

- A short root `README.md`: what the game is, the runtime flow in ten lines, where each doc lives, how to run tests and a capture. It replaces the two stale guides.
- The four `AGENTS.md` files (`Gameplay`, `Multiplayer`, `Shared`, `UI`), rewritten from the code as it is. Today each carries a "current contract" section stacked on top of text it says is superseded.

`Research/DeadlockMovement/` stays as is. It is the source for the movement baseline.

## Phase 2: Dead files (no behaviour change)

Delete:

- `Ladder.cs`, `Water.cs`, `CameraWaterCheck.cs`, `InputButtons.cs`: no scene or prefab references any of them.
- `Assets/FishNet/Demos/` (312 files). No game script uses it. I still need to confirm no scene or prefab references a demo script before deleting.
- Unity template leftovers: `Assets/TutorialInfo/`, `Assets/Readme.asset`.
- `Assets/New Animation.anim`, `Assets/New Terrain.asset`, `Assets/New Actions.inputactions`, after checking each for references.
- `UpgradeLog.htm` at the root.

Stop tracking (generated by Unity, should be in `.gitignore`): the nine `.csproj` files, `GAUTNLET.sln` and `GAUNTLET.slnx` at the root.

## Phase 3: Tests (about 126 down to about 40)

Rule: keep a test if breaking what it guards would be silent and expensive. Drop tests that pin tuning values, legacy behaviour, or things you would see immediately by playing.

| File | Now | Keep | What stays |
|---|---|---|---|
| `ConnectedCharacterRollbackTests` | 1 | 1 | The only test through real FishNet replicate and reconcile |
| `ReplayHarnessPlayModeTests` | 5 | 3 | Same trace replays identically on the real prefab; converges through delayed corrections; slide-hop and melee through corrections. Re-recorded on the Deadlock model |
| `ReliableCharacterRollbackTests` | 18 | 5 | Repeated rollback matches every saved field; missing input holds controls without inventing presses; created input keeps press edges; old-life reconcile cannot move a respawned player; upgrade snapshot restores |
| `AuthoritativeStateRegressionTests` | 4 | 3 | Reconcile round trip preserves state; restore reapplies the crouch collider; melee replay never hits live targets |
| `WorldRollbackHistoryTests` | 5 | 5 | Kept whole with the experiment. Two of these catch a new `MoveData` field that was not added to the wire format, which is the most valuable guard in the suite |
| `WorldCombatResolverTests` | 4 | 4 | Kept with the experiment |
| `NetcodeTraceTests` | 4 | 2 | Trace state matches the serializer bit for bit; the writer exports a complete bundle |
| `MovementPresentationContractTests` | 2 | 1 | The prefab's animator bindings exist with the right types |
| `MovementMotorTests` | 44 | 6 | Legacy tuning tests go. Ported to the Deadlock model: thin wall stops a fast mover, wall contact keeps tangential motion, small step is climbed, low ceiling blocks uncrouch, crouch restore keeps feet fixed, melee charge hover replays from a snapshot |
| `StateDivergenceEvaluatorTests` | 9 | 0 | Goes with the correction gate (D2) |
| `DeadlockMovementTests` | 34 | about 10 | One per mechanic (D1): walk, stop, jump, air jump, ground dash, air dash, dash-jump, slide, wall jump, mantle |

`Tools/NetcodeDiagnostics/test_trace_report.py` stays as is.

The six ported motor tests must exist and pass on the Deadlock model before the legacy model is deleted in phase 4.

## Phase 4: Legacy movement model (simulation code; capture gate applies)

Today `SurfController.ProcessMovement` runs the Deadlock path unless the character is in heavy melee, in which case it falls through to the legacy path. So the legacy file is both the old walking model and the live melee movement.

1. Move melee movement (charge friction, steering, hover, lunge, gravity during melee) into its own `SurfController.Melee.cs`. Shared helpers it needs (`FindGround`, `MoveAndSlide`, `TryStep`, `Steer`, crouch and collider height) stay in `SurfController.cs`.
2. Delete the legacy walk, jump, dash, slide and air code, and the `MovementModel` enum and switch.
3. Delete the legacy fields from `MovementConfig`: the legacy jump, dash, ground, air, crouch and slide tuning, all `[HideInInspector]` leftovers, and the seven underwater fields. Keep stamina, slope limit, step and ground-snap settings, presentation settings (slide tilt, dash roll, animation speeds), melee, parry and hitboxes, after confirming which of these the Deadlock path and melee actually read.
4. Delete the retired state from `MoveData`: ladder and underwater fields, `upMove`, `toggleCrouch`, `rigidbodyPushForce`, the ladder enable flags, and any legacy-only fields the Deadlock path never reads.
5. Follow that through the three places that list every field: the reconcile payload, `WorldMovementSerializer` (wire version bump) and `TraceMovementState` (trace schema bump, with the field lists in `trace_report.py`).
6. Delete `ShouldIgnoreCrouchForForeignSimulation` and `StripCrouchState`. The flag always returns false.
7. Delete the correction gate and debug engine per D2 and D3.

Captures taken before the schema bump stay readable only by the analyzer version that matches them. That is acceptable; the results are recorded in the determinism plan.

Exit check: remaining tests green, then one paired capture covering all scenarios with zero class B or C episodes.

## Phase 5: Layout and naming (optional, last)

Only after the above, and only if it still feels hard to navigate:

- `Assets/Scripts/Multiplayer/Player/Debug/` holds the capture tool, which is now core tooling. Rename to `Diagnostics/`.
- The `Fragsurf` namespace and the `Surf*` class names come from the original movement library and no longer describe the game. Renaming touches every file and the prefab script references, so it is cheap to defer and expensive to do twice.
- `SurfCharacter.cs` is 1,207 lines mixing simulation, melee state, presentation offsets and standalone play. Splitting it is a refactor, not a cleanup; I would do it as its own task.

## Not touched

- `Assets/Scripts/Multiplayer/World/` and its tests (ongoing experiment).
- `Research/DeadlockMovement/`.
- Pickups, UI, spawning, presentation and audio code.
- `Tools/NetcodeDiagnostics/` and the capture recorder, apart from the schema bump.
