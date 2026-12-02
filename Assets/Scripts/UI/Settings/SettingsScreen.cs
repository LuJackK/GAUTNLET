using System.Collections.Generic;
using ArenaUI;
using GAUNTLET.Networking;
using UnityEngine;
using UnityEngine.UIElements;

namespace GAUNTLET.UI
{
    /// <summary>
    /// Settings, from the main menu or the pause menu: Gameplay (name, mouse, field of view),
    /// Controls (key bindings), Video and Audio. Every change applies and saves at once; there is
    /// no Apply button. Q and E switch tabs.
    /// </summary>
    public sealed class SettingsScreen : UIScreen
    {
        private static readonly string[] TabIcons = { "gameplay", "controls", "video", "audio" };
        private static readonly string[] TabLabels = { "GAMEPLAY", "CONTROLS", "VIDEO", "AUDIO" };

        private static readonly (FullScreenMode mode, string label)[] DisplayModes =
        {
            (FullScreenMode.FullScreenWindow, "BORDERLESS"),
            (FullScreenMode.ExclusiveFullScreen, "FULLSCREEN"),
            (FullScreenMode.Windowed, "WINDOWED"),
        };

        private VisualElement backdrop;
        private VisualElement dim;
        private ArenaTabBar tabs;
        private readonly List<ScrollView> pages = new List<ScrollView>();

        // Gameplay
        private TextField nameField;
        private Slider sensitivity;
        private ArenaSwitch invertLook;
        private Slider fieldOfView;
        private Label fieldOfViewReadout;

        // Controls
        private readonly List<BindRow> bindRows = new List<BindRow>();
        private Button listening;

        // Video
        private ArenaSelector displayMode;
        private ArenaSelector resolution;
        private readonly List<Vector2Int> resolutions = new List<Vector2Int>();
        private ArenaSwitch vsync;
        private ArenaSelector frameLimit;
        private ArenaSelector quality;

        // Audio
        private Slider master;
        private Slider music;
        private Slider effects;
        private Slider interfaceSounds;

        private struct BindRow
        {
            public GameAction action;
            public Button[] slots;
        }

        protected override Focusable InitialFocus => tabs;

        protected override void Build(VisualElement root)
        {
            var screen = Ui.El("au-screen");
            root.Add(screen);
            backdrop = Ui.Backdrop();
            dim = Ui.Dim();
            screen.Add(backdrop);
            screen.Add(dim);

            var main = Ui.El("au-screen-main");
            screen.Add(main);

            VisualElement header = Ui.Header("Settings", Close, out _);
            tabs = new ArenaTabBar { icons = string.Join(",", TabIcons), labels = string.Join(",", TabLabels) };
            tabs.focusable = true;
            tabs.RegisterCallback<ChangeEvent<int>>(evt =>
            {
                if (evt.target != tabs)
                    return;
                UISounds.Play(UISound.Tab);
                ShowPage(evt.newValue);
            });
            header.Add(tabs);
            main.Add(header);

            pages.Add(BuildGameplay());
            pages.Add(BuildControls());
            pages.Add(BuildVideo());
            pages.Add(BuildAudio());
            foreach (ScrollView page in pages)
                main.Add(page);

            var actions = Ui.El("g-row");
            actions.style.marginTop = 12;
            actions.Add(Ui.Button("Reset this tab", ResetCurrentTab, ButtonStyle.Ghost, ButtonSize.Small, "reset"));
            actions.Add(Ui.El("au-spacer"));
            actions.Add(Ui.Button("Done", Close, ButtonStyle.Primary, ButtonSize.Medium, back: true));
            actions.style.maxWidth = 960;
            main.Add(actions);
            main.style.paddingBottom = 56;

            screen.Add(Ui.HintBar(("Esc", "Back"), ("Q", "Previous tab"), ("E", "Next tab")));
            ShowPage(0);
        }

        protected override void OnOpen()
        {
            // From the menu it is a page of its own; over a game, the game stays visible behind it.
            bool menu = UIRoot.InMenuScene;
            Ui.Show(backdrop, menu);
            Ui.Show(dim, !menu);
            RefreshAll();
        }

        protected override void OnClose()
        {
            UIRoot.CancelCapture();
        }

