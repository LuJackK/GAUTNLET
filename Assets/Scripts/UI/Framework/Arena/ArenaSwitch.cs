using UnityEngine.UIElements;

namespace ArenaUI
{
    /// <summary>Segmented OFF / ON switch. Left/right or a click changes it.</summary>
    [UxmlElement]
    public partial class ArenaSwitch : VisualElement, INotifyValueChanged<bool>
    {
        readonly Button _off, _on;
        bool _value;

        [UxmlAttribute("is-on")]
        public bool isOn
        {
            get => _value;
            set => ((INotifyValueChanged<bool>)this).value = value;
        }

        [UxmlAttribute("off-text")] public string offText { get => _off.text; set => _off.text = value; }
        [UxmlAttribute("on-text")] public string onText { get => _on.text; set => _on.text = value; }

        bool INotifyValueChanged<bool>.value
        {
            get => _value;
            set
            {
                if (value == _value) { Refresh(); return; }
                bool old = _value;
                SetValueWithoutNotify(value);
                using (var evt = ChangeEvent<bool>.GetPooled(old, value))
                {
                    evt.target = this;
                    SendEvent(evt);
                }
            }
        }

        public ArenaSwitch()
        {
            AddToClassList("au-switch");
            focusable = true;
            _off = new Button(() => isOn = false) { text = "OFF", focusable = false };
            _off.AddToClassList("au-switch-opt");
            _off.AddToClassList("au-switch-off");
            _on = new Button(() => isOn = true) { text = "ON", focusable = false };
            _on.AddToClassList("au-switch-opt");
            Add(_off);
            Add(_on);
            RegisterCallback<NavigationMoveEvent>(evt =>
            {
                if (evt.direction != NavigationMoveEvent.Direction.Left && evt.direction != NavigationMoveEvent.Direction.Right) return;
                isOn = evt.direction == NavigationMoveEvent.Direction.Right;
                evt.StopPropagation();
                focusController?.IgnoreEvent(evt);
            });
            RegisterCallback<NavigationSubmitEvent>(_ => isOn = !isOn);
            Refresh();
        }

        public void SetValueWithoutNotify(bool newValue)
        {
            _value = newValue;
            Refresh();
        }

        void Refresh()
        {
            _off.EnableInClassList("is-on", !_value);
            _on.EnableInClassList("is-on", _value);
        }
    }
}
