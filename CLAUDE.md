# GAUNTLET

Multiplayer first-person melee arena / platform fighter in Unity 6 (6000.3.2f1), networked with FishNet (client-side prediction + server reconcile).

@README.md

@AGENTS.md

## Before changing code

- Each scripts area has an `AGENTS.md` with its layout, rules and gotchas. They load automatically through the `CLAUDE.md` next to them: `Assets/Scripts/Gameplay/`, `Multiplayer/`, `Shared/`, `UI/`.
- Read `MOVEMENT.md` before touching anything under `Assets/Scripts/Gameplay/Player/Movement/`, especially "Adding or changing state".
- `docs/GAME_DIRECTION.md` is where the game is heading (knockback, ring-outs, stocks, rounds, builds). It is a proposal: check the code before assuming something in it exists.

## Hard rules

- Everything a later tick reads lives in `MoveData`. A new field also needs the reconcile payload, serializer and trace state updated.
- `SimulationTick` must be deterministic: no `Time`, transforms, randomness, or runtime-mutable component fields. With `allowGameplaySideEffects` false, nothing outside `MoveData` may change.
- Presentation (renderer, VFX, sound, camera) reads `MoveData` and never writes it.
- Knockback launches are computed only on the host via `KnockbackMath` in `NetworkedCharacter.ApplyKnockbackHitServer`. Never predict them.
- Changing the network wire format means bumping `NetProtocol.Version` by hand.
- Tuned movement values live on `Assets/Prefabs/Player/Player.prefab`; session config lives on `Assets/Resources/NetworkManager.prefab`. Code defaults are only the Deadlock baseline.

## Working in this repo

- Unity serializes scenes, prefabs and `.meta` files as YAML. Edit them by hand only for small, well-understood changes; never delete or regenerate `.meta` files (GUIDs break references). Prefer asking the user to make bigger scene or prefab edits in the editor.
- Every new asset or script under `Assets/` needs its `.meta` file committed with it.
- New menus, overlays and dialogs are `UIScreen`s on `UIRoot` (UI Toolkit), built with the `Ui` builders and styled by the Arena UI kit plus `Assets/UI/Gauntlet/Gauntlet.uss`. No new uGUI canvases, OnGUI panels, or reads of Escape or the cursor outside `UIRoot`. Player keys are read through `KeyBindings`. See `Assets/Scripts/UI/AGENTS.md`.
- Play-mode tests: `Assets/Tests/ReplayHarness/` (command in README, "Running the tests"; the editor must be closed). Python tests: `Tools/NetcodeDiagnostics/test_trace_report.py`.
- Music under `Assets/Audio/Music/` is in Git LFS.
- Commit messages: short imperative sentence, no prefix (e.g. "Add hitstun to Knockback mode (K2)").
