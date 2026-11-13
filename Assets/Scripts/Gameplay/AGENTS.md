# Gameplay

The player simulation, input, combat hitboxes, pickups and presentation. Movement itself is documented in `MOVEMENT.md` at the project root; read that before changing anything under `Player/Movement/`.

## Layout

- `Player/Movement/`: `SurfCharacter` (component, `SimulationTick`, melee and parry state machines, presentation offsets), `SurfController*` (the movement tick, walls and mantle, melee movement, collision motor), `MoveData` (all per-tick state), `MovementConfig` and `DeadlockMovementConfig` (session rules), `PlayerAiming` (camera).
- `Player/Input/`: `InputFrame` is the tick input: button bits, press edges, quantized look angles, stick bytes. `LocalInputCollector` samples Unity input in `Update` and emits one frame per tick.
- `Combat/`: `Hitbox` and `Hurtbox`. Their shapes come from `MovementConfig.heavyMeleeHitbox` and `playerHurtbox`, pushed in by `SurfCharacter` at startup.
- `Pickups/`: spawn director, world items and effect definitions. See `Pickups/PICKUP_SYSTEM_ARCHITECTURE.md`.
- `Player/Presentation/`: `CharacterRenderer` drives the Animator and forwards one-frame events to `PlayerVFXController` and `PlayerSoundController`.

## Rules

- All state a later tick reads lives in `MoveData`. Adding a field means updating the reconcile payload, serializer and trace state too (`MOVEMENT.md`, "Adding or changing state").
- `SimulationTick(state, input, dt, allowGameplaySideEffects)` must give the same result for the same state and input on every peer. No reads of `Time`, transforms, random numbers or component fields that change at runtime.
- With `allowGameplaySideEffects` false (prediction and replay), nothing outside `MoveData` may change. Melee hits are resolved only by the host on a fresh tick; never query live targets during replay.
- Crouch input sets `slideRequested`. `crouching` is the actual collider stance and is only changed by `SurfController.Crouch`, which can refuse to stand under a ceiling. Every peer simulates the same crouch input.
- Pickups change `MoveData` (`maxStaminaBonus`, `staminaRegenBonus`), never `MovementConfig`. Use `SurfCharacter.MaxStamina` and `StaminaRegenRate` to read the effective values.
- Presentation reads `MoveData` and never writes it. One-frame flags such as `dashStartedThisFrame` are cleared at the start of each tick; act on them only for a newly rendered tick, or rollback will replay the effect.

## Gotchas

- `MovementConfig` is a serialized class on `SurfCharacter`, not a ScriptableObject. The tuned values are on `Assets/Prefabs/Player 1.prefab`; code defaults are the Deadlock baseline.
- `SurfCharacter` creates its `PlayerCollider` child at runtime and destroys any collider on the root.
- Collision uses the layers `Default`, `Ground` and `Player clip` (`SurfPhysics.groundLayerMask`). Players do not collide with each other.
- Without a `NetworkedCharacter`, or before the network starts, `SurfCharacter.Update` runs the simulation itself (offline play and some tests).
- `PlayerAiming` disables `CinemachineInputAxisController` so its own turn clamp works; heavy melee lowers the clamp.

## Where to start

- Feel and tuning: the prefab's Movement Config, then `SurfController.Deadlock.cs`.
- Melee and parry: `SurfCharacter.UpdateMeleeState`, `UpdateParryState`, `ProcessHitboxes`, and `SurfController.Melee.cs`.
- Input bugs: `LocalInputCollector`, then `SurfCharacter.ApplyInputToState`.
- Animation and effects: `CharacterRenderer`, `PlayerVFXController`.
