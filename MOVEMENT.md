# Movement

There is one movement model. Its rules and default values were recovered from Deadlock (`Research/DeadlockMovement/BEHAVIOURS.md`; comments such as `B-GND-01` refer to entries there). It is the baseline to tune from, not a target to match. Heavy melee and parry are GAUNTLET's own.

## Files

All in `Assets/Scripts/Gameplay/Player/Movement/`.

| File | Role |
|---|---|
| `SurfCharacter.cs` | The component. `SimulationTick` is the entry point: input, parry and melee state, crouch, movement, melee hits. Also startup, respawn and loading a saved state |
| `SurfCharacter.Melee.cs` | The heavy melee and parry state machines, and the melee hit queries the host resolves |
| `SurfCharacter.Hitstun.cs` | Knockback-mode hitstun: what the rules see of the input, the cancel rule, the recovery buffer, and `ReceiveLaunch` (host) |
| `SurfCharacter.Hitlag.cs` | Knockback-mode hitlag: the hold before a launch flies, and the puncher's hold |
| `SurfCharacter.Presentation.cs` | `Update`: applies the simulated state to the transforms, view height and renderer |
| `SurfCharacter.Standalone.cs` | Stepping the simulation when no network session is running (offline play) |
| `SurfController.Deadlock.cs` | `ProcessMovement`, the movement tick: timers, dash, jumps, ground and air movement, slides |
| `SurfController.DeadlockWalls.cs` | Wall detection, wall jump, mantle |
| `SurfController.Melee.cs` | Movement while heavy melee is active |
| `SurfController.cs` | Ground detection, the swept collision motor, steps, crouch stance |
| `SurfPhysics.cs` | Depenetration and friction helpers |
| `MoveData.cs` | All per-tick state |
| `MovementConfig.cs`, `DeadlockMovementConfig.cs` | Session rules and values |

## What a tick does

`SimulationTick` clears the one-frame event flags, applies the input (during hitstun only its look angles; see "Hitstun"), updates parry and melee state, resolves crouch stance, and calls `ProcessMovement`:

1. Advance timers and stamina.
2. Find ground; refresh the late-jump window.
3. Walking: wall detection and mantle (not during hitstun; with `mantleRequiresJump`, as on the player prefab, only while jump is held, and that press does not also jump), then dash, then jumps (dash-jump, ground or late jump, wall jump, air jump), then ground movement (slide or friction and acceleration) or air movement.
4. Heavy melee replaces step 3: no dash or slide; a charge brakes on the ground and carries its momentum in the air (`heavyMeleeChargeAirDrag`), recovery drags on the ground, and a charge ignores movement input and the camera, so the momentum it started with carries. In recovery, input accelerates the character at `heavyMeleeSteerAcceleration` without adding speed beyond the larger of the carried speed and `heavyMeleeMoveSpeed`. The lunge keeps its speed and turns toward the look yaw at `heavyMeleeTurnRate`; the camera is never limited. An airborne charge hovers: gravity is off and vertical speed eases toward `heavyMeleeChargeSinkSpeed`.
5. Gravity, speed cap, then move and collide.

Melee hits are resolved only on the host, on a fresh tick. Prediction and replay never query live targets; the owner learns of a hit from the reconciled state.

## Mechanics

Ground friction and acceleration, ground jump and late jump, air jump, air strafing and air drag, ground dash, air dash, dash-jump, slide and dash-slide, slope slides, slide steering, wall jump with fatigue, mantle (with mantle-slide and a buffered jump), stamina. Values and their sources are in the tooltips in `DeadlockMovementConfig.cs`.

### Bounce surfaces

