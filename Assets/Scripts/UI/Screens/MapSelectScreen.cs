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

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = 1;
            grid = Ui.El("g-maps");
            scroll.Add(grid);
            main.Add(scroll);

        }

        protected override Focusable InitialFocus => grid.childCount > 0 ? grid[0] : null;

        private void Rebuild(MapCatalog catalog)
        {
            grid.Clear();
            var maps = catalog.SelectableMaps();
            foreach (MapCatalog.MapOption map in maps)
            {
                string name = string.IsNullOrEmpty(map.displayName) ? map.sceneName : map.displayName;
                grid.Add(Card(name, map.previewImage, map.sceneName));
            }
            // Random: the server picks one of the build's maps when the match starts, and another,
            // not the same, for the next one.
            if (catalog.OfferRandom && maps.Count > 1)
                grid.Add(Card(LobbyRules.RandomMapName, null, LobbyRules.RandomMapName, "vote"));
            Ui.Chrome(grid);
        }

        private VisualElement Card(string title, Sprite preview, string scene, string emptyIcon = "mode-dm")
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
                thumb.Add(new CutCornerImage(preview));
            }
            else
            {
                thumb.AddToClassList("g-thumb-empty");
                thumb.Add(Ui.Icon(emptyIcon, "au-icon-lg", "au-icon-dim"));
            }
            card.Add(thumb);
            card.Add(Ui.Text(title.ToUpperInvariant(), "au-mapname"));
            return card;
        }

        /// <summary>
        /// A preview image cropped to the large frame's shape: top-left and bottom-right corners cut
        /// at 45° (<c>frame-fill-lg</c>, 20 px). Fills its parent and scales the image to cover it,
        /// cropping the overflow, like <c>scale-and-crop</c>. UI Toolkit has no masks, so the image is
        /// drawn as a textured hexagon.
        /// </summary>
        private sealed class CutCornerImage : VisualElement
        {
            private const float Cut = 20f;
            private readonly Sprite sprite;

            public CutCornerImage(Sprite image)
            {
                sprite = image;
                pickingMode = PickingMode.Ignore;
                style.position = Position.Absolute;
                style.left = 0;
                style.top = 0;
                style.right = 0;
                style.bottom = 0;
                generateVisualContent += Draw;
            }

            private void Draw(MeshGenerationContext context)
            {
                Rect r = contentRect;
                Texture2D texture = sprite != null ? sprite.texture : null;
                if (texture == null || r.width < 1f || r.height < 1f)
                    return;

                float c = Mathf.Min(Cut, r.width * 0.5f, r.height * 0.5f);
                var points = new[]
                {
                    new Vector2(c, 0f), new Vector2(r.width, 0f), new Vector2(r.width, r.height - c),
                    new Vector2(r.width - c, r.height), new Vector2(0f, r.height), new Vector2(0f, c),
                };

                // Cover the element: crop the image's longer side to the element's aspect, centred.
                Rect src = sprite.textureRect;
                float elementAspect = r.width / r.height;
                float imageAspect = src.width / src.height;
                if (imageAspect > elementAspect)
                {
                    float w = src.height * elementAspect;
                    src = new Rect(src.x + (src.width - w) * 0.5f, src.y, w, src.height);
                }
                else
                {
                    float h = src.width / elementAspect;
                    src = new Rect(src.x, src.y + (src.height - h) * 0.5f, src.width, h);
                }

                MeshWriteData mesh = context.Allocate(points.Length + 1, points.Length * 3, texture);
                mesh.SetNextVertex(MakeVertex(new Vector2(r.width * 0.5f, r.height * 0.5f), r, src, texture));
                foreach (Vector2 p in points)
                    mesh.SetNextVertex(MakeVertex(p, r, src, texture));
                // A fan from the centre, clockwise on screen.
                for (int i = 0; i < points.Length; i++)
                {
                    mesh.SetNextIndex(0);
                    mesh.SetNextIndex((ushort)(1 + i));
                    mesh.SetNextIndex((ushort)(1 + (i + 1) % points.Length));
                }
            }

            private static Vertex MakeVertex(Vector2 p, Rect r, Rect src, Texture2D texture)
            {
                // Texture v runs bottom to top; the element's y runs top to bottom.
                float u = (src.x + p.x / r.width * src.width) / texture.width;
                float v = (src.yMax - p.y / r.height * src.height) / texture.height;
                return new Vertex
                {
                    position = new Vector3(r.x + p.x, r.y + p.y, Vertex.nearZ),
                    tint = Color.white,
                    uv = new Vector2(u, v),
                };
            }
        }
    }
}
