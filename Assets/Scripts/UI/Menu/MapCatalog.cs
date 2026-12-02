using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAUNTLET.UI
{
    /// <summary>
    /// The maps the main menu offers to host, with their display names and preview images, set in
    /// the Inspector on the MenuController object in <c>MenuScreen</c>. <see cref="MapSelectScreen"/>
    /// draws them. (This was MapSelectScreen, a uGUI screen; the file keeps its GUID so the scene's
    /// list survives.)
    /// </summary>
    [AddComponentMenu("GAUNTLET/UI/Map Catalog")]
    public class MapCatalog : MonoBehaviour
    {
        [Serializable]
        public class MapOption
        {
            public string displayName = "Map";
            [Tooltip("16:9 works best; shown on the map's card.")]
            public Sprite previewImage;
            public string sceneName = "Map1-a";
        }

        [Header("Maps")]
        [SerializeField] private List<MapOption> maps = new List<MapOption>();
        [Tooltip("Add a Random card after the maps (when there are two or more).")]
        [SerializeField] private bool offerRandom = true;

        public bool OfferRandom => offerRandom;

        /// <summary>The maps with a scene name, in Inspector order.</summary>
        public List<MapOption> SelectableMaps()
        {
            var result = new List<MapOption>();
            foreach (MapOption map in maps)
                if (map != null && !string.IsNullOrEmpty(map.sceneName))
                    result.Add(map);
            return result;
        }

        public bool HasSelectableMaps => SelectableMaps().Count > 0;
    }
}
