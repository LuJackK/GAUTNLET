using System.Collections.Generic;
using Fragsurf.Combat;
using Fragsurf.Movement;
using GAUNTLET.UI;
using NUnit.Framework;
using UnityEngine;

namespace Fragsurf.ReplayHarness {
    // Knockback mode (MovementConfig.combat): the launch formula, the values a hit carries to its
    // target, and the percentage colour. The launch itself is applied by NetworkedCharacter on the
    // host and is not covered here.
    public class KnockbackTests {
        private const float Dt = 1f / 64f;
        private readonly List<GameObject> _objects = new List<GameObject>();

        [TearDown]
        public void TearDown() {
            foreach (GameObject go in _objects) Object.DestroyImmediate(go);
            _objects.Clear();
        }

        ///// KnockbackMath /////

        [Test]
        public void Launch_AtZeroPercentIsTheBase() {
            Vector3 launch = KnockbackMath.Launch(0f, 7f, 0.18f, Vector3.forward, 1f);
            Assert.AreEqual(7f, launch.magnitude, 1e-5f);
            Assert.AreEqual(7f, launch.z, 1e-5f);
        }

        [Test]
        public void Launch_GrowsWithPercent() {
            float previous = -1f;
            for (int percent = 0; percent <= 300; percent += 10) {
                float strength = KnockbackMath.Launch(percent, 7f, 0.18f, Vector3.forward, 1f).magnitude;
                Assert.Greater(strength, previous, $"percent {percent}");
                previous = strength;
            }
            Assert.AreEqual(7f + 100f * 0.18f, KnockbackMath.Launch(100f, 7f, 0.18f, Vector3.forward, 1f).magnitude, 1e-4f);
        }

        [Test]
        public void Launch_NormalizesTheDirection() {
            Vector3 direction = new Vector3(3f, 4f, 0f);
            Vector3 launch = KnockbackMath.Launch(50f, 5f, 0.1f, direction, 1f);
            Assert.AreEqual(10f, launch.magnitude, 1e-4f, "the direction's length does not change the strength");
            Assert.AreEqual(0f, Vector3.Angle(direction, launch), 0.01f);
            Assert.AreEqual(Vector3.up * 5f, KnockbackMath.Launch(0f, 5f, 0.1f, Vector3.zero, 1f), "no direction launches up");
        }

        [Test]
        public void Launch_WeightDivides() {
            float standard = KnockbackMath.Launch(80f, 7f, 0.18f, Vector3.forward, 1f).magnitude;
            Assert.AreEqual(standard / 2f, KnockbackMath.Launch(80f, 7f, 0.18f, Vector3.forward, 2f).magnitude, 1e-4f);
            Assert.AreEqual(standard * 2f, KnockbackMath.Launch(80f, 7f, 0.18f, Vector3.forward, 0.5f).magnitude, 1e-4f);
        }

        [Test]
        public void Launch_IsNeverNegative() {
            Assert.AreEqual(0f, KnockbackMath.Strength(-50f, 0f, 1f, 1f));
            Assert.AreEqual(0f, KnockbackMath.Strength(0f, -3f, 0f, 1f));
        }

        [Test]
        public void Lifted_TiltsALevelDirectionUp() {
            Vector3 lifted = KnockbackMath.Lifted(new Vector3(0f, -2f, 5f), 30f);
            Assert.AreEqual(1f, lifted.magnitude, 1e-5f);
            Assert.AreEqual(30f, Vector3.Angle(Vector3.forward, lifted), 0.01f);
            Assert.Greater(lifted.y, 0f);
            Assert.AreEqual(Vector3.up, KnockbackMath.Lifted(Vector3.down, 30f), "no level part launches up");
        }

        [Test]
        public void FromYaw_FollowsTheLookYaw() {
            Vector3 right = KnockbackMath.FromYaw(90f, 0f);
            Assert.AreEqual(1f, right.x, 1e-5f);
            Assert.AreEqual(0f, right.y, 1e-5f);
            Vector3 lifted = KnockbackMath.FromYaw(90f, 25f);
            Assert.AreEqual(25f, Vector3.Angle(Vector3.right, lifted), 0.01f);
        }

        [Test]
        public void AddPercent_AddsAndClamps() {
            Assert.AreEqual(12f, KnockbackMath.AddPercent(0f, 12f));
            Assert.AreEqual(30f, KnockbackMath.AddPercent(30f, -5f), "a hit never removes percentage");
            Assert.AreEqual(KnockbackMath.MaxPercent, KnockbackMath.AddPercent(990f, 50f));
        }

        [Test]
        public void CodeDefaults_KeepHealthModeAndGiveThePunchKnockbackValues() {
            MovementConfig config = new MovementConfig();
            Assert.AreEqual(CombatMode.Health, config.combat.mode);
            Assert.Greater(config.heavyMeleeHitbox.percent, 0f);
            Assert.Greater(config.heavyMeleeHitbox.launchBase, 0f);
            Assert.Greater(config.heavyMeleeHitbox.launchScaling, 0f);
        }

        ///// Charge punch /////

        [Test]
        public void ChargeFromLungeDuration_ReadsBackTheCharge() {
            ChargePunchConfig punch = new MovementConfig().experimental.chargePunch;
            const float baseSpeed = 30f, baseDuration = 0.4f;
            foreach (float share in new[] { 0f, 0.5f, 0.8f }) {
                punch.speedShare = share;
                for (float charge = 0f; charge <= 1.0001f; charge += 0.125f) {
                    float speed = baseSpeed, duration = baseDuration;
                    punch.Resolve(charge, ref speed, ref duration);
                    Assert.AreEqual(charge, punch.ChargeFromLungeDuration(baseSpeed, baseDuration, duration), 1e-3f,
                                    $"share {share}, charge {charge}");
                }
            }
            punch.speedShare = 1f;
            Assert.AreEqual(0f, punch.ChargeFromLungeDuration(baseSpeed, baseDuration, baseDuration), "speed share 1 cannot be read back");
        }

