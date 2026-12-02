using System;
using UnityEngine.UIElements;

namespace GAUNTLET.UI
{
    /// <summary>
    /// A yes/no question over everything else: <c>UIDialog.Confirm("Leave match?", "...", "Leave", Leave, danger: true)</c>.
    /// Escape and the cancel button close it without doing anything.
    /// </summary>
    public sealed class UIDialog : UIScreen
    {
        private VisualElement frame;
        private VisualElement icon;
        private Label title;
        private Label body;
        private Button confirm;
        private Button cancel;
        private Action onConfirm;

        public override UILayer Layer => UILayer.Modal;
        protected override Focusable InitialFocus => cancel;

        public static void Confirm(string title, string body, string confirmLabel, Action onConfirm,
                                   bool danger = false, string icon = "warning", string cancelLabel = "Cancel")
        {
            UIDialog dialog = UIRoot.Get<UIDialog>();
            dialog.Set(title, body, confirmLabel, cancelLabel, onConfirm, danger, icon);
            dialog.Open();
        }

        protected override void Build(VisualElement root)
        {
            var scrim = Ui.El("au-scrim");
            root.Add(scrim);
            frame = Ui.El("au-dialog", "g-dialog-wide");
            scrim.Add(frame);

            var head = Ui.El("au-dialog-head");
            icon = Ui.Icon("warning", "au-icon-lg");
            title = Ui.Text(string.Empty, "au-heading");
            head.Add(icon);
            head.Add(title);
            frame.Add(head);

            body = Ui.Text(string.Empty, "au-dialog-body");
            frame.Add(body);

            var foot = Ui.El("au-dialog-foot");
            cancel = Ui.Button("Cancel", Close, ButtonStyle.Ghost, ButtonSize.Small, back: true);
            confirm = Ui.Button("OK", Accept, ButtonStyle.Primary, ButtonSize.Small);
            foot.Add(cancel);
            foot.Add(confirm);
            frame.Add(foot);
        }

        private void Set(string titleText, string bodyText, string confirmLabel, string cancelLabel,
                         Action action, bool danger, string iconName)
        {
            title.text = titleText.ToUpperInvariant();
            body.text = bodyText;
            Ui.SetLabel(confirm, confirmLabel);
            Ui.SetLabel(cancel, cancelLabel);
            Ui.SetIcon(icon, iconName);
            frame.EnableInClassList("is-danger", danger);
            confirm.EnableInClassList("au-btn-primary", !danger);
            confirm.EnableInClassList("au-btn-danger", danger);
            onConfirm = action;
        }

        private void Accept()
        {
            Action action = onConfirm;
            onConfirm = null;
            Close();
            action?.Invoke();
        }
    }
}
