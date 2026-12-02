using UnityEngine.UIElements;

namespace GAUNTLET.UI
{
    /// <summary>Where a screen is drawn. Later layers are drawn over earlier ones.</summary>
    public enum UILayer
    {
        /// <summary>Always-on readouts over gameplay. Never takes clicks, input or the cursor.</summary>
        Hud,
        /// <summary>Menus and overlays: main menu, settings, lobby, pause.</summary>
        Screen,
        /// <summary>Dialogs over everything else.</summary>
        Modal,
    }

    /// <summary>
    /// One screen of the game's UI: a plain C# class, built once in code with the <see cref="Ui"/>
    /// builders and the Arena UI classes, and shown and hidden by <see cref="UIRoot"/>.
    ///
    /// There is one instance per type (<see cref="UIRoot.Get{T}"/>), created on first use and kept
    /// for the whole run, so a screen keeps its state while closed. To add a screen: derive from
    /// this, build the content in <see cref="Build"/>, and open it with
    /// <c>UIRoot.Get&lt;MyScreen&gt;().Open()</c>. See Assets/Scripts/UI/AGENTS.md.
    /// </summary>
    public abstract class UIScreen
    {
        /// <summary>The screen's own element: fills the panel, holds what <see cref="Build"/> adds.</summary>
        public VisualElement Root { get; private set; }

        public bool IsOpen { get; private set; }

        public virtual UILayer Layer => UILayer.Screen;

        /// <summary>While open, LocalInputCollector and PlayerAiming ignore input.</summary>
        public virtual bool BlocksGameplay => Layer != UILayer.Hud;

        /// <summary>While open, the cursor is shown and free.</summary>
        public virtual bool FreesCursor => Layer != UILayer.Hud;

        /// <summary>Closed when the main menu scene loads (a session ended).</summary>
        public virtual bool ClosesOnMenuReturn => true;

        /// <summary>The element focused when the screen opens, for keyboard and gamepad. Optional.</summary>
        protected virtual Focusable InitialFocus => null;

        public void Open() => UIRoot.Open(this);
        public void Close() => UIRoot.Close(this);

        /// <summary>Builds the content. Called once, before the screen is first shown.</summary>
        protected abstract void Build(VisualElement root);

        /// <summary>Escape (or the back button) while this is the top screen. False passes it on.</summary>
        public virtual bool OnBack()
        {
            Close();
            return true;
        }

        /// <summary>Every frame, open or not. For screens that decide themselves when to show.</summary>
        public virtual void Poll() { }

        /// <summary>Every frame while open.</summary>
        public virtual void Tick() { }

        protected virtual void OnOpen() { }
        protected virtual void OnClose() { }

        internal void Attach(VisualElement layer)
        {
            Root = new VisualElement { name = GetType().Name };
            Root.AddToClassList("g-layer");
            // A HUD never takes the pointer; a screen takes every click inside it, so nothing under it is clicked.
            Root.pickingMode = Layer == UILayer.Hud ? PickingMode.Ignore : PickingMode.Position;
            Root.style.display = DisplayStyle.None;
            layer.Add(Root);
            Build(Root);
            Ui.Chrome(Root);
        }

        internal void SetOpen(bool open)
        {
            if (IsOpen == open)
                return;
            IsOpen = open;
            Root.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
            if (open)
            {
                OnOpen();
                InitialFocus?.Focus();
            }
            else
            {
                OnClose();
            }
        }
    }
}