        public override void Tick()
        {
            if (UIRoot.KeyDown(KeyCode.Q))
                tabs.Previous();
            else if (UIRoot.KeyDown(KeyCode.E))
                tabs.Next();
        }

        private void ShowPage(int index)
        {
            UIRoot.CancelCapture();
            for (int i = 0; i < pages.Count; i++)
                Ui.Show(pages[i], i == index);
        }

        private void ResetCurrentTab()
        {
            switch (tabs.selected)
            {
                case 0: GameSettings.ResetGameplay(); break;
                case 1: KeyBindings.ResetAll(); break;
                case 2: GameSettings.ResetVideo(); break;
                case 3: GameSettings.ResetAudio(); break;
            }
            RefreshAll();
        }

        private static ScrollView Page()
        {
            var page = new ScrollView(ScrollViewMode.Vertical);
            page.AddToClassList("au-settings");
            page.AddToClassList("g-settings-scroll");
            return page;
        }

        ///// Gameplay /////

        private ScrollView BuildGameplay()
        {
            ScrollView page = Page();
            page.Add(Ui.SettingGroup("Player"));
            nameField = Ui.Field("Your name", maxLength: LobbyRules.MaxNameLength);
            nameField.isDelayed = true;
            nameField.RegisterValueChangedCallback(evt =>
            {
                if (evt.target == nameField && Lobby.TryGetInstance(out Lobby lobby))
                    lobby.SetLocalName(evt.newValue);
                nameField.SetValueWithoutNotify(Lobby.LocalPlayerName);
            });
            page.Add(Ui.SettingRow("Name", "What other players see above your character and in the lobby.", nameField));

            page.Add(Ui.SettingGroup("Aim"));
            page.Add(Ui.SettingRow("Mouse sensitivity", "Multiplies the game's tuned sensitivity. 1.00 is the default.",
                Ui.Slider(0.1f, 4f, GameSettings.MouseSensitivity, v => GameSettings.MouseSensitivity = v, v => $"{v:0.00}x", out sensitivity),
                () => { GameSettings.MouseSensitivity = GameSettings.DefaultMouseSensitivity; RefreshAll(); }));
            invertLook = Ui.Switch(GameSettings.InvertLook, v => GameSettings.InvertLook = v);
            page.Add(Ui.SettingRow("Invert look", "Move the mouse down to look up.", invertLook,
                () => { GameSettings.InvertLook = false; RefreshAll(); }));

            page.Add(Ui.SettingGroup("Camera"));
            VisualElement fov = Ui.Slider(GameSettings.MinFieldOfView, GameSettings.MaxFieldOfView, GameSettings.AuthoredFieldOfView,
                v => GameSettings.FieldOfView = v, v => $"{v:0}°", out fieldOfView);
            fieldOfViewReadout = fov.Q<Label>(className: "g-readout");
            page.Add(Ui.SettingRow("Field of view", "Vertical, in degrees. The view still widens with speed on top of it.", fov,
                () => { GameSettings.FieldOfView = 0f; RefreshAll(); }));
            return page;
        }

        ///// Controls /////

        private ScrollView BuildControls()
        {
            ScrollView page = Page();
            var note = Ui.Text("Click a slot, then press a key or mouse button. Esc cancels, Backspace clears the slot.", "au-caption");
            note.style.marginLeft = 16;
            note.style.marginTop = 8;
            page.Add(note);

            string group = null;
            foreach (KeyBindings.ActionInfo info in KeyBindings.Defaults)
            {
                if (info.group != group)
                {
                    group = info.group;
                    page.Add(Ui.SettingGroup(group));
                }

                GameAction action = info.action;
                var pair = Ui.El("g-bind-pair");
                var slots = new Button[KeyBindings.Slots];
                for (int slot = 0; slot < KeyBindings.Slots; slot++)
                {
                    int s = slot;
                    Button bind = null;
                    bind = new Button(() => Listen(bind, action, s));
                    bind.AddToClassList("au-bind");
                    UISounds.Hook(bind, UISound.Confirm);
                    slots[slot] = bind;
                    pair.Add(bind);
                }
                bindRows.Add(new BindRow { action = action, slots = slots });
                page.Add(Ui.SettingRow(info.label, null, pair, () =>
                {
                    UIRoot.CancelCapture();
                    KeyBindings.Reset(action);
                    RefreshBinds();
                }));
            }

            page.Add(Ui.SettingGroup("Menus"));
            page.Add(Ui.SettingRow("Pause menu", "Fixed.", Ui.Text("ESC", "au-key")));
            page.Add(Ui.SettingRow("Lobby, players and rules", "Fixed.", Ui.Text("TAB", "au-key")));
            return page;
        }

