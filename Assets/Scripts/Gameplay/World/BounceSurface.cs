using UnityEngine;

namespace Fragsurf.Movement {
    // Put this on the GameObject that holds a level collider to make it bouncy: a player touching
    // one of its bouncing faces is thrown off along that face's normal instead of stopping or
    // landing. The movement tick reads it (SurfController.TryBounce), so it is part of the
    // simulation: the values must be the same on every peer and must not change during a session.
    [DisallowMultipleComponent]
    public class BounceSurface : MonoBehaviour {
        [Tooltip("Speed off the surface when touched gently, for example when walking onto it (m/s). " +
                 "With the prefab's gravity, 14 m/s reaches about 4.8 m.")]
        [Min(1f)] public float minSpeed = 14f;
        [Tooltip("Fraction of the speed into the surface that is returned. 0 always launches at Min Speed; " +
                 "1 returns a fall at full speed, so each bounce reaches the height it was dropped from.")]
        [Range(0f, 1.5f)] public float bounciness = 0.8f;
        [Tooltip("Upper limit on the speed off the surface (m/s).")]
        [Min(1f)] public float maxSpeed = 30f;
        [Tooltip("Faces whose normal is within this angle of the object's up axis bounce; the others are " +
                 "ordinary geometry. 60 makes the top of a pad bounce and leaves its sides solid. 180 is every face.")]
        [Range(0f, 180f)] public float faceAngle = 60f;
        [Tooltip("A bounce gives back the air dash and the air jump, as landing does.")]
        public bool refreshAirMoves = true;

        public bool Bounces(Vector3 normal) => Vector3.Angle(transform.up, normal) <= faceAngle + 0.01f;

        public float LaunchSpeed(float impactSpeed) =>
            Mathf.Min(Mathf.Max(minSpeed, impactSpeed * bounciness), Mathf.Max(minSpeed, maxSpeed));
    }
}