`BounceSurface` (`Assets/Scripts/Gameplay/World/`) goes on the GameObject that holds a level collider. A player touching one of its bouncing faces is thrown off along that face's normal: the speed into the surface is replaced by `max(minSpeed, impact × bounciness)`, capped at `maxSpeed`, and motion along the surface is kept. A bounce ends a dash or slide and, with `refreshAirMoves`, gives back the air dash and air jump. Faces further than `faceAngle` from the object's up axis are ordinary geometry, so the sides of a pad stay solid; 180 makes every face bounce (a bumper).

It is applied in two places in `SurfController.cs`: `FindGround` (a pad under the feet launches instead of grounding) and `MoveAndSlide` (a sweep that hits a pad bounces instead of clipping). It adds no `MoveData` state. The component's values are read by the simulation, so they must match on every peer and must not change during a session.

For level design: make the pad stand a little proud of the floor around it. A pad exactly flush with a neighbouring floor shares the ground sweep with it, and which one is hit is arbitrary until the player is fully over the pad. The prefab has no step-up, so a raised pad needs a ramp or a jump to get onto. In the editor, `GAUNTLET > Blockout > Add Bounce Pad` places one and `Make Selection Bouncy` converts selected pieces; the gym has a BOUNCE station.

Not done: there is no bounce event flag, so no sound or effect plays. During a melee charge the hover damps the launch.

Not implemented: down dash, sprint, landing and sprint slide boosts, slide-jump air drag (`Research/DeadlockMovement/TEST_TRIAGE.md`).

## Experimental abilities

Four abilities being tried out before any is committed to. Each has a switch and its values under Movement Config > Experimental (`ExperimentalAbilityConfig.cs`). They are off in code, so the baseline and its tests are unchanged, and on in `Player.prefab`. With `showDebugVisuals` the rocket and each blast radius are drawn as plain spheres and the local player gets a text readout (`AbilityVisuals`); there are no real effects or sounds.

| Ability | Input | What it does |
|---|---|---|
| Rocket | E or right mouse | A slow projectile along the look direction. It explodes on world geometry, on a player, or when `lifetime` ends. The blast pushes whoever fired it (`selfKnockback`, so it can be used to rocket jump) and pushes and damages other players. One in flight at a time; `gravity` above zero lobs it. |
| Slam | R, hold and release | Charges like the punch (hover; a hop first when started on the ground), then dives forward and down at the camera pitch held inside `diveAngle`. The dive turns toward the camera at `turnRate` but stays within `redirectAngle` of the direction it started in. Landing sends out a shockwave. Shares the punch's cooldown timer. With `requiresCharges` (on in `Player.prefab`) it needs a charge from a slam pickup (`MoveData.slamCharges`; the pickup adds one, up to 3) and starting it uses one. |
| Charge punch | Q (changes the punch) | Lunge distance runs from `distance.x` at the shortest charge to `distance.y` at full charge. `speedShare` sets whether the difference is in speed or in duration. |
| Jetpack | hold Space in the air | Starts once jump has stayed held for `holdDelay` after a jump, once per airtime, and lasts `duration`. While it lasts a jump press thrusts instead of air jumping; after it runs out the air jump works again. A tapped jump followed by a press is still an ordinary air jump. With `requiresFuel` (on in `Player.prefab`) it only works while the player holds `MoveData.jetpackFuel` from a jetpack pickup, and thrusting burns it. |

How they fit the simulation:

- The slam reuses the melee state machine with `MoveData.meleeKind = Slam`. Its movement is in `SurfController.Abilities.cs`, its charge and dive in `SurfCharacter.Abilities.cs`.
- The rocket is part of its firer's `MoveData` (`rocketActive`, `rocketPosition`, `rocketVelocity`, `rocketTimer`), stepped in `SimulationTick` with a sphere cast against world geometry. It is predicted and replayed with the player, and so is the push on the firer.
- Pickup buffs (faster melee and parry cooldowns, longer parry, parry break, shield, shield pierce, jetpack fuel) are timers and charges in `MoveData`, ticked at the start of `SimulationTick` (`PickupBuffs.cs`). Their strength is `MovementConfig.pickupBuffs`. Pickups grant them on the host; see `Assets/Scripts/Gameplay/Pickups/PICKUP_SYSTEM_ARCHITECTURE.md`.
- What a blast does to other players (damage through `Hurtbox.TakeHit`, knockback through `SurfCharacter.ApplyKnockback`; in Knockback mode percentage and a launch, see "Knockback") happens only on the host, on a fresh tick, like a melee hit. Each one costs the players it hits a correction. A rocket only collides with players on the host, so a direct hit is also a correction for the firer.
- Blasts ignore walls: there is no line-of-sight check.
- The rocket leaves from the middle of the player, not from the camera, so at close range it does not land exactly on the crosshair.