        private void Listen(Button bind, GameAction action, int slot)
        {
            // Space or Enter just bound to the previous slot also "clicks" the focused slot; ignore that.
            if (listening == bind || UIRoot.CaptureChangedThisFrame)
                return;
            RefreshBinds();
            listening = bind;
            bind.text = "PRESS A KEY";
            bind.AddToClassList("is-listening");
            bind.RemoveFromClassList("is-empty");
            UIRoot.CaptureKey(key =>
            {
                listening = null;
                if (key == KeyCode.Backspace || key == KeyCode.Delete)
                    KeyBindings.Set(action, slot, KeyCode.None);
                else if (!KeyBindings.Set(action, slot, key))
                    UISounds.Play(UISound.Deny);
                else
                    UISounds.Play(UISound.Confirm);
                RefreshBinds();
            }, () =>
            {
                listening = null;
                RefreshBinds();
            });
        }

        private void RefreshBinds()
        {
            foreach (BindRow row in bindRows)
            {
                for (int slot = 0; slot < KeyBindings.Slots; slot++)
                {
                    Button bind = row.slots[slot];
                    if (bind == listening)
                        continue;
                    KeyCode key = KeyBindings.Get(row.action, slot);
                    bind.text = KeyBindings.KeyName(key);
                    bind.RemoveFromClassList("is-listening");
                    bind.EnableInClassList("is-empty", key == KeyCode.None);
                    List<GameAction> others = KeyBindings.ActionsUsing(key, row.action);
                    bind.EnableInClassList("is-conflict", others.Count > 0);
                    bind.tooltip = others.Count > 0 ? $"Also bound to {KeyBindings.Info(others[0]).label}" : string.Empty;
                }
            }
        }

        ///// Video /////

        private ScrollView BuildVideo()
        {
            ScrollView page = Page();
            page.Add(Ui.SettingGroup("Display"));

            var modeLabels = new List<string>();
            foreach (var m in DisplayModes)
                modeLabels.Add(m.label);
            displayMode = Ui.Selector(modeLabels, 0, i => Screen.fullScreenMode = DisplayModes[i].mode);
            page.Add(Ui.SettingRow("Display mode", "Borderless is a window the size of the screen; fullscreen takes the display over.", displayMode));

            resolution = Ui.Selector(new[] { "—" }, 0, i =>
            {
                if (i >= 0 && i < resolutions.Count)
                    Screen.SetResolution(resolutions[i].x, resolutions[i].y, Screen.fullScreenMode);
            });
            page.Add(Ui.SettingRow("Resolution", null, resolution));

            page.Add(Ui.SettingGroup("Performance"));
            vsync = Ui.Switch(GameSettings.VSync, v => { GameSettings.VSync = v; RefreshAll(); });
            page.Add(Ui.SettingRow("V-sync", "Waits for the display before each frame: no tearing, a little more latency.", vsync));

            var limits = new List<string>();
            foreach (int limit in GameSettings.FrameLimits)
                limits.Add(limit == 0 ? "NONE" : limit.ToString());
            frameLimit = Ui.Selector(limits, 0, i => GameSettings.FrameLimit = GameSettings.FrameLimits[i]);
            page.Add(Ui.SettingRow("Frame limit", "Only without v-sync.", frameLimit));

            var levels = new List<string>();
            foreach (string level in QualitySettings.names)
                levels.Add(level.ToUpperInvariant());
            quality = Ui.Selector(levels, QualitySettings.GetQualityLevel(), i => GameSettings.QualityLevel = i);
            page.Add(Ui.SettingRow("Quality", "Shadows, anti-aliasing and effects (Project Settings > Quality).", quality));
            return page;
        }

