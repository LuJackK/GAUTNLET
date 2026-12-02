using System;
using System.Collections.Generic;
using ArenaUI;
using UnityEngine.UIElements;

namespace GAUNTLET.UI
{
    public enum ButtonStyle { Default, Primary, Ghost, Danger }
    public enum ButtonSize { Small, Medium, Large }

    /// <summary>
    /// Builders for the Arena UI components, so a screen is written as code that reads like its
    /// layout and never repeats the kit's markup. Every clickable thing made here already has its
    /// sound (<see cref="UISounds"/>); call <see cref="Chrome"/> after adding elements outside
    /// <see cref="UIScreen.Build"/> (a rebuilt list) so they get their cut-corner frames.
    ///
    /// Icons are the kit's names: <c>play, servers, settings, quit, back, close, reset, leave,
    /// host, player, ready, not-ready, lock, warning, gameplay, controls, video, audio, network,
    /// chat, vote, mute, loadout, mode-dm, mode-tdm, mode-ctf, ping-good, ping-mid, ping-bad</c>.
    /// </summary>
    public static class Ui
    {
        public static VisualElement El(params string[] classes)
        {
            var element = new VisualElement();
            foreach (string c in classes)
                element.AddToClassList(c);
            return element;
        }

        /// <summary>A label that ignores the pointer.</summary>
        public static Label Text(string text, params string[] classes)
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            foreach (string c in classes)
                label.AddToClassList(c);
            return label;
        }

        /// <summary>Text from a player or the network: shown exactly as typed, never as rich text.</summary>
        public static Label PlainText(string text, params string[] classes)
        {
            Label label = Text(text, classes);
            label.enableRichText = false;
            return label;
        }

        public static VisualElement Icon(string icon, params string[] classes)
        {
            var element = new VisualElement { pickingMode = PickingMode.Ignore };
            element.AddToClassList("au-icon");
            element.AddToClassList("au-icon--" + icon);
            foreach (string c in classes)
                element.AddToClassList(c);
            return element;
        }

        public static void SetIcon(VisualElement element, string icon)
        {
            foreach (string c in new List<string>(element.GetClasses()))
                if (c.StartsWith("au-icon--", StringComparison.Ordinal))
                    element.RemoveFromClassList(c);
            element.AddToClassList("au-icon--" + icon);
        }