## Knockback

The first step toward the platform fighter in `docs/GAME_DIRECTION.md`: hits add a damage percentage, and the higher it is, the further hits launch. A launch takes control away for a while (hitstun). Leaving the stage's blast zone is a ring-out (see "Blast zones" below).

The switch is Movement Config > Combat > `mode` (`CombatConfig` in `MovementConfig.cs`). `Health` is the original game and the code default, so tests are unchanged. `Knockback` is set on `Player.prefab`. In Knockback mode health is not used and a hit never respawns anyone.

How a hit becomes a launch, all on the host:

1. The attacker writes the hit's direction and a strength multiplier onto the `Hitbox` (`launchDirection`, `launchScale`) and calls `Hurtbox.TakeHit`. Melee: the attacker's look yaw, tilted up by the hitbox's `launchAngle`; the charge punch multiplies by its charge (`chargePunch.launchScale`, x at the shortest charge, y at full). Rocket and slam: away from the blast centre with their usual lift (the direction `BlastPush` gives), multiplied by the falloff share. In Knockback mode a blast does not push other players itself.
2. `NetworkedCharacter.PlayerHurtboxComponent_OnTakeHit` runs the usual checks: team-mate, parry, shield. A team-mate's hit, a shield or a parry stops the whole hit: no percentage, no launch.
3. `ApplyKnockbackHitServer` adds the hit's `percent` to the target's percentage, then launches with the new value: `KnockbackMath.Launch(percent, launchBase, launchScaling, direction, weight) × launchScale`, which is `(launchBase + percent × launchScaling) / weight` m/s along the direction.
4. A parry throws the attacker instead, through the same function: away from the player who parried, tilted up by `combat.parryReflectAngle`, times `combat.parryReflectMultiplier`.
5. The launch goes through `SurfCharacter.ReceiveLaunch`, which ends what the player was doing and starts hitstun (see "Hitstun" below), then `ApplyKnockback` with `replaceVelocity`: it replaces the target's whole velocity rather than adding to it, so the same hit at the same percentage always sends them the same way, whether they were running into it or away. It ends a dash or slide and leaves the ground like any push. After that, ordinary movement (gravity, air drag, the speed cap, collision) carries them.

Where the values live:

| What | Where |
|---|---|
| Mode, weight, parry reflect, percentage for full red on the name | `movementConfig.combat` |
| Punch: `percent`, `launchBase`, `launchScaling`, `launchAngle` | The punch's `HitboxDefinition`. On the prefab that is the `Hitbox` component's own definition (`useComponentDefinition`); `movementConfig.heavyMeleeHitbox` holds the same values |
| Charge punch multiplier | `experimental.chargePunch.launchScale` |
| Rocket and slam: `percent`, `launchBase`, `launchScaling` | `experimental.rocket`, `experimental.slam`. `knockback` and `knockbackLift` still set the direction, `knockbackFalloff` the share at the edge |

First-pass values: a punch adds 12% and launches at 7 m/s plus 0.18 per percent, 30 degrees up. At 0% that is a nudge of about 2 m; at 100% it is 25 m/s, over 20 m on flat ground (estimated from gravity and air drag, not measured). Rocket: 8%, 8 + 0.15 per percent. Slam: 10%, 9 + 0.15 per percent.

