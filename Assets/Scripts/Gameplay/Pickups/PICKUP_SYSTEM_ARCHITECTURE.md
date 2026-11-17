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
