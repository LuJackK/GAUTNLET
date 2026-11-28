using System.Collections.Generic;
using Fragsurf.Movement;
using UnityEngine;

namespace Fragsurf.Combat {

    public enum KnockbackTestAttack { Punch, Rocket, Slam }

    // A gym pad for feeling launches (Knockback mode). Stepping on it sets the player's
    // percentage and launches them along the pad's forward axis, with the launch values of a
    // real attack read from the player's own config, through the same path as a real hit
    // (NetworkedCharacter.TestLaunchServer). Host only, like hits. The readout is
    // GAUNTLET.UI.KnockbackTestPanel. Built into the gym by BlockoutKit (KNOCKBACK station).
    [RequireComponent(typeof(BoxCollider))]
    public sealed class KnockbackTestPad : MonoBehaviour {
        [Tooltip("Whose launch values to use: the player's punch hitbox, or the rocket or slam config.")]
        public KnockbackTestAttack attack = KnockbackTestAttack.Punch;
        [Tooltip("The player's percentage at the moment of the launch. It stays at this value afterwards.")]
        [Range(0f, 300f)] public float percent = 100f;
        [Tooltip("Degrees above level. Below zero uses the attack's own: the punch hitbox's launchAngle, 45 for rocket and slam.")]
        public float upAngle = -1f;
        [Tooltip("Multiplies the launch, like a charged punch (1.4 at full charge).")]
        public float scale = 1f;
        [Tooltip("Seconds before the same player can be launched by this pad again.")]
        public float rearmSeconds = 1f;

        private const float BlastAngle = 45f;
        private readonly Dictionary<int, float> _lastLaunch = new Dictionary<int, float>();

        private void Reset() {
            GetComponent<BoxCollider>().isTrigger = true;
        }

        private void OnTriggerEnter(Collider other) {
            NetworkedCharacter target = other.GetComponentInParent<NetworkedCharacter>();
            if (target == null || !target.IsServerInitialized)
                return;
            SurfCharacter character = target.GetComponent<SurfCharacter>();
            if (character == null || character.movementConfig == null)
                return;

            int id = target.ObjectId;
            float now = Time.time;
            if (_lastLaunch.TryGetValue(id, out float last) && now - last < rearmSeconds)
                return;

            Resolve(character, out float launchBase, out float launchScaling, out float ownAngle);
            Vector3 direction = KnockbackMath.Lifted(transform.forward, upAngle >= 0f ? upAngle : ownAngle);
            string source = $"{attack} pad {percent:0}%{(Mathf.Approximately(scale, 1f) ? "" : $" x{scale:0.##}")}";
            if (target.TestLaunchServer(percent, launchBase, launchScaling, direction, scale, source))
                _lastLaunch[id] = now;
        }

        private void Resolve(SurfCharacter character, out float launchBase, out float launchScaling, out float angle) {
            MovementConfig config = character.movementConfig;
            switch (attack) {
                case KnockbackTestAttack.Rocket:
                    launchBase = config.experimental.rocket.launchBase;
                    launchScaling = config.experimental.rocket.launchScaling;
                    angle = BlastAngle;
                    return;
                case KnockbackTestAttack.Slam:
                    launchBase = config.experimental.slam.launchBase;
                    launchScaling = config.experimental.slam.launchScaling;
                    angle = BlastAngle;
                    return;
                default:
                    // The hitbox component's own definition is what a real punch uses.
                    HitboxDefinition definition = character.meleeHitbox != null ? character.meleeHitbox.definition : config.heavyMeleeHitbox;
                    launchBase = definition.launchBase;
                    launchScaling = definition.launchScaling;
                    angle = definition.launchAngle;
                    return;
            }
        }
    }
}
