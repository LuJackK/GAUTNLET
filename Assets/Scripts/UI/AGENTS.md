# UI

Menus, overlays and HUD. Menus and overlays are **UI Toolkit**, styled by the **Arena UI** kit (`Assets/UI/ArenaUI/`), built in code by small screen classes on one persistent panel. The older uGUI HUD readouts (stamina, speed, health labels) are still uGUI and live in `Hud/`.

## Layout

| Folder | What |
|---|---|
| `Framework/` | `UIRoot` (the panel, layers, screen stack, Escape, cursor, key capture), `UIScreen` (base class), `Ui` (builders for the kit's components), `UIDialog` (confirm dialogs), `UISounds`, `SingleEventSystemGuard`. `Framework/Arena/`: the kit's runtime controls (`ArenaChrome`, `ArenaSelector`, `ArenaSwitch`, `ArenaTabBar`), vendored; GAUNTLET additions go in separate partial files (`ArenaSelector.Gauntlet.cs`). |
| `Screens/` | `MainMenuScreen`, `MapSelectScreen`, `ServerBrowserScreen`, `LobbyScreen`, `PauseMenu`, `MatchHud`. |
| `Settings/` | `GameSettings` (mouse, field of view, audio, video; PlayerPrefs), `KeyBindings` (rebindable keys; PlayerPrefs), `SettingsScreen`. |
| `Menu/` | Scene glue for `MenuScreen`: `MenuController` (opens the main menu, runs Host / Join / Test server / Tutorial through `GameSession`) and `MapCatalog` (the hostable maps and their preview images, set in the Inspector). |
| `Hud/` | uGUI readouts on the player: `StaminaUI`, `Speedometer` (`VelocityDisplay`), `PlayerHealthBillboard`, `DamageHeat`, `KnockbackTestPanel` (gym dev tool, OnGUI). |

Assets: `Assets/UI/ArenaUI/` (kit styles, placeholder art, `ASSETS.md` for artists), `Assets/UI/Gauntlet/Gauntlet.uss` (the game's own layer, `g-` classes), `Assets/Resources/UI/GauntletTheme.tss` (the theme: Unity's defaults, the kit, then Gauntlet.uss), `Assets/Resources/UI/Art/` (the kit's frames and icons) and `Assets/Resources/UI/Sounds/` (UI sounds), both loaded by name. `Assets/Editor/UI/UITextureImportRules.cs` imports the UI textures without mipmaps or compression. The menu background (`.g-backdrop`) is `UI/Art/Backgrounds/menu-backdrop.png`, a render of `Assets/Scenes/Dev/posterImage.unity` from its camera: after changing that scene, run **GAUNTLET > UI > Capture Menu Backdrop From Poster Scene** (`MenuBackdropCapture`).

Images in USS use `resource("UI/Art/Icons/play")` (a path under a `Resources` folder, no extension), never `url()`: a `url()` is resolved when the sheet is imported, and on a fresh clone that can leave Unity's yellow warning placeholder in place of the image.

## How it works

- `UIRoot` is created at startup (not in batch mode) and survives every scene load. It builds its `UIDocument` and `PanelSettings` in code (reference 1280 x 720, match 0.5, sorting order 100, over every uGUI canvas). No scene needs a UI object, a canvas or an EventSystem.
- A screen is a plain C# class deriving from `UIScreen`, one instance per type: `UIRoot.Get<T>()` builds it on first use and keeps it. `Open()` / `Close()`. Three layers: `Hud` (never takes clicks or input), `Screen`, `Modal`. The last opened is drawn on top within its layer.
- Every frame `UIRoot` calls `Poll()` on every screen (for screens that decide themselves when to show: `LobbyScreen`, `MatchHud`) and `Tick()` on the open ones.
- **Escape** is read only by `UIRoot`: in a text field it leaves the field; otherwise the top open modal or screen gets `OnBack()` (default: close; return false to keep it); with nothing to close outside the main menu it opens `PauseMenu`.
- **Shortcuts** go through `UIRoot.KeyDown(key)`, which is false while a text field has focus or a key is being bound. Do not call `Input.GetKeyDown` for UI shortcuts.
- **Cursor**: `UIRoot` frees it while the menu scene is active or any open screen has `FreesCursor`, and locks it when the last one closes or the window regains focus. Nothing else in the UI touches the cursor.
- **Gameplay input**: `UIRoot.BlocksGameplay` is true while any open screen has `BlocksGameplay`. `LocalInputCollector` and `PlayerAiming` read it.
- **Settings** apply and save at once. Gameplay code reads `GameSettings` (sensitivity, invert and field of view are local presentation and look input; they never reach `MoveData`) and `KeyBindings.Held` / `MoveAxis` (the only place player keys are read). Volumes: master is `AudioListener.volume`; music is applied by `SceneMusicPlayer`; effects by `SoundEffectsManager` and `PlayerSoundController`; interface by `UISounds`.

## Adding a screen

```csharp
public sealed class ScoreboardScreen : UIScreen
{
    private Label title;

    protected override void Build(VisualElement root)
    {
        root.Add(Ui.Dim());                                       // or Ui.Backdrop() in the menu
        VisualElement center = Ui.Panel(out VisualElement frame);  // the kit's cut-corner panel
        title = Ui.Text("SCOREBOARD", "au-heading");
        frame.Add(title);
        frame.Add(Ui.Button("Close", Close, ButtonStyle.Ghost, back: true));
        root.Add(center);
    }

    public override void Tick() { /* refresh while open */ }
}

UIRoot.Get<ScoreboardScreen>().Open();
```

Rules:

1. Build with `Ui.*` and the kit's `au-*` classes. Need a new look? Add a `g-` rule to `Gauntlet.uss` using the kit's tokens (`var(--accent)`, `var(--bg-200)` ...). No colours, sizes or fonts in C#, except data-driven ones (a player's colour).
2. Text from players or the network goes through `Ui.PlainText` (no rich text).
3. After adding elements outside `Build` (a rebuilt list), call `Ui.Chrome(container)` so they get their frames and focus.
4. A screen that only reads `Lobby`/`GameSession` and calls their request methods. Session changes go through `Lobby` requests, never `Server*` methods.
5. Override `BlocksGameplay` / `FreesCursor` only for something drawn over gameplay that must not stop it (default: screens block, HUD does not).
6. A confirm before anything destructive or that leaves a session: `UIDialog.Confirm(...)`.
7. One visible control per action, and let icons, keycaps and position carry meaning instead of words. A full screen gets the header's back arrow and nothing else for "back" (Escape works without saying so); an overlay gets one corner ✕. No hint bar repeating what a visible control already says, no "Done" next to a back arrow. Use `Ui.HintBar` only for a key with no visible control.
8. Art and sounds are placeholders: replace a file with one of the same name (`Assets/UI/ArenaUI/ASSETS.md`).

## Gotchas

- Scenes hold no canvas or EventSystem: the menu is all `UIRoot`, and `SingleEventSystemGuard` switches off any EventSystem a scene brings along.
- `MapCatalog` was `MapSelectScreen` (same GUID); the map list in `MenuScreen` is on it. To make a map hostable, add it there and to the build's scene list.
- The kit's sizes are for 1280 x 720; anything sized in `Gauntlet.uss` should be too.
- `ArenaChrome.Apply` adds `.au-edge` children and focus callbacks; it is safe to call again.
- Fonts: the kit's fonts are not in the project yet (`Assets/UI/ArenaUI/Fonts/README.txt`); Unity's default font is used until they are.
- `KeyBindings` reserves Escape and Tab for the menus. Old key choices from the Input Manager axes (`Horizontal`, `Jump`, ...) are no longer read for the player.
- `PlayerHealthBillboard.Initialize(...)` must be called by gameplay code. `StaminaUI` creates itself at startup and expects `barPrefab` with a `Fill` child or an `Image` on the root.

## Where to start

- A menu does nothing, or cannot be clicked: `UIRoot` (is the screen open? which is on top?), then `SingleEventSystemGuard`.
- Escape, Tab, cursor lock: `UIRoot.HandleEscape`, `LobbyScreen.Poll`, `UIRoot.LateUpdate`.
- Look and feel: `Gauntlet.uss`, then the kit's `ArenaComponents.uss` and `ArenaTokens.uss`.
- Host / Join behaviour: `Menu/MenuController.cs`.
