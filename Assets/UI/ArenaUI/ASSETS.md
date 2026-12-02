# Artist asset list

Everything in Arena UI that is currently a placeholder and should be replaced by made-for-this-game art and audio. The placeholders work (the Unity package ships with all of them), so the game is playable while the real assets are made. Replace them file for file: same name, same size, same slicing.

**Priority:** P1 = needed before anyone outside the team sees the menus. P2 = before release. P3 = polish.

## Direction for every artist

- Start from the game's world, not from other games' menus. Decide who "made" this interface in the fiction (tournament broadcaster, arena corporation, military system) and let that decide materials, wear and lettering.
- One signature shape: the cut corner (top-left and bottom-right). Use it in frames, icons and motion, and nothing else decorative.
- No gradients-for-decoration, glows on everything, glass blur or generic sci-fi greebles. Texture and grit are welcome if they come from the world.
- Everything is tinted at runtime, so deliver frames and icons **white on transparent** unless noted. Team colour, gold and the signal colours come from the tokens.

## 1. Button and control backgrounds (9-slice sprites)

PNG, white on transparent, at the sizes below (1×). The slice border equals the cut size, so corners never stretch. For 4K UI, also deliver 2× versions and set `-unity-slice-scale` in the USS. Placeholder files: `Art/Placeholder/Frames/` in the Unity package.

| Sprite | Used by | Size | Slice | States to draw | Priority |
| --- | --- | --- | --- | --- | --- |
| `frame-fill-md` | Button fill (tinted per state) | 48 × 48 | 12 | one (tinted) | P1 |
| `frame-edge-md` | Button outline and focus ring | 48 × 48 | 12 | 1px (`frame-edge-md`) and 2px (`frame-edge-md-thick`) | P1 |
| `frame-fill-sm` / `frame-edge-sm` | Inputs, switch, selector, dropdown, key slots, icon buttons, tabs, emblems | 24 × 24 | 6 | same as above | P1 |
| `frame-fill-lg` / `frame-edge-lg` | Dialog, map thumbnail outline | 80 × 80 | 20 | same as above | P1 |
| `press-flash` | Brief overlay on confirm | 48 × 48 | 12 | one, additive | P3 |
| `slider-track`, `slider-fill`, `slider-thumb` | Slider | 32 × 6, 32 × 6, 10 × 24 | 2 / 2 / none | idle, hover, focus thumb | P2 |
| `menu-scene-vignette` | Darkens the left and bottom of menu scenes | 1920 × 1080 | none | one, black with alpha | P2 |
| `gradient-h` | Soft fade behind the selected menu item and your own roster row | 256 × 4 | none | one | P3 |

Optional P3: a subtle material texture (scratched paint, stencil grit) baked into the fill frames at low contrast, so filled buttons don't read as flat vector boxes.

## 2. Icons

Master files as SVG on a 24px grid, 2px stroke; export PNG at 64 × 64 (and 128 × 128 for 4K UI), white on transparent. Same names as the placeholders in the Icons asset group here and in `Art/Placeholder/Icons/` in the Unity package.

| Group | Icons | Notes | Priority |
| --- | --- | --- | --- |
| Status | `ready`, `not-ready`, `host`, `crown` (lobby owner), `ping-good`, `ping-mid`, `ping-bad`, `lock`, `warning` | Ready vs not-ready and the three ping levels must differ in **shape**, not only colour. Draw "ready" and "host" from game objects (racked round, your trophy). | P1 |
| Modes | `mode-dm`, `mode-tdm`, `mode-ctf` (+ one per extra mode) | Should match the mode's in-match HUD icon. | P1 |
| Settings | `gameplay`, `controls`, `video`, `audio`, `network` | Shown alone on unselected tabs, so they must be distinct at 20px. | P1 |
| Actions | `play`, `servers`, `loadout`, `settings`, `quit`, `back`, `close`, `reset`, `chat`, `vote`, `leave`, `mute`, `player` | `player` doubles as the empty-slot emblem. | P1 |
| Input glyphs | Keyboard keycaps, mouse buttons, Xbox / PlayStation / Switch buttons | For the footer hint bar; swap set by last-used device. Licensed platform glyph packs exist. | P2 |
| Player emblems | 16–32 starter emblems, 128 × 128, full colour | Replace the initials in roster rows. | P2 |
| Rank / level badges | One per rank tier, 64 × 64, full colour | Not in the placeholder set yet. | P3 |