        [Test]
        public void ChargePunch_LaunchScaleFollowsTheCharge() {
            ChargePunchConfig punch = new ChargePunchConfig { launchScale = new Vector2(1f, 1.4f) };
            Assert.AreEqual(1f, punch.LaunchScale(0f), 1e-5f);
            Assert.AreEqual(1.2f, punch.LaunchScale(0.5f), 1e-5f);
            Assert.AreEqual(1.4f, punch.LaunchScale(1f), 1e-5f);
        }

        ///// Blasts in Knockback mode /////

        private GameObject Box(string name, Vector3 position, Vector3 size, bool trigger = false) {
            GameObject go = new GameObject(name);
            go.transform.position = position;
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.size = size;
            box.isTrigger = trigger;
            _objects.Add(go);
            return go;
        }

        private SurfCharacter CreateCharacter(out Vector3 floorTop) {
            Vector3 position = new Vector3(0f, 300f, 0f);
            floorTop = new Vector3(0f, 294f, 0f);
            Box("KnockbackFloor", floorTop + Vector3.down * 0.5f, new Vector3(100f, 1f, 100f));
            GameObject root = new GameObject("KnockbackCharacter");
            _objects.Add(root);
            root.SetActive(false);
            root.transform.position = position;
            GameObject view = new GameObject("View");
            view.transform.SetParent(root.transform, false);
            PlayerAiming aiming = view.AddComponent<PlayerAiming>();
            aiming.bodyTransform = view.transform;
            aiming.enabled = false;
            SurfCharacter character = root.AddComponent<SurfCharacter>();
            character.viewTransform = view.transform;
            character.playerRotationTransform = view.transform;
            character.enemyLayerMask = 1;
            root.SetActive(true);
            character.enabled = false;
            Physics.SyncTransforms();
            return character;
        }

        private struct TakenHit {
            public HitboxDefinition definition;
            public Vector3 direction;
            public float scale;
        }

        [Test]
        public void Rocket_InKnockbackModeHandsTheTargetItsPercentDirectionAndFalloff() {
            SurfCharacter character = CreateCharacter(out Vector3 floorTop);
            MovementConfig config = character.movementConfig;
            config.combat.mode = CombatMode.Knockback;
            RocketConfig rocket = config.experimental.rocket;
            rocket.enabled = true;

            GameObject target = Box("Target", floorTop + new Vector3(2f, 0.5f, 0f), Vector3.one, trigger: true);
            List<TakenHit> hits = new List<TakenHit>();
            target.AddComponent<Hurtbox>().OnTakeHit += hitbox => hits.Add(new TakenHit {
                definition = hitbox.definition, direction = hitbox.launchDirection, scale = hitbox.launchScale
            });
            Physics.SyncTransforms();

            // Fired straight down from 6 m up; it lands 2 m from the target.
            int frame = 0;
            character.SimulationTick(character.moveData, InputFrame.Create(++frame, 1, InputFrame.BTN_ROCKET, 0, 0, InputFrame.BTN_ROCKET, 0f, 90f), Dt, true);
            float fallSpeed = 0f;
            int guard = 0;
            while (character.moveData.rocketActive && guard++ < 300) {
                fallSpeed = character.moveData.velocity.y;
                character.SimulationTick(character.moveData, InputFrame.Create(++frame, 1, 0, 0, 0, 0, 0f, 90f), Dt, true);
            }
            Assert.IsFalse(character.moveData.rocketActive);
            Assert.Greater(character.moveData.velocity.y, fallSpeed + 4f, "the firer's own push is unchanged");

            Assert.AreEqual(1, hits.Count, "a blast with no damage value still hits in Knockback mode");
            TakenHit hit = hits[0];
            Assert.AreEqual(rocket.percent, hit.definition.percent);
            Assert.AreEqual(rocket.launchBase, hit.definition.launchBase);
            Assert.AreEqual(rocket.launchScaling, hit.definition.launchScaling);
            Assert.AreEqual(1f, hit.direction.magnitude, 1e-4f);
            Assert.Greater(hit.direction.x, 0f, "away from the blast");
            Assert.Greater(hit.direction.y, 0f, "lifted");
            Assert.Less(hit.scale, 1f, "falls off away from the centre");
            Assert.GreaterOrEqual(hit.scale, rocket.knockbackFalloff);
        }

        ///// Display /////

        [Test]
        public void DamageHeat_RunsFromWhiteToDarkRed() {
            Assert.AreEqual(Color.white, DamageHeat.Evaluate(0f, 150f));
            Color full = DamageHeat.Evaluate(150f, 150f);
            Assert.AreEqual(full, DamageHeat.Evaluate(400f, 150f), "stays dark red past full");
            Assert.Greater(full.r, full.g + 0.4f);
            Assert.Less(full.r, 0.8f, "darker than plain red");

            float previousBlue = 2f, previousGreen = 2f;
            for (int percent = 0; percent <= 150; percent += 5) {
                Color c = DamageHeat.Evaluate(percent, 150f);
                Assert.LessOrEqual(c.g, previousGreen + 1e-5f, $"percent {percent}");
                Assert.LessOrEqual(c.b, previousBlue + 1e-5f, $"percent {percent}");
                previousGreen = c.g;
                previousBlue = c.b;
            }
            Assert.AreEqual("42%", DamageHeat.Format(42.7f));
        }
    }
}
