# Gameplay

The player simulation, input, combat hitboxes, pickups and presentation. Movement itself is documented in `MOVEMENT.md` at the project root; read that before changing anything under `Player/Movement/`.

## Layout

- `Player/Movement/`: `SurfCharacter` (the component, split by concern: `SurfCharacter.cs` holds `SimulationTick` and state loading, `.Melee.cs` the melee and parry state machines, `.Presentation.cs` `Update` and the view offsets, `.Standalone.cs` offline stepping, `.Abilities.cs` the experimental abilities), `SurfController*` (the movement tick, walls and mantle, melee movement, collision motor), `MoveData` (all per-tick state), `MovementConfig` and `DeadlockMovementConfig` (session rules), `PlayerAiming` (mouse look; owns the look yaw and pitch).
- `Player/Movement/*.Abilities.cs`, `ExperimentalAbilityConfig.cs`: the experimental abilities (rocket, slam, charge punch, jetpack). See `MOVEMENT.md`, "Experimental abilities".
- `Player/Input/`: `InputFrame` is the tick input: button bits, press edges, quantized look angles, stick bytes. `LocalInputCollector` samples Unity input in `Update` and emits one frame per tick; keys come from the player's bindings (`KeyBindings`, `Assets/Scripts/UI/Settings/`), and both it and `PlayerAiming` ignore input while `UIRoot.BlocksGameplay`. `PlayerAiming` scales look by `GameSettings` sensitivity and invert; `PlayerCamera` takes its base field of view from `GameSettings` when the player set one.
- `Combat/`: `Hitbox` and `Hurtbox`. Their shapes come from `MovementConfig.heavyMeleeHitbox` and `playerHurtbox`, pushed in by `SurfCharacter` at startup. `IPunchable` is for things a punch acts on that are not players (pickups, objectives). `KnockbackMath` is the launch and hitstun-length formula for Knockback mode (`MOVEMENT.md`, "Knockback"); it has no Unity object dependencies, keep it that way so it stays unit-tested.
- `World/`: level pieces. `BounceSurface` makes a collider bouncy; the movement tick reads it (`MOVEMENT.md`, "Bounce surfaces"). `BlastZone` is the box a player is out once they leave; only the host reads it, after the tick, never the simulation (`MOVEMENT.md`, "Blast zones"). A scene without one gets one fitted around its colliders.
- `Pickups/`: spawn director, world items and effect definitions. See `Pickups/PICKUP_SYSTEM_ARCHITECTURE.md`. The buffs pickups grant are simulation state: `Player/Movement/PickupBuffs.cs`.
- `Player/Presentation/`: `CharacterRenderer` drives the Animator and forwards one-frame events to `PlayerVFXController` and `PlayerSoundController`. `PlayerCamera` is the third-person camera.

## Rules

- All state a later tick reads lives in `MoveData`. Adding a field means updating the reconcile payload, serializer and trace state too (`MOVEMENT.md`, "Adding or changing state").
- `SimulationTick(state, input, dt, allowGameplaySideEffects)` must give the same result for the same state and input on every peer. No reads of `Time`, transforms, random numbers or component fields that change at runtime.
- With `allowGameplaySideEffects` false (prediction and replay), nothing outside `MoveData` may change. Melee hits are resolved only by the host on a fresh tick; never query live targets during replay.
- Crouch input sets `slideRequested`. `crouching` is the actual collider stance and is only changed by `SurfController.Crouch`, which can refuse to stand under a ceiling. Every peer simulates the same crouch input.
- Pickups change `MoveData` (`maxStaminaBonus`, `staminaRegenBonus`, and the buff timers and charges in `PickupBuffs.cs`), never `MovementConfig`. Use `SurfCharacter.MaxStamina` and `StaminaRegenRate` to read the effective values, and the `PickupBuffs` helpers to read a buff.
- Look angles come from `PlayerAiming.Yaw` and `Pitch`. Never read them from the camera transform (`SurfCharacter.viewTransform`); the camera is presentation and the melee lunge direction depends on these angles.
- Knockback mode (`MovementConfig.combat.mode`): every hit on another player, punch, charge punch, rocket, slam or parry reflect, launches through `KnockbackMath` in `NetworkedCharacter.ApplyKnockbackHitServer`, on the host only. Do not compute a launch anywhere else, and do not predict it. The gym's `KnockbackTestPad` goes through the same path (`TestLaunchServer`); it is a test tool, not a game mechanic. The attacker only fills in `Hitbox.launchDirection` and `launchScale` before `TakeHit`.
- Hitstun (`SurfCharacter.Hitstun.cs`, `MOVEMENT.md` "Hitstun"): only `ReceiveLaunch`, called from `LaunchServer`, sets it, and it applies the one cancel rule (`CancelForHitstun`). Add a new ability's "what a launch ends" there, not as a special case in the ability. Rules read this tick's input through `_control` (from `ResolveControlInput`), never `state.lastInput`, so hitstun and the recovery buffer apply to them; `lastInput` stays the raw input because it seeds prediction.
- Presentation reads `MoveData` and never writes it. One-frame flags such as `dashStartedThisFrame` are cleared at the start of each tick; act on them only for a newly rendered tick, or rollback will replay the effect.

