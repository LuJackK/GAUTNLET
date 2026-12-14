# Style direction

Status: reference, December 2026. A target to check art, maps and feel against, not a description of what is built.

**In one line: Unreal Tournament 99's arenas and atmosphere, the Quake series' pickups, and Queen's Domain's texture treatment, at less detail than any of them.**

The references do different jobs:

- **Unreal Tournament 99** gives the atmosphere, the map vocabulary, the lighting and the speed. Everything about mood comes from here.
- **Quake** (the series; the screenshots are from Quake, 1996) gives the pickup language: chunky, glowing, spinning items whose shape and colour say what they are from across the map.
- **Queen's Domain** gives only the texture resolution and surface style: low-resolution, crunchy, slightly dithered textures that make low detail look deliberate. Not its atmosphere (the green haze, the dense fantasy mood) and not its detail level. It is denser and prettier than we can afford: take its texture treatment and put it on UT99-level geometry.

## Pillars

1. **Readability beats detail.** A player must spot an opponent, an edge and a pickup in a fraction of a second while moving fast. Anything that hurts that goes.
2. **Big shapes, few materials.** UT99-level geometry: blocky, bevelled, no greebles. One texture set per surface type.
3. **Cool world, hot action.** The environment sits in blues, greys and stone tones; warm and saturated colour is saved for players, hits, hazards and pickups.
4. **Low-res on purpose.** Small textures, visible texels, a light dither. It should look like a choice, not a placeholder.
5. **Fast, loud, arcade.** UT99's pace: instant movement, punchy sound, generous hit feedback.

## Atmosphere and lighting (Unreal Tournament)

| | |
|---|---|
| ![UT gothic hall](style/refs/ut-gothic-hall.jpg) | ![UT moonlit courtyard](style/refs/ut-moonlit-courtyard.jpg) |
| Gothic hall: dark stone, warm torches, one saturated light source owning the room. | Open arena under a moonlit sky: cool fill, blue team banners as the only strong colour. |
| ![UT moonlit arena](style/refs/ut-moonlit-arena.jpg) | ![UT cave battleship](style/refs/ut-cave-battleship.jpg) |
| Concrete walls, lamp posts and a big sky: an outdoor arena built from almost nothing. | A huge landmark in a dark cave, lit by a few small lights. Darkness hides what we don't model. |

- Baked lighting with a few strong coloured point lights. No realtime GI or screen-space reflections.
- Dense distance fog in the sky colour. It hides the far geometry we will not model and gives depth for free.
- Skyboxes do the heavy lifting: moon, planet, station silhouettes. `PF_UT99SpaceAtmosphere` and `docs/environment/UT99_Space_Atmosphere_Ideas.md` are already this direction; keep extending them.
- Blue versus orange is the default contrast (cool sky, warm lava or torches).

## Map design

| | |
|---|---|
| ![UT towers over a planet](style/refs/ut-towers-over-planet.webp) | ![UT space station](style/refs/ut-space-station.jpg) |
| Two towers joined by walkways, floating over a planet: the ring-out stage in one picture. Simple stepped shapes, a few red lights, the skybox does the rest. | A station over a red planet: the "arena in space" fantasy. Skybox, not geometry. |
| ![QD platform over the void](style/refs/qd-platform-over-void.jpg) | |
| Only for the read, not the mood: a flat stage whose edge is obvious, with the drop as the threat. | |

- **Stages float.** The blast zone is the void around the stage. Make edges read: a trim band, a light strip or a colour change at every ledge a player can be knocked off.
- **One theme per map, from a short list:** gothic castle, industrial hangar, space station, ancient ruin. Each theme is one kit of floor, wall, trim and accent.
- **Landmarks over clutter.** One big recognisable shape per area (a tower, a statue, a cannon) so players know where they are after a launch.
- **Verticality and open sightlines**, in UT99's spirit: platforms, ramps, bounce pads, few closed corridors.
- **Team sides tint the light**: blue rim light on one side, red or amber on the other, low intensity, high contrast.

## Textures and materials (Queen's Domain)

| | |
|---|---|
| ![QD teal archway](style/refs/qd-teal-archway.jpg) | ![QD cave pillars](style/refs/qd-cave-pillars.jpg) |
| Low-res stone with a dithered, almost hand-painted grain. Detail is in the texture, not the mesh. | Big, simple pillar and floor shapes carried entirely by crunchy texture. The closest to our level of detail. |

Look at the surfaces in these, not the colour grade or the fog.

- **Size**: 256 to 512 px per tiling texture, around 128 px per metre. No 4K. The Poly Haven sets now in `Assets/Art/MapTextures/` are 4K PBR; downscale them to 512 and keep only the colour and normal map.
- **Simple shading**: albedo plus normal, flat roughness per material. No displacement or parallax.
- **Trim sheets** for edges, frames and ledges. Most of a map should be built from a floor tile, a wall tile and one trim sheet.
- **Emissive strips** (cyan, magenta, team colours) as the accent; they also mark edges and routes.
- Point filtering is worth a test for the crunchy look; keep bilinear if it shimmers at speed.

## Characters, effects and post

