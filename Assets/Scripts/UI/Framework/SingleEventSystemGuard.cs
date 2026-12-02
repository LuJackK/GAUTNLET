using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;

namespace GAUNTLET.UI
{
    /// <summary>
    /// Owns the one EventSystem the game uses. It is created at startup, survives every scene
    /// load, and any EventSystem a scene brings along is switched off in its favour.
    ///
    /// Scenes do not need an EventSystem of their own. Relying on scene ones is what used to
    /// leave the Escape menu unclickable: a map without one had nothing to deliver clicks, and
    /// when the menu's and a map's were both alive during a scene change, the survivor could be
    /// the one in the scene that was about to unload.
    /// </summary>
    public static class SingleEventSystemGuard
    {
        private static EventSystem persistent;

        /// <summary>The persistent EventSystem, created on first use.</summary>
        public static EventSystem Ensure()
        {
            if (persistent == null)
            {
                GameObject go = new GameObject("EventSystem (persistent)");
                Object.DontDestroyOnLoad(go);
                persistent = go.AddComponent<EventSystem>();
                // With no actions assigned the module uses the Input System's default UI actions.
                go.AddComponent<InputSystemUIInputModule>();
            }

            bool disabledAny = false;
            EventSystem[] systems = Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None);
            for (int i = 0; i < systems.Length; i++)
            {
                EventSystem other = systems[i];
                if (other == persistent || !other.enabled)
                    continue;

                // Only the components are switched off: the object may carry other things.
                foreach (BaseInputModule module in other.GetComponents<BaseInputModule>())
                    module.enabled = false;
                other.enabled = false;
                disabledAny = true;
            }

            // Enabling a scene's EventSystem made it UI Toolkit's active one, and disabling it
            // cleared that to null rather than handing it back. The persistent one keeps sending
            // navigation (WASD, arrows) to the panel, whose handler then throws a
            // NullReferenceException in PanelEventHandler.ProcessImguiEvents. Re-enabling the
            // persistent one registers it again.
            if (disabledAny)
            {
                persistent.enabled = false;
                persistent.enabled = true;
            }

            return persistent;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Initialize()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Ensure();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            Ensure();
        }
    }
}
