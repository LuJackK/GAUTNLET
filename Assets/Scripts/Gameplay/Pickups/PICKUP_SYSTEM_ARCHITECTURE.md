# Pickups

## Pieces

- `PickupSpawnLocation`: a scene marker with a spawn interval and a pool of `PickupDefinition` assets it may spawn.
- `PickupSpawnDirector`: owns the timers. On the host it picks from each pool, instantiates the definition's prefab and spawns it through FishNet. Auto-created in any scene that has a location.
- `PickupWorldItem`: the pickup in the world. Applies its definition's effect to whoever claims it, then despawns.
- `PickupDefinition`: what designers put in pools. Names the pickup, its prefab, its effect and how it is claimed.
- `PickupEffectDefinition`: what claiming does. One ScriptableObject subclass per kind of effect.

## Claiming

`PickupDefinition.claimMode` is `TouchOrPunch` (default), `Touch` or `Punch`.

- Touch: the player's collider is inside the pickup's trigger. A player who could not use it on entering (full health) takes it as soon as they can, without leaving and re-entering.
- Punch: the punch's hitbox overlaps the pickup's trigger during the lunge. The punch does not stop on a pickup. A `Punch` pickup does nothing when walked through.

Punching goes through `IPunchable` (`Gameplay/Combat/IPunchable.cs`). `SurfCharacter` calls `TryPunch` on every `IPunchable` its punch hitbox overlaps, on the host, on layers in `SurfCharacter.punchableLayers` (everything by default). Anything else that should react to a punch, such as an objective, implements the same interface; nothing else is needed. The slam's shockwave and the rocket do not punch.

Claims are resolved on the host only. The owner sees the result in the next reconcile.

## Model and hitbox

The prefab root holds the trigger, the `NetworkObject` and `PickupWorldItem`, and stays where it was spawned. The model is a child (`visual`) that bobs and spins.

With `fitTriggerToVisual` on (default) the trigger is a vertical capsule measured from the model's mesh vertices: as wide as the model's widest point from the root's vertical axis, and as tall as the model plus `floatAmplitude` above and below. So it matches the model through the spin, and covers it wherever it is in its bob on any peer (each peer bobs on its own clock, which is why the trigger does not bob). `triggerPadding` adds reach; zero is the model's own size. Swap the model and the trigger follows; nothing is set by hand. A mesh imported without Read/Write is measured by its bounding box, which is too wide for a round model, so enable Read/Write on pickup meshes.

With `fitTriggerToVisual` off, the collider on the prefab is used as authored.

## Placeholder pickups

`Tools > Pickups > Build Placeholder Pickups` (`Assets/Editor/Pickups/PickupPlaceholderBuilder.cs`) builds one capsule prefab per pickup with its own colour, plus its material, effect and definition, and registers the prefabs with FishNet. It only creates what is missing, so tuned assets are not overwritten. To add a pickup, add a line to its `Pickups` table and run it.

| Pickup | Colour | Effect |
|---|---|---|
| Health | green | +1 health |
| Stamina Regen | yellow | stamina regenerates faster, permanently |
| Max Stamina | orange | +2 max stamina, permanently |
| Fast Melee | red | melee cooldown halved for 20 s |
| Shield Pierce | purple | punches damage through shields for 20 s |
| Parry Boost | cyan | parry cooldown halved and parry window 1.5x for 20 s |
| Parry Break | pink | the next punch goes through a parry and ends it |
| Jetpack | white | 6 s of jetpack fuel (adds up to 12 s) |
| Shield | blue | absorbs the next hit, for 30 s |

Prefabs are in `Assets/Prefabs/Pickups/`, materials in `Assets/Art/Materials/Pickups/`, the new definitions and effects in `Assets/Data/Pickups/`. The three older definitions (`HealthDef`, `regen`, `maxStamm`) are still under `Assets/Art/Pickups/` and now point at the capsule prefabs.

The gym (`Assets/Scenes/Dev/BlockoutGym.unity`) has a PICKUPS station: one spawn point per definition, in a row at the back of the level (the far end of the floor from the spawns), respawning 3 s after being taken. `GAUNTLET > Blockout > Add Pickup Station To Open Scene` rebuilds it from the definitions in the project, so run it again after adding a pickup.

## Map point pads

Prefabs in `Assets/Prefabs/MapPoints/` to drop into a map, built by **GAUNTLET > Map Points > Build Map Point Prefabs** (`Assets/Editor/MapPoints/MapPointPadBuilder.cs`) from one pad model with four floor colours (`Assets/Art/Models/MapPoints/`). The root is the ground the pad stands on; the pad is about 2.5 m across, has no collider, and its base sinks into the floor.

| Prefab | Is | Pool (random) |
|---|---|---|
| `SpawnPad_Green` | a `SpawnPoint` (team -1; set it per pad for team maps) | |
| `ItemPad_White` | a `PickupSpawnLocation`, every 20 s | Health, Stamina Regen, Max Stamina, Jetpack |
| `ItemPad_Red` | a `PickupSpawnLocation`, every 25 s | Fast Melee, Shield Pierce, Parry Break |
| `ItemPad_Blue` | a `PickupSpawnLocation`, every 25 s | Shield, Parry Boost |

The pickup appears 1 m above the pad (the `ItemPoint` child). Pools and intervals are a first guess: edit them on the prefabs (or a single instance). The builder only makes prefabs that are missing, so it does not overwrite them.

## Buffs

The six ability pickups all use `BuffPickupEffectDefinition`. Each buff is state in `MoveData`, so it is predicted, reconciled and rolled back with the player. The rules are in `Player/Movement/PickupBuffs.cs`.

Tuning is split in two:

- On the effect asset: which buff, `durationSeconds` (zero is no time limit), `amount` (charges for Parry Break and Shield, seconds of fuel for Jetpack), `stacking` (`Refresh` tops up, `Add` accumulates) and `cap`.
- On the player prefab, Movement Config > Pickup Buffs (`PickupBuffConfig`): how strong the buffs are (`meleeCooldownMultiplier`, `parryCooldownMultiplier`, `parryDurationMultiplier`), `parryBreakSpentOnMiss`, and `keepOnDeath`.

| Buff | State | Rule |
|---|---|---|
| MeleeCooldown | `meleeCooldownBuffTimer` | The melee cooldown (punch and slam share it) runs down faster while active. Applies to a cooldown already running. |
| ParryBoost | `parryBuffTimer` | The parry cooldown runs down faster and a parry started while active lasts longer. |
| ParryBreak | `parryBreakCharges`, `parryBreakTimer` | A punch that lands on a parrying player ends the parry and damages them instead of being reflected. One charge per punch, spent when the lunge ends (hit or miss, unless `parryBreakSpentOnMiss` is off). |
| ShieldPierce | `shieldPierceTimer` | Punches damage a shielded player and leave the shield's charges alone. |
| Shield | `shieldCharges`, `shieldTimer` | A hit that would damage the player uses a charge instead. That includes blasts and damage reflected by a parry. |
| Jetpack | `jetpackFuel` | With `JetpackConfig.requiresFuel` on (it is, on the player prefab) the jetpack only works with fuel, and thrusting burns it. The once-per-airtime `duration` still applies. With it off every player has the jetpack and fuel is ignored. |

Parry Break and Shield Pierce apply to the punch only, not to the slam's shockwave or the rocket.

Buffs are dropped on respawn because a respawn builds a fresh `MoveData`; `keepOnDeath` copies them over. The stamina upgrades are separate and always kept.

Shield, parry break and shield pierce are decided where hits are, in `NetworkedCharacter.PlayerHurtboxComponent_OnTakeHit` on the host. There is no effect or sound for any buff yet; the local player's active buffs are listed in the ability readout (`AbilityVisuals`, bottom left).

## Adding a pickup

A new buff kind: add it to `PickupBuffKind`, its state to `MoveData` (and the four places `MOVEMENT.md` lists under "Adding or changing state"), its grant and tick to `PickupBuffs`, and read it where it applies.

Any other effect: subclass `PickupEffectDefinition`. Change the player through `MoveData` or `NetworkedCharacter`, never `MovementConfig`. Anything that outlives the pickup has to live on the player, because the pickup is gone once claimed.

## Multiplayer prefab rules

A pickup prefab needs `PickupWorldItem`, a `NetworkObject`, and a model. It has to be listed in `Assets/DefaultPrefabObjects.asset`; FishNet's generator does that when the prefab is imported, and the builder forces it. FishNet shows a networked object only to connections that are in the object's scene. The director moves each pickup into its spawn location's scene, and when a map is played directly (Play pressed with the map open) `GameSession` puts each connection in the map scene; without that the host spawns pickups it cannot see. A client cannot tell pickups apart by their definition (only the host has it), so each pickup needs its own prefab for the look.

## Drop crates (prototype)

`Gameplay/Objectives/`: a first pass at the drop crate and the punchable objective with the parry rule (`docs/GAME_DIRECTION.md`, "On-stage objectives and power-ups"), to try the feel. Tuning is on `Assets/Prefabs/Objectives/DropCrate.prefab`, built by **GAUNTLET > Objectives > Build Drop Crate Prefab** from the model in `Assets/Art/Models/Objectives/` (a placeholder; the crate's size follows the model's proportions).

- `DropCrateDirector` (one per map) drops a crate every 10 to 16 s at a random spot in its box, onto the highest flat surface there, at most one at a time. Its context menu has **Drop Now** while playing. **GAUNTLET > Objectives > Add Drop Crate Zone To Open Scene** adds one fitted to the level. A playable map (`Assets/Scenes/Maps/`, except `LobbyHub` and `Tutorial`) or the blockout gym that has none gets the same fitted zone at load (`DropCrateDirector.OnSceneLoaded`), with the crate prefab taken from FishNet's spawnable prefabs; one placed in the scene replaces it.
- `DropCrate`: a red marker on the ground fills up for 2 s while the crate hangs 18 m above, then it falls (0.45 s). Anyone under it when it lands, and still under it 0.1 s later (`landingGraceSeconds`), is thrown outward (`NetworkedCharacter.WorldHitServer`: Knockback mode adds 18% and launches through `LaunchServer`; Health mode takes 2 health and launches as at 0%; a shield absorbs it, a parry does not).
- Landed, it takes 4 punches (one per lunge) and then drops a random pickup from its pool, claimed as usual. It vanishes unbroken after 45 s.
- Guarding: when a punch lands on the crate, any enemy of the attacker who is parrying within 2.5 m of it parries the punch as if it had hit them (`NetworkedCharacter.TryParryPunchForObjectiveServer`): the crate takes nothing and the attacker takes the reflect. Parry Break goes through and ends the guard's parry. Team-mates never block each other.
- All of it is host-only, like hits and pickups; nothing is in `MoveData`. The crate is not solid by default (`solidWhenLanded`), because replay assumes static world geometry.
- Timing is in server ticks: the host advances the phases on `TimeManager.OnTick` and syncs the tick each phase started on. Every peer draws the marker and the fall from its estimate of the server's tick (`TimeManager.Tick`), so the crate lands on everyone's screen when the host lands it, whatever their ping. The landing grace covers the rest: the host sees a remote player's movement a little late, and the grace lets a dodge they made on their own screen arrive before the hit is decided. Nobody who walks under the crate after it landed is thrown.