| | |
|---|---|
| ![UT team glow](style/refs/ut-team-glow.jpg) | ![QD purple VFX](style/refs/qd-purple-vfx.jpg) |
| A glowing team-coloured shell around a player: readable at any distance. | Saturated effects against a muted world. |
| ![QD red burst](style/refs/qd-red-burst.jpg) | |
| A full-screen burst of colour and speed lines: the scale a big hit or launch can reach. | |

- Players are the most saturated thing on screen. Team colour covers large areas of the model, not trim.
- Hits, parries and launches use bright additive sprites and short screen effects; they may break the palette, the world may not.
- Post: a light colour-quantise and dither pass for the Queen's Domain surface look, without its colour grade. Mild vignette, little or no bloom. Test it at full speed: if it smears opponents, turn it down.
- UI stays clean and modern (Arena UI kit), not imitation 1999.

## Pickups (Quake)

| | |
|---|---|
| ![Quake armour and health](style/refs/qk-armor-health.png) | ![Quake weapon pickups](style/refs/qk-weapon-pickups.png) |
| Armour in two tiers (yellow, red) and health as a glass sphere with a cross: one shape per kind, colour for the tier. | Weapons as chunky objects with a bright accent colour, readable at thumbnail size. |

A pickup is a reason to go somewhere, so it has to be seen and recognised from across the stage, mid-air, while being launched.

- **Shape says the kind, colour says the tier.** Each kind of pickup has one silhouette that no other pickup shares. Tiers of the same kind (a small and a big shield) share the shape and change colour or size, as Quake's green, yellow and red armour do.
- **Self-lit.** Pickups are unlit or strongly emissive, with a soft glow, so a dark corner never hides one. They are the brightest objects in the level after players and hit effects.
- **Float, spin, bob.** `PickupWorldItem` already does this; keep it for every pickup.
- **Big and simple.** Roughly fist to head size, a few hundred to about a thousand triangles, one 128 to 256 px texture. The same crunchy texture treatment as the world, more saturated.
- **A pad underneath.** Each spawn point has a visible pad that shows the pickup's colour while empty and fills a ring as the respawn timer runs (the spawn pads in `GAME_DIRECTION.md`). A pickup's sound plays on pick-up and on respawn.
- **Stay clear of team colours.** Team red and blue must never be the only thing telling two pickups apart, so shape always comes first.

Proposed families for the pickups we have now (`Assets/Prefabs/Pickups/`), to replace the coloured capsules:

| Family | Pickups | Shape idea | Colour |
|---|---|---|---|
| Health | Health | Glass sphere with a cross inside | Green |
| Defence | Shield | Chest-plate shell, tiers like Quake's armour | Gold |
| Offence | Fast Melee, Shield Pierce, Parry Break, Parry Boost | A gauntlet or fist, with a different mark per effect | Purple, magenta |
| Movement | Jetpack, Max Stamina, Stamina Regen | A canister or thruster | Cyan, white |

The models now in `Assets/Art/Pickups/` (Postal Redux, Job Simulator) are taken from other games: fine as placeholders, but every one has to be replaced before anything ships.

## Budget rules

Do:
- Reuse one kit per theme across every map of that theme.
- Let fog, skybox and lighting carry the mood.
- Block out with `BlockoutKit` first, dress only what the camera sees during play.

Don't:
- Model or texture anything past the fog line.
- Add a material for one object.
- Chase realism (PBR detail, realtime GI, photogrammetry), or Queen's Domain's density of props and foliage.

## Reference images

All in `docs/style/refs/`, from the games' Steam store pages and screenshots shared in the team.

| File | Game | Take from it |
|---|---|---|
| `ut-gothic-hall.jpg` | Unreal Tournament (1999) | Gothic interior, torch-lit warm against stone, coloured weapon light |
| `ut-moonlit-courtyard.jpg` | Unreal Tournament (1999) | Open arena, cool skybox, blue team banners |
| `ut-moonlit-arena.jpg` | Unreal Tournament (1999) | Outdoor arena from plain walls, lamps and sky |
| `ut-cave-battleship.jpg` | Unreal Tournament (1999) | Landmark in the dark, few lights |
| `ut-towers-over-planet.webp` | Unreal Tournament (1999) | Floating stage over a planet, simple stepped architecture |
| `ut-space-station.jpg` | Unreal Tournament (1999) | Space-arena skybox silhouette |
| `ut-team-glow.jpg` | Unreal Tournament (1999) | Team-coloured shell, player readability |
| `qd-platform-over-void.jpg` | Queen's Domain (2026) | Stage edge read only |
| `qd-teal-archway.jpg` | Queen's Domain (2026) | Dithered low-res stone texture |
| `qd-cave-pillars.jpg` | Queen's Domain (2026) | Texture resolution on big simple shapes |
| `qd-purple-vfx.jpg` | Queen's Domain (2026) | Saturated effects against a muted world |
| `qd-red-burst.jpg` | Queen's Domain (2026) | Full-screen hit effect scale |
| `qk-armor-health.png` | Quake (1996) | Pickup shape per kind, colour per tier, health sphere |
| `qk-weapon-pickups.png` | Quake (1996) | Chunky item silhouettes with one accent colour |
