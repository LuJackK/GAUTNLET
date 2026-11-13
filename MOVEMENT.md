# Movement

There is one movement model. Its rules and default values were recovered from Deadlock (`Research/DeadlockMovement/BEHAVIOURS.md`; comments such as `B-GND-01` refer to entries there). It is the baseline to tune from, not a target to match. Heavy melee and parry are GAUNTLET's own.

## Files

All in `Assets/Scripts/Gameplay/Player/Movement/`.

| File | Role |
|---|---|
| `SurfCharacter.cs` | The component. `SimulationTick` is the entry point: input, parry and melee state machines, crouch, movement, melee hits. Also presentation offsets and offline play |
| `SurfController.Deadlock.cs` | `ProcessMovement`, the movement tick: timers, dash, jumps, ground and air movement, slides |
| `SurfController.DeadlockWalls.cs` | Wall detection, wall jump, mantle |
| `SurfController.Melee.cs` | Movement while heavy melee is active |
| `SurfController.cs` | Ground detection, the swept collision motor, steps, crouch stance |
| `SurfPhysics.cs` | Depenetration and friction helpers |
| `MoveData.cs` | All per-tick state |
| `MovementConfig.cs`, `DeadlockMovementConfig.cs` | Session rules and values |

## What a tick does

`SimulationTick` clears the one-frame event flags, applies the input, updates parry and melee state, resolves crouch stance, and calls `ProcessMovement`:

1. Advance timers and stamina.
2. Find ground; refresh the late-jump window.
3. Walking: wall detection and mantle, then dash, then jumps (dash-jump, ground or late jump, wall jump, air jump), then ground movement (slide or friction and acceleration) or air movement.
4. Heavy melee replaces step 3: no dash or slide; drag on the ground and bounded steering while charging or recovering; the lunge keeps its velocity. A charge hovers.
5. Gravity, speed cap, then move and collide.

Melee hits are resolved only on the host, on a fresh tick. Prediction and replay never query live targets; the owner learns of a hit from the reconciled state.

## Mechanics

Ground friction and acceleration, ground jump and late jump, air jump, air strafing and air drag, ground dash, air dash, dash-jump, slide and dash-slide, slope slides, slide steering, wall jump with fatigue, mantle (with mantle-slide and a buffered jump), stamina. Values and their sources are in the tooltips in `DeadlockMovementConfig.cs`.

Not implemented: down dash, sprint, landing and sprint slide boosts, slide-jump air drag (`Research/DeadlockMovement/TEST_TRIAGE.md`).

## Tuning for feel

- Tune on `Assets/Prefabs/Player 1.prefab`: SurfCharacter > Movement Config. Movement values are under **Deadlock**, in metres and seconds (1 Deadlock unit = 0.0254 m).
- Leave the code defaults alone. They are the Deadlock baseline, and `DeadlockMovementTests` pins them, so tuning on the prefab never breaks a test and the baseline stays available to compare against.
- The prefab already differs from the baseline in places (for example `autoBhop` off, `doubleJumpDelay` 0.05, `staminaRegenDelay` 0.1).
- Config is fixed for a session and must be identical on every peer. The capture tool refuses to pair builds whose configuration differs.
- Rules that sit outside the Deadlock block: `autoBhop`, `maxJumps`, `doubleJumpDelay`, `maxStamina`, `staminaRegenDelay`, `dashCooldown`, `maxVelocity`, `slopeLimit`, ground snapping, and all melee and parry values.

## Adding or changing state

Anything a later tick reads must be a field on `MoveData`, never a field on a component or controller. `SurfController` can be recreated between any two ticks without changing the result.

A new `MoveData` field has to be added in four places:

1. `MoveData.cs`.
2. The reconcile payload: `NetworkedCharacterReconcileData`, plus build and apply in `NetworkedCharacterPredictionReconcileService`.
3. `WorldMovementSerializer` (field list, write, read; bump `Version`).
4. `TraceMovementState` (bump the trace schema if fields are removed or change meaning) and the field sets at the top of `trace_report.py`.

Tests fail if 3 or 4 is missed. Nothing fails if 2 is missed: the field then silently keeps its mispredicted value after a correction, which shows up as a class C episode in a capture. Check it by hand.

Reset new fields on respawn where needed (`SurfCharacter.BuildRespawnState`).

## Determinism

After a change to simulation code, take a paired LAN capture (`MOVEMENT_DETERMINISM_PHASE1_RUNBOOK.md`) and run `trace_report.py --gate`. The baseline from November 2026 is 17,053 compared ticks with no nondeterminism; every divergence traced to a melee hit, a pickup or a client frame stall.

The most fragile code for this is wall detection and mantle start: many physics queries feeding threshold tests.

## Known issues

- The ground sweep misses a single floor collider around 400 m across (200 m works). Large one-piece floors may break grounding.
- A ground dash carried off a ledge keeps its speed with gravity on; this was not checked against Deadlock.
- Moving platforms and dynamic obstacles are not supported by replay: world geometry is assumed static.