The percentage is a server-owned SyncVar on `NetworkedCharacter` (`DamagePercent`), not part of `MoveData`: only the host reads it, at hit time. It is reset to zero on every spawn and respawn (`ApplyAuthoritativeSpawnPoseServer`). The launch is not predicted. The hit player learns of it from the next reconcile, like every hit, so each launch costs them a correction.

The charge punch's charge is not kept in `MoveData` once the lunge starts. The host reads it back from the lunge's duration (`ChargePunchConfig.ChargeFromLungeDuration`). With `speedShare` 1 the duration does not change with the charge, and the punch launches as if uncharged.

Shown by `PlayerHealthBillboard` (the name heats from white through yellow, orange and red to dark red at `fullHeatPercent`, with the number next to it, and the player's own colour moves to a marker in front) and by `StaminaUI` (the local player's exact percentage where the health bar was). In Health mode both are as before.

Not done yet: stocks (a ring-out only respawns); showing where the blast zone is; any influence over the flight during hitstun; a bounce or "tech" on hitting a wall or floor while launched.

### Hitstun

A launch takes control away for a time that grows with the launch's speed. It is in `SurfCharacter.Hitstun.cs`. Health mode never has hitstun, and `combat.hitstunEnabled` off goes back to launches with no hitstun and no cancel.

State, all in `MoveData` and the reconcile payload:

| Field | What |
|---|---|
| `hitstunTicks` | Ticks of no control left. Set only by the host |
| `hitstunBufferedPresses` | Jump, dash, rocket and melee presses kept for the first tick after hitstun (button bits) |
| `hitstunHeldLock` | Jump, melee and slam buttons held when hitstun took control, which count as released until they really are (button bits) |

Length: `seconds = clamp((speed - hitstunStartSpeed) × hitstunSecondsPerSpeed, 0, hitstunMaxSeconds)` (`KnockbackMath.HitstunSeconds`), rounded to whole ticks (`KnockbackMath.SecondsToTicks`). The defaults are 5 m/s, 0.025 s per m/s and 1.2 s. A punch at 0% (7 m/s) gives 0.05 s, at 100% (25 m/s) 0.5 s, at 150% (34 m/s) about 0.73 s; the cap is reached at 53 m/s. A rocket at 100% gives about 0.45 s. All values are in `movementConfig.combat`.

How it runs:

- The host sets it in `NetworkedCharacter.LaunchServer`, through `SurfCharacter.ReceiveLaunch`, in the same state change as the launch. Hits and the gym's test pads both get it. It is never predicted; the owner gets it from the next reconcile, with the launch.
- It ends on a fixed tick, whatever the speed. One tick is used at the end of every tick that started in hitstun. A launch that lands during the player's own tick (a parry reflect, a trade) does not use a tick that tick.
- A hit during hitstun keeps the longer of what is left and the new hit's length. When it makes it longer, presses kept for the recovery buffer are dropped.
- No control: the rules see only the look angles of the input (`ResolveControlInput`). Movement input, jump, dash, slide, crouch, melee, slam, rocket, parry and jetpack do nothing. The camera still turns. `lastInput` keeps the raw input, since it seeds the prediction of the next tick.
- Wall detection does not run at all, so there is no wall jump and no mantle. This keeps the most fragile code for determinism (`SurfController.DeadlockWalls.cs`) out of high-speed flights.
- Gravity, air drag, ground friction and collision carry the player as normal. On the ground the ordinary friction rules apply, with no input.
- Every cooldown keeps ticking: melee, parry, dash, rocket, stamina regeneration.
- The first-person camera stays steady.

The cancel rule (`SurfCharacter.CancelForHitstun`, one function) ends whatever the player was doing when a launch lands:

| Doing | Result |
|---|---|
| Punch or charge punch charging (hover), or holding before the charge | Cancelled; the cooldown is refunded, as if never used |
| Punch lunging, or in recovery | Cancelled, hitbox off; the cooldown runs |
| Slam charging | Cancelled; refunded, including its slam charge |
| Slam diving, or in recovery | Cancelled; the slam's cooldown runs |
| Dash, slide, mantle | End; their cooldowns keep running |
| Jetpack | Stops for the rest of this airtime; fuel already burned stays burned |
| Parry window | Closes (a hit into an open parry is parried, so this only happens with a test pad) |
| Rocket in flight | Nothing: it keeps flying and can still hit |
| Last wall seen | Forgotten |

The cancel runs on every Knockback-mode launch, even one too weak for any hitstun, so a lunge or a charge hover never steers a launch.

Recovery buffer: a press of jump, dash, rocket or melee in the last `recoveryBufferSeconds` (0.1 s, rounded to ticks) of hitstun is kept and acted on the first tick after it, once. Presses earlier in hitstun are dropped. A button held through hitstun starts nothing: a held jump does not jump (with `autoBhop`) and a held melee does not charge until it is pressed again, or was pressed inside the buffer. A kept melee press counts as that fresh press; the punch then charges as usual while the button stays down.

Trades: two players whose punches hit each other on the same host tick both land. The host simulates players one after the other, so the first punch to resolve would cancel the second player's lunge before its hit query ran. Instead, when a launch lands on a player whose punch is lunging and has not hit, `ReceiveLaunch` runs that punch's hit query first (`ResolveTradeHit`), then cancels it. Both players are launched and stunned whichever the host runs first. A punch that has already hit does not query again, so this cannot loop.

Shown by `StaminaUI` (STUNNED under the percentage, with a bar that empties), `PlayerHealthBillboard` (STUNNED flashing over the name of other players, from the state this peer shows for them) and `KnockbackTestPanel` (the hitstun of each launch).

Determinism: hitstun adds no physics queries and turns some off. It still changes what happens after a launch, so a paired LAN capture of launched players hitting walls, floors and each other, through `trace_report.py --gate`, is needed before it counts as safe.

### Hitlag

A hit holds the player hit still for a moment before its launch flies, and holds the puncher too. Besides the impact it gives, it hides the time a hit takes to reach a joiner: the host decides the hit, and the joiner hears of it only from a reconcile several ticks later. Without hitlag that reconcile puts them partway along the launch; with it, the reconcile usually arrives during the hold, so the replay releases the whole launch from the point of impact.

| `MoveData` field | |
|---|---|
| `hitlagTicks` | Held ticks left. Set only by the host |
| `pendingLaunch` | The launch velocity released when the hold ends (zero for the puncher, who keeps their velocity) |
| `punchStopTicks` | Ticks until a landed punch stops its puncher. Set only by the host |
| `punchStopHitlag` | The puncher's hitlag, started by that stop |

