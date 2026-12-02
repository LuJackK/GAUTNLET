using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

namespace Fragsurf.Movement {

    [System.Serializable]
    public class PlayerMaterialSet {
        public string label;
        public Material helmet;
        public Material body;
        public Material gauntlet;
        [FormerlySerializedAs("rocket")]
        public Material rocketBody;
        public Material rocketSlot0;
        public Material rocketSlot1;
        public Material rocketSlot2;
        public Material rocketSlot3;

        public bool HasAnyMaterial =>
            helmet != null || body != null || gauntlet != null || rocketBody != null ||
            rocketSlot0 != null || rocketSlot1 != null || rocketSlot2 != null || rocketSlot3 != null;
    }

    /// <summary>One colour a player can wear.</summary>
    [System.Serializable]
    public class PlayerPaletteColor {
        public string label;
        public Color color = Color.white;
        [Tooltip("Optional authored materials for this colour. Left empty, the template set is recoloured to Color.")]
        public PlayerMaterialSet materials = new PlayerMaterialSet();
    }

    /// <summary>
    /// An ordered list of player colours. In a free-for-all a player wears the colour of their
    /// lobby slot; in a team match, the colour of their team, so the first colours are the team
    /// colours. With more players than colours, colours repeat.
    /// </summary>
    [System.Serializable]
    public class PlayerPalette {
        public string name;
        public PlayerPaletteColor[] colors;
    }

    /// <summary>
    /// The player colour palettes and the materials that go with each colour. Lives on the
    /// NetworkManager prefab. Every session uses <see cref="DefaultPalette"/>; which colour of
    /// it a player wears comes from the lobby (NetworkedCharacter.SetAppearanceServer).
    ///
    /// Palettes can be authored on the prefab. With none authored, the built-in ones are used:
    /// their first two colours of "Classic" are the authored blue and red material sets, and
    /// every other colour is made by recolouring the template set (PlayerColorizer).
    /// </summary>
    public class PlayerMaterialManager : MonoBehaviour {

        public static PlayerMaterialManager Instance { get; private set; }

        [Tooltip("Authored material sets. The built-in Classic palette uses the first two as its blue and red.")]
        [SerializeField] private PlayerMaterialSet[] playerMaterialSets;
        [Tooltip("Colour palettes a session can choose from. Empty: the built-in palettes.")]
        [SerializeField] private PlayerPalette[] palettes;
        [Tooltip("Which authored set is recoloured to make a colour that has no materials of its own. Its helmet, gauntlet and rocket are painted in one colour; its body is used as it is.")]
        [SerializeField] private int recolorTemplateSet = 1;
        [SerializeField] private bool dontDestroyOnLoad = true;

        private readonly Dictionary<int, PlayerMaterialSet> _generatedSets = new Dictionary<int, PlayerMaterialSet>();
        private PlayerPalette[] _resolvedPalettes;

        private void Awake() {
            if (Instance != null && Instance != this) {
                Destroy(gameObject);
                return;
            }

            Instance = this;

            if (dontDestroyOnLoad)
                DontDestroyOnLoad(gameObject);
        }

        private void OnDestroy() {
            if (Instance != this)
                return;
            Instance = null;
            PlayerColorizer.Clear();
        }

        ///// Palettes /////

        /// <summary>The palettes in use: the ones on the manager, or the built-in ones.</summary>
        public static PlayerPalette[] Palettes => Instance != null ? Instance.ResolvePalettes() : BuiltInPalettes(null);

        public static int PaletteCount => Palettes.Length;

        /// <summary>The palette every session uses. There is no rule to choose another.</summary>
        public const int DefaultPalette = 0;

        public static string PaletteName(int palette) {
            PlayerPalette resolved = Palette(palette);
            return resolved != null && !string.IsNullOrEmpty(resolved.name) ? resolved.name : $"Palette {palette + 1}";
        }

        /// <summary>The colour at an index of a palette. Both wrap, so any index is valid.</summary>
        public static bool TryGetColor(int palette, int colorIndex, out Color color) {
            PlayerPaletteColor entry = PaletteColor(palette, colorIndex);
            color = entry != null ? entry.color : Color.white;
            return entry != null;
        }

        public static string ColorLabel(int palette, int colorIndex) {
            PlayerPaletteColor entry = PaletteColor(palette, colorIndex);
            return entry != null ? entry.label : string.Empty;
        }