## Gotchas

- `MovementConfig` is a serialized class on `SurfCharacter`, not a ScriptableObject. The tuned values are on `Assets/Prefabs/Player/Player.prefab`; code defaults are the Deadlock baseline.
- `SurfCharacter` creates its `PlayerCollider` child at runtime and destroys any collider on the root.
- Collision uses the layers `Default`, `Ground` and `Player clip` (`SurfPhysics.groundLayerMask`). Players do not collide with each other.
- Without a `NetworkedCharacter`, or before the network starts, `SurfCharacter.Update` runs the simulation itself (offline play and some tests).
- `PlayerAiming.maxTurnSpeed` is a yaw limit in degrees per second (unlimited when zero or negative). Nothing sets it at runtime. Heavy melee does not limit the camera; the lunge's velocity turns toward the look yaw at `MovementConfig.heavyMeleeTurnRate` inside the simulation.
- Set the look direction from code with `PlayerAiming.SetLook`. Writing the body or camera rotation directly is overwritten on the next frame.

## Camera

`PlayerCamera` sits on the `Main Camera` under the player prefab. It is a rigid over-the-shoulder boom: rotation is `PlayerAiming.ViewRotation` (look angles plus view punch), position is `pivotOffset`, then `shoulderOffset` sideways, then `distance` back. Nothing is damped, so the camera cannot lag behind the player at speed. A sphere cast along the boom (layers from `SurfPhysics.groundLayerMask` unless `collisionMask` is set) pulls the camera in front of geometry, and the player model is hidden while the boom is shorter than `hideBodyDistance`. The field of view widens with speed (`speedFovBoost` degrees between `speedFovStartSpeed` and `speedFovFullSpeed`, read from `MoveData.velocity`), opening fast and easing back slowly; it keys off speed alone, so anything that makes the player fast gets it, not only melee. The base field of view is the `Camera` component's own value. It runs in `LateUpdate`, after `SurfCharacter.Update` has placed the interpolated root.

Cinemachine was removed in November 2026 and is not a project dependency. The old rig was a damped orbit that always looked at the player, which put the camera inside the player during fast melee and fed a damped pitch into the simulation. Do not add it back for the player camera. The scenes in `Assets/Scenes/Recovery/` still contain the old rig; treat those as history.

## Where to start

- Feel and tuning: the prefab's Movement Config, then `SurfController.Deadlock.cs`.
- Camera framing, wall handling or look feel: `PlayerCamera`, then `PlayerAiming`.
- Experimental abilities: `ExperimentalAbilityConfig`, then `SurfCharacter.Abilities.cs` and `SurfController.Abilities.cs`. `AbilityVisuals` is their placeholder presentation.
- Pickups, their hitboxes, buffs and punch-to-claim: `Pickups/PICKUP_SYSTEM_ARCHITECTURE.md`.
- Melee and parry: `SurfCharacter.Melee.cs` (`UpdateMeleeState`, `UpdateParryState`, `ProcessHitboxes`) and `SurfController.Melee.cs`.
- Input bugs: `LocalInputCollector`, then `SurfCharacter.ApplyInputToState`.
- Animation and effects: `CharacterRenderer`, `PlayerVFXController`.

## Deferred VFX work

Not needed yet; each is marked `TODO(vfx)` at the code it concerns.

- Cue table: move the event-to-prefab mapping out of `PlayerVFXController` into a ScriptableObject (event, prefab, attach point, offset). Do it when a second character or skin set needs different effects.
- Dash lines as particles: replace the pooled `LineRenderer`s (`SpawnDashLines`, `DashLineEffect`) with one stretched-billboard Particle System prefab. Code keeps choosing count, spread and direction; the prefab owns width, colour and fade.
- `AbilityVisuals`: replace the code-built placeholder spheres with authored effect prefabs when the experimental abilities get real effects. Its `Shader.Find` material can be stripped from a build.