- `ReceiveLaunch` (host) still cancels what the player was doing and starts hitstun at once, but zeroes their velocity and puts the launch in `pendingLaunch` with `hitlagTicks`. `NetworkedCharacter.ApplyKnockbackHitServer` then holds the puncher (`ApplyAttackerHitlag`, `attackerHitlagShare` of it; punches only, not rockets or slams), or the player who parried a reflected punch.
- A held tick (`HoldForHitlag`, the first thing `SimulationTick` does) follows only the look angles and records the input; nothing moves and no timer runs, hitstun included. Presses near the end of a hold with no hitstun after it (the puncher) go to the recovery buffer. The last held tick adds `pendingLaunch` to the velocity, so the next tick flies.
- A hit during the hold replaces the pending launch and keeps the longer hold.
- The puncher's hit stop is late and gradual on purpose. Whether a punch landed is decided on the host, so a joiner learns it from a reconcile, and anything the hit does to the puncher's movement before then is pulled back. A landed punch keeps lunging at full speed for `punchHitStopDelaySeconds` (0.1 s, `punchStopTicks`), then brakes at `punchHitBrake` (80 m/s²) down to `punchHitEndSpeed` (0), and the lunge ends there; only then does the puncher's hitlag start (`punchStopHitlag`, from `ApplyAttackerHitlag`). A correction that arrives inside the delay costs nothing; one that arrives later costs the braking done so far, which grows with the square of the lateness (½ × brake × late²: 0.4 m at 0.1 s late) instead of the full lunge speed times it with a dead stop (2.2 m). The owner's correction smoothing draws that over `correctionSmoothingTime`. The cost is a carry past the point of contact. `punchHitBrake` 0 is a dead stop.
- The simulation must give the same velocity on the host, on a fresh tick and in a replay, so nothing here depends on whether a tick is replayed. Only the drawing does (correction smoothing).
- Hit confirm (presentation only, on a joiner): when the joiner's own lunge visibly touches another player as drawn on their screen, that player's model is held at the contact point (`hitConfirmHoldSeconds`, 0.3 s at most) until the host's hitlag for them arrives, and the hit sound plays. It only queries the drawn hurtboxes; the host still decides the hit. A punch the host decides missed lets go after the hold.
- Length: `seconds = clamp(hitlagBaseSeconds + speed × hitlagSecondsPerSpeed, 0, hitlagMaxSeconds)` (`KnockbackMath.HitlagSeconds`), in whole ticks. Defaults 0.1 s, 0.003 s per m/s, 0.25 s: a punch at 0% about 0.12 s, at 100% about 0.18 s. `combat.hitlagEnabled` off: launches fly at once, as before.
- Presentation: the model shakes while held (`hitlagShakeAmplitude`, `hitlagShakeFrequency` on `SurfCharacter`). The owner on a client draws a correction (the pull back to the point of impact, or any other) over `correctionSmoothingTime` instead of at once: the root, hurtboxes and sweeps stay exact, only the model and camera are drawn offset (`CorrectionOffset`). Corrections over `correctionSnapDistance` (a respawn) show at once.

### Blast zones

A blast zone is an axis-aligned box around the stage (`BlastZone`, `Assets/Scripts/Gameplay/World/`). A player whose position leaves it, through any side, the floor or the ceiling, is out: a ring-out. They respawn like a player at zero health, which also resets the percentage. It applies in both combat modes, so in Health mode falling off a map respawns you instead of falling forever.

- Only the host checks, in `NetworkedCharacter.CheckBlastZoneServer`, after each tick and before that tick's reconcile, against `MoveData.origin`. The simulation never reads the zone, so it is not in `MoveData`, nothing is predicted, and changing a zone does not affect determinism. The owner learns of the ring-out from the respawn (new movement epoch and spawn pose), like any respawn.
- A player not yet placed on a spawn point, or already respawning, is not checked.
- `NetworkedCharacter.RingedOutServer` (static event, server) fires before the respawn. Stocks and round-end code should listen to it.
- A scene may hold several `BlastZone`s: a player is out once outside all of them. The box is `size` centred on the object; rotation and scale are ignored. A position exactly on a face is still in.
- A scene with none gets one fitted around its level geometry the first time the host checks after a scene loads (`BlastZone.FitToLoadedScenes`): the bounds of every enabled, solid collider that is not a trigger, not a physics body, not part of a networked object and not in DontDestroyOnLoad, grown by 15 m sideways, 10 m down and 40 m up. The host logs the fitted box. A scene with no level geometry has no zone, and nobody is ever out.
- **GAUNTLET > Blockout > Add Blast Zone To Open Scene (fit to level)** adds an authored zone with the same fit, to move or resize by hand. The gym and lobby hub builders add one, and their checks fail if a spawn point is outside it.

The edges are not shown in game yet: that is part of the stage work in `docs/GAME_DIRECTION.md`. The zone's gizmo is drawn in the scene view.