## 3. Images

| Asset | Size | Notes | Priority |
| --- | --- | --- | --- |
| Map thumbnails | 800 × 450 per map, JPG | In-engine captures with a consistent camera height and grade; darken the bottom 25% for the name. | P1 |
| Main menu scene | Real-time 3D scene | Character with weapon, slow camera drift. The UI sits on its left third. | P1 |
| Lobby scene | Real-time 3D or still | Can reuse the map preview with blur. | P2 |
| Game logo / wordmark | Vector + 2048px PNG | Replaces the typeset title on the main menu. | P1 |

## 4. Animations

All motion is snappy: nothing in the menu runs longer than `dur-screen` (240ms). Simple transitions are already in the USS; these need hand-tuned curves or sprite/shader work.

| Animation | Trigger | Duration | Notes | Priority |
| --- | --- | --- | --- | --- |
| Button hover | Pointer enter / focus | `dur-fast` 80ms | Fill fades in; menu item slides 6px right; chevron slides in. | P1 (in USS) |
| Button press | Confirm | 80ms down, 120ms back | 1px drop, `press-flash` overlay. | P2 |
| Focus ring | Focus moves | `dur-base` 160ms | Ring grows from the cut corner. Shader or sprite sequence. | P2 |
| Tab change | Q / E | 160ms | Underline slides between tabs; label expands. | P1 (in USS) |
| Screen change | Enter / back | 240ms | Wipe along the cut-corner diagonal; content staggers in 30ms per row. | P2 |
| Ready | Player readies | 300ms (exception) | Ready icon "racks" (the game-object animation), row brightens. | P2 |
| Countdown | Last 10 s | per second | Number punches 110% → 100%, ticks with sound. | P2 |
| Map vote | Vote cast | 160ms | Vote bar fills; ring snaps on. | P3 |
| Key bind listening | Waiting for key | 900ms loop | Pulse (placeholder: opacity). | P3 |
| Announcer callout | Lobby events | 600ms in, hold, 200ms out | Big `display-xl` text slam, gold. | P3 |

## 5. Sounds

WAV, 48 kHz, 16-bit, mono for UI, peak around -6 dBFS, trimmed to the transient (no silence at the start). Placeholder files: `Audio/Placeholder/` (simple synthesized clicks).

| Sound | Trigger | Length | Character | Priority |
| --- | --- | --- | --- | --- |
| `ui-hover` | Focus or hover moves | < 60ms | Short dry tick. 3–4 variations to avoid repetition. | P1 |
| `ui-confirm` | Button / item confirmed | < 200ms | Heavy mechanical clack (weapon-action flavour). | P1 |
| `ui-back` | Back / cancel | < 150ms | Lighter, lower version of confirm. | P1 |
| `ui-deny` | Disabled or locked item | < 200ms | Low muted buzz. | P1 |
| `ui-tab` | Tab change | < 100ms | Ratchet click. | P2 |
| `ui-slider-tick` | Slider step | < 40ms | Very small tick; pitch rises with value. | P2 |
| `ui-toggle-on` / `-off` | Toggle | < 120ms | Switch on/off pair. | P2 |
| `ui-ready` | Player readies | < 400ms | Weapon rack / chamber. | P1 |
| `ui-countdown` | Last 10 seconds | < 150ms | Tick, with a heavier final beep. | P2 |
| `ui-match-found` | Match found | ~1 s | Stinger. | P1 |
| `ui-dialog-open` | Dialog opens | < 200ms | Soft whoosh + thunk. | P3 |
| `ui-chat` | Chat message received | < 100ms | Quiet blip, team and all variants. | P3 |
| Announcer lines | Lobby events | — | "Ready", "Match starting", "Blue team wins"… voice talent. | P2 |
| Menu music | Main menu / lobby | loop | Must loop cleanly; lobby variant builds as the countdown runs. | P2 |

## 6. Fonts

Saira Condensed, Exo 2 and Share Tech Mono are free under the SIL Open Font License (Google Fonts). Download the TTFs into the Unity package's `Fonts/` folder and enable `ArenaFonts.uss`. P3: a custom-modified display face (cut terminals that echo the corner shape) gives the strongest identity of anything on this list.