        public static void Show(VisualElement element, bool visible)
        {
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>Adds the kit's runtime parts (frames, focus, slider fills) to everything under <paramref name="root"/>.</summary>
        public static void Chrome(VisualElement root) => ArenaChrome.Apply(root);

        ///// Buttons /////

        /// <summary>The standard button. <paramref name="back"/> plays the back sound instead of confirm.</summary>
        public static Button Button(string label, Action onClick, ButtonStyle style = ButtonStyle.Default,
                                    ButtonSize size = ButtonSize.Medium, string icon = null, bool back = false)
        {
            var button = new Button(onClick);
            button.AddToClassList("au-btn");
            if (style != ButtonStyle.Default)
                button.AddToClassList("au-btn-" + style.ToString().ToLowerInvariant());
            if (size == ButtonSize.Small)
                button.AddToClassList("au-btn-sm");
            else if (size == ButtonSize.Large)
                button.AddToClassList("au-btn-lg");
            if (back)
                button.AddToClassList("au-back");
            if (icon != null)
                button.Add(Icon(icon));
            button.Add(Text(label.ToUpperInvariant(), "au-btn-label"));
            UISounds.Hook(button, back ? UISound.Back : UISound.Confirm);
            return button;
        }

        /// <summary>The big list item of the main and pause menus.</summary>
        public static Button MenuButton(string label, string icon, Action onClick)
        {
            var button = new Button(onClick);
            button.AddToClassList("au-menubtn");
            button.Add(El("au-menubtn-glow"));
            button.Add(El("au-menubtn-bar"));
            if (icon != null)
                button.Add(Icon(icon));
            button.Add(Text(label.ToUpperInvariant(), "au-menubtn-label"));
            button.Add(Text("›", "au-menubtn-chev"));
            foreach (VisualElement child in button.Children())
                child.pickingMode = PickingMode.Ignore;
            UISounds.Hook(button, UISound.Confirm);
            return button;
        }

        public static Button IconButton(string icon, string tooltip, Action onClick, bool ghost = true,
                                        bool danger = false, bool back = false)
        {
            var button = new Button(onClick) { tooltip = tooltip };
            button.AddToClassList("au-iconbtn");
            if (ghost)
                button.AddToClassList("au-iconbtn-ghost");
            if (danger)
                button.AddToClassList("au-iconbtn-danger");
            if (back)
                button.AddToClassList("au-back");
            button.Add(Icon(icon));
            UISounds.Hook(button, back ? UISound.Back : UISound.Confirm);
            return button;
        }

        /// <summary>Changes the text of a button made by <see cref="Button"/> or <see cref="MenuButton"/>.</summary>
        public static void SetLabel(Button button, string text)
        {
            Label label = button.Q<Label>(className: "au-btn-label") ?? button.Q<Label>(className: "au-menubtn-label");
            if (label != null)
                label.text = text.ToUpperInvariant();
        }

        ///// Inputs /////

        public static TextField Field(string placeholder, bool password = false, int maxLength = -1)
        {
            var field = new TextField { isPasswordField = password, maxLength = maxLength };
            field.AddToClassList("au-field");
            field.textEdition.placeholder = placeholder;
            field.textEdition.hidePlaceholderOnFocus = false;
            return field;
        }

        /// <summary>A slider with its fill and a readout on the right, formatted by <paramref name="format"/>.</summary>
        public static VisualElement Slider(float min, float max, float value, Action<float> onChange,
                                           Func<float, string> format, out Slider slider)
        {
            var row = El("au-slider-row");
            var s = new Slider(min, max) { value = value };
            s.AddToClassList("au-slider");
            Label readout = Text(format(value), "g-readout");
            s.RegisterValueChangedCallback(evt =>
            {
                if (evt.target != s)
                    return;
                readout.text = format(evt.newValue);
                UISounds.Play(UISound.SliderTick);
                onChange?.Invoke(evt.newValue);
            });
            row.Add(s);
            row.Add(readout);
            slider = s;
            return row;
        }

        public static ArenaSwitch Switch(bool value, Action<bool> onChange, string offText = "OFF", string onText = "ON")
        {
            var toggle = new ArenaSwitch { offText = offText, onText = onText };
            toggle.SetValueWithoutNotify(value);
            toggle.RegisterCallback<ChangeEvent<bool>>(evt =>
            {
                if (evt.target != toggle)
                    return;
                UISounds.Play(UISound.Tab);
                onChange?.Invoke(evt.newValue);
            });
            return toggle;
        }

        /// <summary>◀ value ▶. Choices may be changed later with <see cref="ArenaSelector.SetChoices"/>.</summary>
        public static ArenaSelector Selector(IReadOnlyList<string> choices, int index, Action<int> onChange)
        {
            var selector = new ArenaSelector();
            selector.SetChoices(choices, index);
            selector.RegisterCallback<ChangeEvent<int>>(evt =>
            {
                if (evt.target != selector)
                    return;
                UISounds.Play(UISound.Tab);
                onChange?.Invoke(evt.newValue);
            });
            return selector;
        }

        ///// Settings rows /////

        public static VisualElement SettingGroup(string label)
        {
            var group = El("au-setgroup");
            group.Add(Text(label.ToUpperInvariant(), "au-setgroup-label"));
            return group;
        }

        /// <summary>
        /// One settings row: name, a description shown while it has focus, the control on the right,
        /// and a reset button when <paramref name="reset"/> is given.
        /// </summary>
        public static VisualElement SettingRow(string name, string description, VisualElement control, Action reset = null)
        {
            var row = El("au-setrow");
            row.focusable = false;
            row.Add(El("au-setrow-bar"));
            var text = El("au-setrow-text");
            text.pickingMode = PickingMode.Ignore;
            var nameRow = El("au-setrow-name");
            nameRow.pickingMode = PickingMode.Ignore;
            nameRow.Add(Text(name.ToUpperInvariant()));
            text.Add(nameRow);
            if (!string.IsNullOrEmpty(description))
                text.Add(Text(description, "au-setrow-desc"));
            row.Add(text);
            var holder = El("au-setrow-control");
            holder.Add(control);
            row.Add(holder);
            if (reset != null)
                row.Add(IconButton("reset", "Reset to default", reset));
            // Hovering a row shows its description, as focus does.
            row.RegisterCallback<PointerEnterEvent>(_ => row.AddToClassList("is-focus"));
            row.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                if (row.panel?.focusController.focusedElement is VisualElement f && row.Contains(f))
                    return;
                row.RemoveFromClassList("is-focus");
            });
            return row;
        }

        ///// Screen furniture /////

        /// <summary>The menu-scene background: solid ground and the kit's vignette.</summary>
        public static VisualElement Backdrop()
        {
            var backdrop = El("g-backdrop");
            backdrop.pickingMode = PickingMode.Ignore;
            var vignette = El("au-vignette");
            vignette.pickingMode = PickingMode.Ignore;
            backdrop.Add(vignette);
            return backdrop;
        }

        /// <summary>A dark scrim over gameplay.</summary>
        public static VisualElement Dim()
        {
            var dim = El("g-dim");
            dim.pickingMode = PickingMode.Ignore;
            return dim;
        }

        /// <summary>Back button and big title, the top line of a full screen.</summary>
        public static VisualElement Header(string title, Action onBack, out Label titleLabel)
        {
            var top = El("au-screen-top");
            if (onBack != null)
                top.Add(IconButton("back", "Back", onBack, back: true));
            titleLabel = Text(title.ToUpperInvariant(), "au-display-lg");
            top.Add(titleLabel);
            top.Add(El("au-spacer"));
            return top;
        }

        public static VisualElement Hint(string key, string label)
        {
            var hint = El("au-hint");
            hint.pickingMode = PickingMode.Ignore;
            hint.Add(Text(key, "au-key"));
            hint.Add(Text(label.ToUpperInvariant(), "au-hint-label"));
            return hint;
        }

        /// <summary>Keyboard hints along the bottom: ("Esc", "Back"), ("Q", "Previous tab") ...</summary>
        public static VisualElement HintBar(params (string key, string label)[] hints)
        {
            var bar = El("au-hints", "g-footer");
            bar.pickingMode = PickingMode.Ignore;
            foreach ((string key, string label) in hints)
                bar.Add(Hint(key, label));
            return bar;
        }

        /// <summary>The kit's dialog frame, centred, for panels and dialogs.</summary>
        public static VisualElement Panel(out VisualElement frame, params string[] classes)
        {
            var center = El("g-center");
            center.pickingMode = PickingMode.Ignore;
            frame = El("au-dialog", "g-panel");
            foreach (string c in classes)
                frame.AddToClassList(c);
            center.Add(frame);
            return center;
        }
    }
}