        private void RefreshVideo()
        {
            int mode = 0;
            for (int i = 0; i < DisplayModes.Length; i++)
                if (DisplayModes[i].mode == Screen.fullScreenMode)
                    mode = i;
            displayMode.SetValueWithoutNotify(mode);

            resolutions.Clear();
            var labels = new List<string>();
            foreach (Resolution r in Screen.resolutions)
            {
                var size = new Vector2Int(r.width, r.height);
                if (resolutions.Contains(size))
                    continue;
                resolutions.Add(size);
                labels.Add($"{r.width} × {r.height}");
            }
            var current = new Vector2Int(Screen.width, Screen.height);
            int index = resolutions.IndexOf(current);
            if (index < 0)
            {
                resolutions.Add(current);
                labels.Add($"{current.x} × {current.y}");
                index = resolutions.Count - 1;
            }
            resolution.SetChoices(labels, index);

            vsync.SetValueWithoutNotify(GameSettings.VSync);
            int limit = System.Array.IndexOf(GameSettings.FrameLimits, GameSettings.FrameLimit);
            frameLimit.SetValueWithoutNotify(Mathf.Max(0, limit));
            frameLimit.SetEnabled(!GameSettings.VSync);
            quality.SetValueWithoutNotify(QualitySettings.GetQualityLevel());
        }

        ///// Audio /////

        private ScrollView BuildAudio()
        {
            ScrollView page = Page();
            page.Add(Ui.SettingGroup("Volume"));
            page.Add(Ui.SettingRow("Master", "Everything the game plays.",
                Ui.Slider(0f, 1f, GameSettings.MasterVolume, v => GameSettings.MasterVolume = v, Percent, out master),
                () => { GameSettings.MasterVolume = GameSettings.DefaultVolume; RefreshAll(); }));
            page.Add(Ui.SettingRow("Music", null,
                Ui.Slider(0f, 1f, GameSettings.MusicVolume, v => GameSettings.MusicVolume = v, Percent, out music),
                () => { GameSettings.MusicVolume = GameSettings.DefaultMusicVolume; RefreshAll(); }));
            page.Add(Ui.SettingRow("Effects", "Hits, movement, abilities.",
                Ui.Slider(0f, 1f, GameSettings.EffectsVolume, v => GameSettings.EffectsVolume = v, Percent, out effects),
                () => { GameSettings.EffectsVolume = GameSettings.DefaultVolume; RefreshAll(); }));
            page.Add(Ui.SettingRow("Interface", "Menu clicks and ticks.",
                Ui.Slider(0f, 1f, GameSettings.InterfaceVolume, v => GameSettings.InterfaceVolume = v, Percent, out interfaceSounds),
                () => { GameSettings.InterfaceVolume = GameSettings.DefaultInterfaceVolume; RefreshAll(); }));
            return page;
        }

        private static string Percent(float v) => $"{Mathf.RoundToInt(v * 100f)}%";

        ///// Refresh /////

        private void RefreshAll()
        {
            nameField.SetValueWithoutNotify(Lobby.LocalPlayerName);
            nameField.SetEnabled(Lobby.TryGetInstance(out _));
            SetSlider(sensitivity, GameSettings.MouseSensitivity, v => $"{v:0.00}x");
            invertLook.SetValueWithoutNotify(GameSettings.InvertLook);
            float fov = GameSettings.EffectiveFieldOfView(GameSettings.AuthoredFieldOfView);
            fieldOfViewReadout.text = $"{fov:0}°";
            SetSlider(fieldOfView, fov, v => $"{v:0}°");

            RefreshBinds();
            RefreshVideo();

            SetSlider(master, GameSettings.MasterVolume, Percent);
            SetSlider(music, GameSettings.MusicVolume, Percent);
            SetSlider(effects, GameSettings.EffectsVolume, Percent);
            SetSlider(interfaceSounds, GameSettings.InterfaceVolume, Percent);
        }

        private static void SetSlider(Slider slider, float value, System.Func<float, string> format)
        {
            slider.SetValueWithoutNotify(value);
            Label readout = slider.parent?.Q<Label>(className: "g-readout");
            if (readout != null)
                readout.text = format(value);
            // The kit's fill follows value changes only; move it by hand for a silent set.
            VisualElement fill = slider.Q(className: "au-slider-fill");
            if (fill != null)
            {
                float range = slider.highValue - slider.lowValue;
                fill.style.width = Length.Percent(range <= 0f ? 0f : (value - slider.lowValue) / range * 100f);
            }
        }
    }
}
