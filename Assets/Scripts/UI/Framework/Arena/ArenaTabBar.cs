using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace ArenaUI
{
    /// <summary>
    /// Icon tabs: every tab shows its icon, only the selected one shows its label.
    /// Q / E keycaps at the ends; call Next()/Previous() from your Q/E (LB/RB) input.
    /// Sends ChangeEvent&lt;int&gt; with the selected index.
    /// </summary>
    [UxmlElement]
    public partial class ArenaTabBar : VisualElement, INotifyValueChanged<int>
    {
        readonly List<Button> _tabs = new List<Button>();
        string[] _icons = Array.Empty<string>();
        string[] _labels = Array.Empty<string>();
        int _selected;

        /// <summary>Comma-separated icon names from the set, e.g. "gameplay,controls,video,audio,network".</summary>
        [UxmlAttribute] public string icons { get => string.Join(",", _icons); set { _icons = Split(value); Rebuild(); } }

        /// <summary>Comma-separated labels, e.g. "GAMEPLAY,CONTROLS,VIDEO,AUDIO,NETWORK".</summary>
        [UxmlAttribute] public string labels { get => string.Join(",", _labels); set { _labels = Split(value); Rebuild(); } }

        string _prevKey = "Q", _nextKey = "E";
        [UxmlAttribute("prev-key")] public string prevKey { get => _prevKey; set { _prevKey = value; Rebuild(); } }
        [UxmlAttribute("next-key")] public string nextKey { get => _nextKey; set { _nextKey = value; Rebuild(); } }

        [UxmlAttribute]
        public int selected
        {
            get => _selected;
            set => ((INotifyValueChanged<int>)this).value = value;
        }

        int INotifyValueChanged<int>.value
        {
            get => _selected;
            set
            {
                if (_tabs.Count == 0) { _selected = value; return; }
                int v = ((value % _tabs.Count) + _tabs.Count) % _tabs.Count; // wraps around
                if (v == _selected) { Refresh(); return; }
                int old = _selected;
                SetValueWithoutNotify(v);
                using (var evt = ChangeEvent<int>.GetPooled(old, v))
                {
                    evt.target = this;
                    SendEvent(evt);
                }
            }
        }

        public ArenaTabBar()
        {
            AddToClassList("au-tabbar");
        }

        public void Next() => selected = _selected + 1;
        public void Previous() => selected = _selected - 1;

        /// <summary>Show or hide the gold "unapplied changes" dot on a tab.</summary>
        public void SetHasChanges(int tab, bool on)
        {
            if (tab >= 0 && tab < _tabs.Count) _tabs[tab].EnableInClassList("has-changes", on);
        }

        public void SetValueWithoutNotify(int newValue)
        {
            _selected = newValue;
            Refresh();
        }

        static string[] Split(string s) => string.IsNullOrEmpty(s) ? Array.Empty<string>() : s.Split(',');

        void Rebuild()
        {
            Clear();
            _tabs.Clear();
            Add(Key(prevKey));
            int n = Math.Max(_icons.Length, _labels.Length);
            for (int i = 0; i < n; i++)
            {
                int index = i;
                var tab = new Button(() => selected = index);
                tab.AddToClassList("au-tab");
                string label = i < _labels.Length ? _labels[i] : string.Empty;
                tab.tooltip = label;

                if (i < _icons.Length)
                {
                    var icon = new VisualElement { pickingMode = PickingMode.Ignore };
                    icon.AddToClassList("au-icon");
                    icon.AddToClassList("au-icon--" + _icons[i].Trim());
                    tab.Add(icon);
                }
                var text = new Label(label) { pickingMode = PickingMode.Ignore };
                text.AddToClassList("au-tab-label");
                tab.Add(text);
                var underline = new VisualElement { pickingMode = PickingMode.Ignore };
                underline.AddToClassList("au-tab-underline");
                tab.Add(underline);
                var dot = new VisualElement { pickingMode = PickingMode.Ignore };
                dot.AddToClassList("au-tab-dot");
                tab.Add(dot);

                _tabs.Add(tab);
                Add(tab);
            }
            Add(Key(nextKey));
            if (_tabs.Count > 0) _selected = Math.Max(0, Math.Min(_tabs.Count - 1, _selected));
            Refresh();
        }

        static Label Key(string k)
        {
            var key = new Label(k);
            key.AddToClassList("au-key");
            return key;
        }

        void Refresh()
        {
            for (int i = 0; i < _tabs.Count; i++)
                _tabs[i].EnableInClassList("is-selected", i == _selected);
        }
    }
}
