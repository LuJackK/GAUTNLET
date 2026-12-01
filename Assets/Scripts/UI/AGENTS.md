# UI Folder Orientation

This folder contains small Unity UI helpers for menus, player HUD readouts, world-space health labels, and EventSystem cleanup. Most scripts are MonoBehaviours wired through the Inspector; there is no central UI framework here.

## Key Scripts

- `MenuController.cs` drives the main menu host/join/tutorial buttons through `GameSession`: Host opens a lobby on the map chosen in `MapSelectScreen`, Join opens `ServerBrowserScreen` (or joins the menu's own address field directly when something is typed in it), Tutorial hosts a private match with no lobby. It hides its canvas while a session is on and shows it again when the client or server stops.
- `LobbyScreen.cs` is the waiting room, created at startup on its own canvas. It shows itself while this peer is connecting to a session, or is in one whose match has not begun, and hides once the match runs. Everyone sees the roster and rules and can rename themselves and switch team; the host also gets the rule buttons and Start match. It only reads and calls `Lobby`.
- `ServerBrowserScreen.cs` is the Join screen: LAN games from `LanBrowser`, plus a join-by-address field and the join password field (the same saved password as `MainMenuExtras`, whose panel it covers). Games needing a password are marked `[password]`; games of another build or protocol (`LanServerInfo.VersionProblem`) and full games cannot be clicked. Row text comes from the network and is drawn without rich text. It searches only while open and calls back with the chosen address.
- `MenuUi.cs` builds the pieces those two screens are made of (panels, rows, buttons, input fields) in the in-game menu's look.
- `MapSelectScreen.cs` lists the hostable maps (display name and scene name, set in the Inspector) and raises `MapSelected`.
- `InGameMenu.cs` is the Escape overlay. It is created at startup, persists across scenes and builds its own canvas in code. In a match it offers Resume, Main Menu and Quit; in `MenuScreen` only Resume and Quit. While it is open the cursor is free and `LocalInputCollector` and `PlayerAiming` ignore input (`InGameMenu.IsOpen`).
- `PlayerHealthBillboard.cs` creates and updates a world-space `TextMesh` label above non-owned players: their lobby name and health, in the colour they wear (the team colour in a team game). It subscribes to `NetworkedCharacter.HealthChanged`, hides the label for the owning player, and faces the active camera in `LateUpdate`. In Knockback mode it shows the name and the damage percentage instead, both in a heat colour from white to dark red (`DamageHeat`, full at `combat.fullHeatPercent`), with the colour the player wears on a small square in front. The number is always shown because colour alone does not read for everyone. While that player is in hitstun, STUNNED flashes on a line above, read from the `MoveData` this peer shows for them; it polls in `LateUpdate`, since hitstun raises no event.
- `DamageHeat.cs` is that colour ramp and the percentage's text format, shared by the billboard and the HUD.
- `SingleEventSystemGuard.cs` owns the one `EventSystem`: a persistent object created at startup with an `InputSystemUIInputModule`. After every scene load it switches off any EventSystem the scene brought. Scenes do not need one.
- `Speedometer.cs` defines `VelocityDisplay` and shows `SurfCharacter.moveData.velocity` in a TMP text field. The class/file name mismatch is intentional in the current codebase but can be surprising.
- `StaminaUI.cs` builds stamina bar instances from a prefab and fills them from `SurfCharacter.moveData.stamina`, `MaxStamina` and `StaminaRegenRate` (base plus pickup upgrades). It also shows melee and parry cooldowns. In Knockback mode it hides the health bar and shows the local player's exact damage percentage in its place, with STUNNED and a bar that empties under it while the player is in hitstun.
- `KnockbackTestPanel.cs` is the gym's launch readout (OnGUI, top right), on the KNOCKBACK station object: speed, percentage, hitstun, height, distance and airtime of each launch of the local player (`NetworkedCharacter.LaunchedLocally`), and the `[`, `]` and backslash keys to change the host player's percentage. A dev tool; see "Testing launches in the gym" in `MOVEMENT.md`.

## Dependencies And Flows

- Networking UI depends on FishNet (`InstanceFinder`, `NetworkManager`, scene management) and Tugboat for client address selection.
- HUD readouts depend on `Fragsurf.Movement.SurfCharacter`, especially `moveData` and `movementConfig`.
- Text UI uses TextMeshPro for menu/speed labels, while health billboards use Unity `TextMesh` in world space.
- UI clicks go through the persistent EventSystem. Do not rely on a scene's own: a map without one, or one that lost a race with the menu's during a scene change, is what once made the Escape menu unclickable.

## Gotchas

- Many references are public or serialized fields expected to be assigned in Unity. Null checks generally fail quietly, so broken Inspector wiring can look like "nothing happens."
- `MenuController` hides `menuCanvas` as soon as a host or join starts; the lobby screen covers the gap. If the client connection stops while the menu scene is still up (a failed join, a lobby left or closed), the canvas is shown again.
- Host and Tutorial refuse to start for a scene that is not in the build's scene list. That list comes from the active build profile (`Assets/Settings/Build Profiles/`), which stores scene paths: moving or renaming a scene means updating the profiles as well as the Build Settings list.
- `PlayerHealthBillboard.Initialize(...)` must be called by another gameplay script; this component does not discover its character on its own.
- `StaminaUI` assumes `barContainer` is assigned and that `barPrefab` has either a child named `Fill` with an `Image` or an `Image` on the root.
- Namespace usage is mixed: `PlayerHealthBillboard`, `SingleEventSystemGuard` and `InGameMenu` are in `GAUNTLET.UI`, while `MenuController`, `MapSelectScreen`, `VelocityDisplay`, and `StaminaUI` are global namespace classes.

## Where To Start

- Menu or connection button behavior: start with `MenuController.cs`.
- Buttons that cannot be clicked, or duplicate EventSystem warnings: start with `SingleEventSystemGuard.cs`.
- Escape overlay, cursor lock, quitting: `InGameMenu.cs`.
- Speed or stamina HUD changes: start with `Speedometer.cs` and `StaminaUI.cs`, then inspect the assigned prefabs/scene objects in Unity.
- Overhead health label changes: start with `PlayerHealthBillboard.cs` and find the gameplay code that calls `Initialize`.
