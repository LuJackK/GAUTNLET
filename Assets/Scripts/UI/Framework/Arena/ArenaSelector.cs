using System;
using UnityEngine.UIElements;

namespace ArenaUI
{
    /// <summary>◀ VALUE ▶ cycler with position pips. Left/right (keys, D-pad) change it when focused.</summary>
    [UxmlElement]
    public partial class ArenaSelector : VisualElement, INotifyValueChanged<int>
    {
        readonly Button _prev, _next;
        readonly Label _label;
        readonly VisualElement _pips;
        string[] _choices = Array.Empty<string>();
        int _index;

        /// <summary>Comma-separated options, e.g. "LOW,MEDIUM,HIGH".</summary>
        [UxmlAttribute]
        public string choices
        {
            get => string.Join(",", _choices);
            set { _choices = string.IsNullOrEmpty(value) ? Array.Empty<string>() : value.Split(','); Rebuild(); }
        }

        [UxmlAttribute]
        public int index
        {
            get => _index;
            set => ((INotifyValueChanged<int>)this).value = value;
        }

        int INotifyValueChanged<int>.value
        {
            get => _index;
            set
            {
                if (_choices.Length == 0) { _index = value; return; } // options not parsed yet (UXML attribute order)
                int clamped = Clamp(value);
                if (clamped == _index) { Refresh(); return; }
                int old = _index;
                SetValueWithoutNotify(clamped);
                using (var evt = ChangeEvent<int>.GetPooled(old, clamped))
                {
                    evt.target = this;
                    SendEvent(evt);
                }
            }
        }

        public string SelectedText => _choices.Length > 0 ? _choices[_index] : string.Empty;

        public ArenaSelector()
        {
            AddToClassList("au-selector");
            focusable = true;

            _prev = new Button(() => Step(-1)) { text = "◀", focusable = false };
            _prev.AddToClassList("au-selector-arrow");
            _next = new Button(() => Step(1)) { text = "▶", focusable = false };
            _next.AddToClassList("au-selector-arrow");

            var middle = new VisualElement { pickingMode = PickingMode.Ignore };
            middle.AddToClassList("au-selector-value");
            _label = new Label();
            _label.AddToClassList("au-selector-label");
            _pips = new VisualElement();
            _pips.AddToClassList("au-pips");
            middle.Add(_label);
            middle.Add(_pips);

            Add(_prev);
            Add(middle);
            Add(_next);

            RegisterCallback<NavigationMoveEvent>(OnNavigate);
        }

        public void SetValueWithoutNotify(int newValue)
        {
            _index = Clamp(newValue);
            Refresh();
        }

        public void Step(int delta) => ((INotifyValueChanged<int>)this).value = _index + delta;

        void OnNavigate(NavigationMoveEvent evt)
        {
            int d = evt.direction == NavigationMoveEvent.Direction.Left ? -1
                  : evt.direction == NavigationMoveEvent.Direction.Right ? 1 : 0;
            if (d == 0) return;
            Step(d);
            evt.StopPropagation();
            focusController?.IgnoreEvent(evt); // keep focus here instead of moving to the next control
        }

        int Clamp(int i) => _choices.Length == 0 ? 0 : Math.Max(0, Math.Min(_choices.Length - 1, i));

        void Rebuild()
        {
            _pips.Clear();
            for (int i = 0; i < _choices.Length; i++)
            {
                var pip = new VisualElement();
                pip.AddToClassList("au-pip");
                _pips.Add(pip);
            }
            _index = Clamp(_index);
            Refresh();
        }

        void Refresh()
        {
            _label.text = SelectedText;
            for (int i = 0; i < _pips.childCount; i++)
                _pips[i].EnableInClassList("is-on", i == _index);
            _prev.SetEnabled(_index > 0);
            _next.SetEnabled(_index < _choices.Length - 1);
        }
    }
}
