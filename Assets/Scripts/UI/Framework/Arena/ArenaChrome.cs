using System.Collections.Generic;
using UnityEngine.UIElements;

namespace ArenaUI
{
    /// <summary>
    /// Adds the runtime parts USS can't express: cut-corner outlines (.au-edge children),
    /// focus tracking (.is-focus on the framed element), slider fills and readouts.
    /// Safe to call more than once. Vendored from the Arena UI kit; in GAUNTLET, Ui.Chrome
    /// (Framework/Ui.cs) calls it after a screen or a list has been built.
    /// </summary>
    public static class ArenaChrome
    {
        static readonly (string cls, string size)[] Framed =
        {
            ("au-btn", "md"),
            ("au-iconbtn", "sm"),
            ("au-switch", "sm"),
            ("au-selector", "sm"),
            ("au-bind", "sm"),
            ("au-avatar", "sm"),
            ("au-dialog", "lg"),
            ("au-thumb", "lg"),
        };

        public static void Apply(VisualElement root)
        {
            if (root == null) return;

            foreach (var (cls, size) in Framed)
                root.Query(className: cls).ToList().ForEach(e => AddEdge(e, size)); // ToList: we add children while walking

            // Dropdowns and text fields: the frame goes on Unity's inner input element.
            root.Query(className: "au-dropdown").ToList().ForEach(FrameInput);
            root.Query(className: "au-field").ToList().ForEach(FrameInput);

            // Focus tracking for rows and menu items (no edge, just .is-focus).
            root.Query(className: "au-menubtn").ForEach(TrackFocus);
            // The gold "current item" moves with focus or hover, so mouse and gamepad agree.
            // (GAUNTLET: guarded, so applying again after a list rebuild does not stack callbacks.)
            root.Query(className: "au-menubtn").ForEach(b =>
            {
                if (b.ClassListContains("au-chromed")) return;
                b.AddToClassList("au-chromed");
                b.RegisterCallback<FocusInEvent>(_ => Select(b));
                b.RegisterCallback<PointerEnterEvent>(_ => Select(b));
            });
            root.Query(className: "au-setrow").ForEach(TrackFocus);

            root.Query<Slider>(className: "au-slider").ToList().ForEach(SetUpSlider);
        }

        static void Select(VisualElement item)
        {
            if (item.parent == null) return;
            foreach (var sibling in item.parent.Children())
                sibling.EnableInClassList("is-selected", sibling == item);
        }

        static void FrameInput(VisualElement field)
        {
            var input = field.Q(className: "unity-base-field__input");
            if (input == null) return;
            input.AddToClassList("au-input-frame");
            TrackFocus(field, input); // focus may sit on the field itself (dropdown) or below the input (text field)
            AddEdge(input, "sm", track: false);
        }

        static void AddEdge(VisualElement e, string size, bool track = true)
        {
            foreach (var child in e.Children())
                if (child.ClassListContains("au-edge")) return;
            var edge = new VisualElement { pickingMode = PickingMode.Ignore };
            edge.AddToClassList("au-edge");
            edge.AddToClassList("au-edge-" + size);
            e.Add(edge);
            if (track) TrackFocus(e);
        }

        static readonly HashSet<VisualElement> Tracked = new HashSet<VisualElement>();

        static void TrackFocus(VisualElement e) => TrackFocus(e, e);

        /// <summary>Toggle .is-focus on <paramref name="target"/> while <paramref name="source"/> or a child has focus.</summary>
        static void TrackFocus(VisualElement source, VisualElement target)
        {
            if (!Tracked.Add(target)) return;
            source.RegisterCallback<FocusInEvent>(_ => target.AddToClassList("is-focus"));
            source.RegisterCallback<FocusOutEvent>(_ => target.RemoveFromClassList("is-focus"));
            target.RegisterCallback<DetachFromPanelEvent>(_ => Tracked.Remove(target));
        }

        static void SetUpSlider(Slider slider)
        {
            var tracker = slider.Q(className: "unity-base-slider__tracker");
            if (tracker == null || tracker.Q(className: "au-slider-fill") != null) return;

            var fill = new VisualElement { pickingMode = PickingMode.Ignore };
            fill.AddToClassList("au-slider-fill");
            tracker.Add(fill);

            // Optional readout: the Label right after the slider with class au-readout.
            // Its text in UXML is the format, e.g. "{0:0.0}" or "{0:0}°" or "{0:0}%".
            Label readout = null;
            var parent = slider.parent;
            if (parent != null)
            {
                int i = parent.IndexOf(slider);
                if (i + 1 < parent.childCount && parent[i + 1] is Label l && l.ClassListContains("au-readout"))
                    readout = l;
            }
            string format = readout != null && readout.text.Contains("{0") ? readout.text : "{0:0.#}";

            void Refresh(float v)
            {
                float range = slider.highValue - slider.lowValue;
                float p = range <= 0f ? 0f : (v - slider.lowValue) / range;
                fill.style.width = Length.Percent(p * 100f);
                if (readout != null) readout.text = string.Format(format, v);
            }

            slider.RegisterValueChangedCallback(evt => Refresh(evt.newValue));
            Refresh(slider.value);
        }
    }
}
