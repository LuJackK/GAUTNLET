using UnityEngine;

namespace GAUNTLET.Networking
{
    /// <summary>
    /// Marker for valid player spawn locations.
    /// </summary>
    public class SpawnPoint : MonoBehaviour
    {
        /// <summary>A spawn point any player may use.</summary>
        public const int AnyTeam = -1;

        [Tooltip("-1: anyone spawns here. 0 to 3: in a team match, only that team does. Ignored in a free-for-all.")]
        [SerializeField] private int team = AnyTeam;
        [SerializeField] private bool drawGizmo = true;
        [SerializeField] private Color gizmoColor = Color.green;

        public int Team => team;

        private void OnDrawGizmos()
        {
            if (!drawGizmo)
                return;

            Gizmos.color = gizmoColor;
            Gizmos.DrawSphere(transform.position, 0.25f);
            Gizmos.DrawLine(transform.position, transform.position + transform.forward * 1.25f);
        }
    }
}