### Testing launches in the gym

The gym (`Assets/Scenes/Dev/BlockoutGym.unity`) has a KNOCKBACK station: a row of pads at the west end of an open lane, with distance lines every 5 m measured from the pads. Each pad (`KnockbackTestPad`) launches whoever steps on it down the lane with a real attack's values from their own config (punch at 0, 50, 100 and 150%, a full-charge punch, rocket and slam at 100%), through the same host path as a hit (`NetworkedCharacter.TestLaunchServer`), and leaves their percentage at the pad's value. The rocket and slam pads use the real launch strength, but a fixed 45 degree direction instead of the blast's geometry.

`KnockbackTestPanel` (top right, only in a scene with the station) measures every launch of the local player, a pad or a real hit: launch speed, percentage and hitstun, highest point above the start, level distance from the start and time until landing, for the last six. On a host, `[` and `]` lower and raise your percentage by 10 and `\` resets it, so a real punch from a second player can be felt at any percentage. To change the pads, edit `KnockbackPads` in `BlockoutKit` and run **GAUNTLET > Blockout > Add Knockback Station To Open Scene** (or `-executeMethod BlockoutKit.AddKnockbackStationToGymBatch`).

## Tuning for feel

- Tune on `Assets/Prefabs/Player/Player.prefab`: SurfCharacter > Movement Config. Movement values are under **Deadlock**, in metres and seconds (1 Deadlock unit = 0.0254 m).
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

After a change to simulation code, take a paired LAN capture (`MOVEMENT_DETERMINISM_PHASE1_RUNBOOK.md`) and run `trace_report.py --gate`. The baseline from November 2026 is 17,053 compared ticks, 99.6% bit-identical, with no nondeterminism; every divergence traced to a melee hit, a pickup or a client frame stall. Both PCs were AMD (Ryzen 7 5825U and Ryzen 5 3600), so an Intel and AMD pair is untested. That baseline predates the removal of the legacy movement model and the experimental abilities; no capture has been taken since.

The analyzer puts the first divergent tick of each episode in one of three classes:

| Class | Signature | Meaning |
|---|---|---|
| A: input mismatch | The consumed input differs, or the host ran a substituted or extra tick | Tick or input pipeline, not the simulation |
| B: nondeterminism | Same pre-tick bits, same input, different post-tick bits | The simulation gave two answers |
| C: restore gap | The divergence first appears right after a reconcile restore | State missing from the reconcile payload |

`--gate` fails on any B or C. Ten minutes of movement-only LAN play with none of either is also the bar for trying symmetric rollback (`NETWORK_IMPLEMENTATION_OPTIONS.md`).

The most fragile code for this is wall detection and mantle start in `SurfController.DeadlockWalls.cs`. `UpdateDeadlockWall` runs an overlap and up to nine sweeps every airborne tick and sums the hit normals into state, and the wall, ledge and mantle-type decisions are threshold tests, so a last-bit difference in a PhysX result can become a wall jump on one machine and not the other. If a capture shows class B there, try in order:

1. Snap the probe normals and distances to a fixed grid before they enter state.
2. Add margin to the threshold tests, larger than the grid step.
3. Replace `Vector3.Angle` in the ledge check with a dot product against a precomputed cosine.

Two things that are safe today and stop being safe if the code changes:

- `groundObject` lives on the character, outside `MoveData`, and is not restored on reconcile. Nothing in the simulation reads it. If a movement rule starts to, it becomes a class C gap.
- Auto Sync Transforms is off, so world queries see collider poses as of the last sync. That only matters once world geometry moves.

## Known issues

- The ground sweep misses a single floor collider around 400 m across (200 m works). Large one-piece floors may break grounding.
- A ground dash carried off a ledge keeps its speed with gravity on; this was not checked against Deadlock.
- Moving platforms and dynamic obstacles are not supported by replay: world geometry is assumed static.
