# Arena UI (vendored)

The menu style kit the game's UI is built from: design tokens, component styles, placeholder art and sounds. It came as a standalone Unity package (v0.2.0, generated from the Arena UI design system); this is the part GAUNTLET uses, arranged for this project.

| Here | What |
|---|---|
| `Styles/ArenaTokens.uss` | Colours, spacing, cuts, icon sizes as USS variables. Blue accent on `:root`, red on `.au-team-red`. |
| `Styles/ArenaComponents.uss` | Every component, `au-` classes. |
| `Styles/ArenaIcons.uss` | One class per icon: `au-icon au-icon--ready`. |
| `Styles/ArenaFonts.uss` | Font rules, commented out until the fonts are added (`Fonts/README.txt`). |
| (art) | Lives in `Assets/Resources/UI/Art/` (`Frames/`, `Icons/`): 9-slice frames and 29 icons, white, tinted at runtime. The sheets load them with `resource("UI/Art/...")`. |
| `ASSETS.md` | What an artist and a sound designer should replace, with sizes and priorities. |

Elsewhere in the project:

- The kit's runtime controls (`ArenaChrome`, `ArenaSelector`, `ArenaSwitch`, `ArenaTabBar`): `Assets/Scripts/UI/Framework/Arena/`.
- Its UI sounds: `Assets/Resources/UI/Sounds/` (loaded by name by `UISounds`).
- The theme that loads these sheets: `Assets/Resources/UI/GauntletTheme.tss`.
- The game's own styles on top: `Assets/UI/Gauntlet/Gauntlet.uss`.
- How screens are built from it: `Assets/Scripts/UI/AGENTS.md`.

Not taken from the package: its sample screens (UXML), the demo script, `ArenaTheme` and `ArenaUISounds` (`UIRoot` and `UISounds` do their jobs), `ArenaKeyBind` (the settings screen captures keys and mouse buttons through `UIRoot.CaptureKey`), and the placeholder map thumbnails. Fonts, once added, can stay `url()`: only images were affected.

Changes to the kit's files: images are referenced with `resource()` from `Assets/Resources/UI/Art/` instead of `url()` (a `url()` is resolved when the sheet is imported, and on a fresh clone that left Unity's yellow warning placeholder in place of every image), and `ArenaChrome.Apply` does not register its menu-button callbacks twice. Keep further changes out of the kit's files where possible: override in `Gauntlet.uss`, extend controls with partial classes.

Replacing art: keep the file name, size and slicing (`ASSETS.md`). The editor import rule `Assets/Editor/UI/UITextureImportRules.cs` imports them without mipmaps or compression. In this project the placeholder files are in `Assets/Resources/UI/Art/` and `Assets/Resources/UI/Sounds/`.