        /// <summary>The materials for a colour: the authored ones, or the template recoloured.</summary>
        public bool TryGetMaterialSet(int palette, int colorIndex, out PlayerMaterialSet materialSet) {
            materialSet = null;
            PlayerPalette[] all = ResolvePalettes();
            if (all.Length == 0 || colorIndex < 0)
                return false;

            int paletteIndex = Wrap(palette, all.Length);
            PlayerPalette resolved = all[paletteIndex];
            if (resolved == null || resolved.colors == null || resolved.colors.Length == 0)
                return false;

            int index = Wrap(colorIndex, resolved.colors.Length);
            PlayerPaletteColor entry = resolved.colors[index];
            if (entry == null)
                return false;

            if (entry.materials != null && entry.materials.HasAnyMaterial) {
                materialSet = entry.materials;
                return true;
            }

            int key = paletteIndex * 1024 + index;
            if (_generatedSets.TryGetValue(key, out materialSet))
                return materialSet != null;

            materialSet = GenerateSet(entry);
            _generatedSets[key] = materialSet;
            return materialSet != null;
        }

        private PlayerMaterialSet GenerateSet(PlayerPaletteColor entry) {
            if (playerMaterialSets == null || playerMaterialSets.Length == 0)
                return null;

            PlayerMaterialSet template = playerMaterialSets[Mathf.Clamp(recolorTemplateSet, 0, playerMaterialSets.Length - 1)];
            if (template == null)
                return null;

            return new PlayerMaterialSet {
                label = entry.label,
                body = template.body,
                helmet = PlayerColorizer.Recolor(template.helmet, entry.color),
                gauntlet = PlayerColorizer.Recolor(template.gauntlet, entry.color),
                rocketBody = PlayerColorizer.Recolor(template.rocketBody, entry.color),
                rocketSlot0 = PlayerColorizer.Recolor(template.rocketSlot0, entry.color),
                rocketSlot1 = PlayerColorizer.Recolor(template.rocketSlot1, entry.color),
                rocketSlot2 = PlayerColorizer.Recolor(template.rocketSlot2, entry.color),
                rocketSlot3 = PlayerColorizer.Recolor(template.rocketSlot3, entry.color),
            };
        }

        private PlayerPalette[] ResolvePalettes() {
            if (_resolvedPalettes == null) {
                bool authored = palettes != null && palettes.Length > 0;
                _resolvedPalettes = authored ? palettes : BuiltInPalettes(playerMaterialSets);
            }
            return _resolvedPalettes;
        }

        private static PlayerPalette Palette(int palette) {
            PlayerPalette[] all = Palettes;
            return all.Length > 0 ? all[Wrap(palette, all.Length)] : null;
        }

        private static PlayerPaletteColor PaletteColor(int palette, int colorIndex) {
            PlayerPalette resolved = Palette(palette);
            if (resolved == null || resolved.colors == null || resolved.colors.Length == 0 || colorIndex < 0)
                return null;
            return resolved.colors[Wrap(colorIndex, resolved.colors.Length)];
        }

        private static int Wrap(int index, int count) {
            return ((index % count) + count) % count;
        }

        ///// Built-in palettes /////

        private static PlayerPalette[] _builtInWithoutSets;

        private static PlayerPalette[] BuiltInPalettes(PlayerMaterialSet[] authoredSets) {
            if (authoredSets == null && _builtInWithoutSets != null)
                return _builtInWithoutSets;

            PlayerPalette classic = MakePalette("Classic",
                ("Blue", "2F6BFF"), ("Red", "E8262E"), ("Green", "2FBF4A"), ("Yellow", "F2D21B"),
                ("Purple", "8E44D9"), ("Orange", "F58A1F"), ("Cyan", "1FC8D9"), ("Pink", "F06AB4"));
            // The art that exists: the first two authored sets are the blue and the red player.
            for (int i = 0; authoredSets != null && i < authoredSets.Length && i < 2; i++) {
                if (authoredSets[i] != null && authoredSets[i].HasAnyMaterial)
                    classic.colors[i].materials = authoredSets[i];
            }

            PlayerPalette[] result = {
                classic,
                // Okabe and Ito's set: told apart with any of the common colour vision deficiencies.
                MakePalette("Colour-blind safe",
                    ("Blue", "0072B2"), ("Orange", "E69F00"), ("Green", "009E73"), ("Yellow", "F0E442"),
                    ("Sky", "56B4E9"), ("Vermilion", "D55E00"), ("Mauve", "CC79A7"), ("White", "F2F2F2")),
                MakePalette("Neon",
                    ("Magenta", "FF2E88"), ("Lime", "B6FF00"), ("Cyan", "00F0FF"), ("Violet", "9D4DFF"),
                    ("Orange", "FF7A00"), ("Yellow", "FFE600"), ("Mint", "00FFA3"), ("Red", "FF1F3D")),
            };

            if (authoredSets == null)
                _builtInWithoutSets = result;
            return result;
        }

        private static PlayerPalette MakePalette(string name, params (string label, string hex)[] colors) {
            PlayerPalette palette = new PlayerPalette { name = name, colors = new PlayerPaletteColor[colors.Length] };
            for (int i = 0; i < colors.Length; i++) {
                ColorUtility.TryParseHtmlString("#" + colors[i].hex, out Color color);
                palette.colors[i] = new PlayerPaletteColor { label = colors[i].label, color = color };
            }
            return palette;
        }
    }
}
