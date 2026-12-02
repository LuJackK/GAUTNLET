using System;
using GAUNTLET.Networking;
using UnityEngine;
using UnityEngine.UIElements;

namespace GAUNTLET.UI
{
    /// <summary>
    /// Host a game, step one: a card per map of the scene's <see cref="MapCatalog"/>, then Random
    /// (when there are two maps or more). Picking one hands its scene name, or
    /// <see cref="LobbyRules.RandomMapName"/>, to the callback.
    /// </summary>
    public sealed class MapSelectScreen : UIScreen
    {
        private VisualElement grid;
        private Action<string> onPick;

        public void Show(MapCatalog catalog, Action<string> pick)
        {
            onPick = pick;
            Rebuild(catalog);
            Open();
        }

        protected override void Build(VisualElement root)
        {
            var screen = Ui.El("au-screen");
            root.Add(screen);
            screen.Add(Ui.Backdrop());
            var main = Ui.El("au-screen-main");
            screen.Add(main);
            main.Add(Ui.Header("Host a game", Close, out _));
            main.Add(Ui.Text("Pick the map the lobby starts on. You can change it in the lobby later.", "g-subtitle"));

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = 1;
            grid = Ui.El("g-maps");
            scroll.Add(grid);
            main.Add(scroll);
            main.style.paddingBottom = 56;

            screen.Add(Ui.HintBar(("Esc", "Back")));
        }

        protected override Focusable InitialFocus => grid.childCount > 0 ? grid[0] : null;

        private void Rebuild(MapCatalog catalog)
        {
            grid.Clear();
            var maps = catalog.SelectableMaps();
            foreach (MapCatalog.MapOption map in maps)
            {
                string name = string.IsNullOrEmpty(map.displayName) ? map.sceneName : map.displayName;
                grid.Add(Card(name, map.sceneName, map.previewImage, map.sceneName));
            }
            // Random: the server picks one of the build's maps when the match starts, and another,
            // not the same, for the next one.
            if (catalog.OfferRandom && maps.Count > 1)
                grid.Add(Card(LobbyRules.RandomMapName, "A different map every match", null, LobbyRules.RandomMapName, "vote"));
            Ui.Chrome(grid);
        }

        private VisualElement Card(string title, string caption, Sprite preview, string scene, string emptyIcon = "mode-dm")
        {
            var card = new Button(() =>
            {
                Action<string> pick = onPick;
                pick?.Invoke(scene);
            });
            card.AddToClassList("au-map");
            UISounds.Hook(card, UISound.Confirm);
            // Focus on the card lights its frame, like hover.
            card.RegisterCallback<FocusInEvent>(_ => card.AddToClassList("is-focus"));
            card.RegisterCallback<FocusOutEvent>(_ => card.RemoveFromClassList("is-focus"));

            var thumb = Ui.El("au-thumb");
            thumb.pickingMode = PickingMode.Ignore;
            if (preview != null)
            {
                thumb.style.backgroundImage = new StyleBackground(preview);
            }
            else
            {
                thumb.AddToClassList("g-thumb-empty");
                thumb.Add(Ui.Icon(emptyIcon, "au-icon-lg", "au-icon-dim"));
            }
            card.Add(thumb);
            card.Add(Ui.Text(title.ToUpperInvariant(), "au-mapname"));
            card.Add(Ui.Text(caption, "g-mapscene"));
            return card;
        }
    }
}
