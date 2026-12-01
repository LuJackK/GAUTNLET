using System.Collections.Generic;
using FishNet.Object;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Fragsurf.Movement {
    // The stage's blast zone: an axis-aligned box around the level. A player whose position leaves
    // it is out (a ring-out) and respawns. Only the host checks, after each tick
    // (NetworkedCharacter.CheckBlastZoneServer); the simulation never reads it, so it is not part of
    // MoveData and changing it does not affect prediction.
    //
    // A scene may hold several: a player is out only once outside every one. A scene with none gets
    // one fitted around its level geometry (FitToLoadedScenes with the default margins), so every
    // map has a floor to fall out of. The box ignores the object's rotation and scale.
    [DisallowMultipleComponent]
    public class BlastZone : MonoBehaviour {
        // Margins of the fitted zone, in metres beyond the level geometry.
        public const float DefaultSideMargin = 15f;
        public const float DefaultBelowMargin = 10f;
        public const float DefaultAboveMargin = 40f;

        [Tooltip("Size of the box in metres, centred on this object. Rotation and scale are ignored.")]
        public Vector3 size = new Vector3(100f, 60f, 100f);

        public Bounds Bounds => new Bounds(transform.position, Abs(size));

        private static readonly List<BlastZone> Authored = new List<BlastZone>();
        private static bool _fittedValid;
        private static bool _hasFitted;
        private static Bounds _fitted;

        private void OnEnable() {
            if (!Authored.Contains(this))
                Authored.Add(this);
        }

        private void OnDisable() => Authored.Remove(this);

        private void OnDrawGizmos() {
            Bounds bounds = Bounds;
            Gizmos.color = new Color(1f, 0.25f, 0.1f, 0.9f);
            Gizmos.DrawWireCube(bounds.center, bounds.size);
        }

        /// <summary>
        /// True when <paramref name="position"/> is outside the blast zone of the loaded scenes:
        /// the authored zones if there are any, else the fitted one. False when there is no zone
        /// at all (no level geometry), so nobody is ever out by accident.
        /// </summary>
        public static bool IsOut(Vector3 position) {
            if (Authored.Count > 0)
                return IsOutOfAll(Authored, position);

            if (!_fittedValid) {
                _hasFitted = FitToLoadedScenes(out _fitted);
                _fittedValid = true;
                if (_hasFitted)
                    Debug.Log($"[BlastZone] No blast zone in the scene; fitted one around the level: centre {_fitted.center}, size {_fitted.size}.");
            }
            return _hasFitted && IsOut(_fitted, position);
        }

        /// <summary>The zone the host checks against, for tools and tests.</summary>
        public static bool TryGetActive(out Bounds zone, out bool authored) {
            authored = Authored.Count > 0;
            if (authored) {
                zone = Authored[0].Bounds;
                for (int i = 1; i < Authored.Count; i++) zone.Encapsulate(Authored[i].Bounds);
                return true;
            }
            IsOut(Vector3.zero);   // fits the zone if needed
            zone = _fitted;
            return _hasFitted;
        }

        // Out means strictly outside: a position exactly on a face is still in.
        public static bool IsOut(Bounds zone, Vector3 position) {
            Vector3 min = zone.min, max = zone.max;
            return position.x < min.x || position.x > max.x ||
                   position.y < min.y || position.y > max.y ||
                   position.z < min.z || position.z > max.z;
        }

        private static bool IsOutOfAll(List<BlastZone> zones, Vector3 position) {
            for (int i = 0; i < zones.Count; i++)
                if (zones[i] != null && !IsOut(zones[i].Bounds, position))
                    return false;
            return true;
        }

        /// <summary>The level's bounds grown by the margins: sideways on x and z, down and up on y.</summary>
        public static Bounds Expand(Bounds level, float side, float below, float above) {
            Vector3 min = level.min - new Vector3(side, below, side);
            Vector3 max = level.max + new Vector3(side, above, side);
            var zone = new Bounds();
            zone.SetMinMax(min, max);
            return zone;
        }

        /// <summary>
        /// Fits a zone around the solid level geometry of every loaded scene (see IsLevelGeometry),
        /// with the given margins. False when there is none.
        /// </summary>
        public static bool FitToLoadedScenes(out Bounds zone, float side = DefaultSideMargin,
                                             float below = DefaultBelowMargin, float above = DefaultAboveMargin) {
            Collider[] colliders = Object.FindObjectsByType<Collider>(FindObjectsSortMode.None);
            if (!TryGetLevelBounds(colliders, out Bounds level)) {
                zone = default;
                return false;
            }
            zone = Expand(level, side, below, above);
            return true;
        }

        public static bool TryGetLevelBounds(IEnumerable<Collider> colliders, out Bounds level) {
            level = default;
            bool any = false;
            foreach (Collider collider in colliders) {
                if (!IsLevelGeometry(collider))
                    continue;
                if (!any) {
                    level = collider.bounds;
                    any = true;
                } else {
                    level.Encapsulate(collider.bounds);
                }
            }
            return any;
        }

        // Static, solid, scene geometry: not a trigger, not moved by physics, not part of a
        // networked object (players, pickups) and not in DontDestroyOnLoad.
        public static bool IsLevelGeometry(Collider collider) {
            if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy || collider.isTrigger)
                return false;
            if (collider.attachedRigidbody != null && !collider.attachedRigidbody.isKinematic)
                return false;
            Scene scene = collider.gameObject.scene;
            if (!scene.IsValid() || scene.name == "DontDestroyOnLoad")
                return false;
            return collider.GetComponentInParent<NetworkObject>(true) == null;
        }

        private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        private static void InvalidateFitted() => _fittedValid = false;

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => InvalidateFitted();
        private static void OnSceneUnloaded(Scene scene) => InvalidateFitted();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() {
            Authored.Clear();
            _fittedValid = false;
            _hasFitted = false;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
        }

        /// <summary>Tests: forget the fitted zone so the next check fits it again.</summary>
        public static void InvalidateFittedForTests() => InvalidateFitted();
    }
}
