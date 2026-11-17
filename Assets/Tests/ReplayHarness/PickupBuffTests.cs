using System.Collections.Generic;
using System.Reflection;
using Fragsurf.Combat;
using Fragsurf.Movement;
using GAUNTLET.Gameplay.Pickups;
using NUnit.Framework;
using UnityEngine;

namespace Fragsurf.ReplayHarness {
    // Pickup buffs (PickupBuffs, PickupBuffConfig), the pickup's fitted trigger, and claiming a
    // pickup by punching it. What a shield or a parry break does to a hit is decided by the host
    // in NetworkedCharacter; here only the state those decisions read and change is covered.
    public class PickupBuffTests {
        private const float Dt = 1f / 64f;
        private readonly List<Object> _objects = new List<Object>();
        private int _frame;

        [TearDown]
        public void TearDown() {
            foreach (Object o in _objects) if (o != null) Object.DestroyImmediate(o);
            _objects.Clear();
        }

        ///// The buff state by itself /////

        [Test]
        public void TimedBuff_RunsOutAndRefreshTopsItUp() {
            MoveData s = new MoveData();
            PickupBuffs.Grant(s, PickupBuffKind.MeleeCooldown, 1f, 0f);
            Assert.IsTrue(PickupBuffs.MeleeCooldownActive(s));
            for (int i = 0; i < 32; i++) PickupBuffs.Tick(s, Dt);
            Assert.AreEqual(0.5f, s.meleeCooldownBuffTimer, 0.0001f);

            PickupBuffs.Grant(s, PickupBuffKind.MeleeCooldown, 1f, 0f);
            Assert.AreEqual(1f, s.meleeCooldownBuffTimer, "refresh tops up, it does not add");
            PickupBuffs.Grant(s, PickupBuffKind.MeleeCooldown, 1f, 0f, PickupBuffStacking.Add);
            Assert.AreEqual(2f, s.meleeCooldownBuffTimer, "add stacks the time");

            for (int i = 0; i < 129; i++) PickupBuffs.Tick(s, Dt);
            Assert.IsFalse(PickupBuffs.MeleeCooldownActive(s));
        }

        [Test]
        public void ZeroDuration_HasNoTimeLimit() {
            MoveData s = new MoveData();
            PickupBuffs.Grant(s, PickupBuffKind.ParryBreak, 0f, 1f);
            for (int i = 0; i < 6400; i++) PickupBuffs.Tick(s, Dt);
            Assert.IsTrue(PickupBuffs.ParryBreakActive(s));
            Assert.AreEqual(1, s.parryBreakCharges);
        }

        [Test]
        public void ChargeBuff_EndsWithItsChargesOrItsTime() {
            MoveData s = new MoveData();
            PickupBuffs.Grant(s, PickupBuffKind.Shield, 30f, 2f);
            Assert.IsTrue(PickupBuffs.AbsorbHit(s));
            Assert.IsTrue(PickupBuffs.ShieldActive(s));
            Assert.IsTrue(PickupBuffs.AbsorbHit(s));
            Assert.IsFalse(PickupBuffs.ShieldActive(s), "out of charges");
            Assert.IsFalse(PickupBuffs.AbsorbHit(s));
            Assert.AreEqual(0f, s.shieldTimer);

            PickupBuffs.Grant(s, PickupBuffKind.Shield, 1f, 2f);
            for (int i = 0; i < 65; i++) PickupBuffs.Tick(s, Dt);
            Assert.IsFalse(PickupBuffs.ShieldActive(s), "out of time");
            Assert.AreEqual(0, s.shieldCharges);
        }

        [Test]
        public void Cap_LimitsStackedFuelAndCharges() {
            MoveData s = new MoveData();
            for (int i = 0; i < 4; i++)
                PickupBuffs.Grant(s, PickupBuffKind.Jetpack, 0f, 6f, PickupBuffStacking.Add, 12f);
            Assert.AreEqual(12f, s.jetpackFuel);
            for (int i = 0; i < 4; i++)
                PickupBuffs.Grant(s, PickupBuffKind.Shield, 0f, 1f, PickupBuffStacking.Add, 3f);
            Assert.AreEqual(3, s.shieldCharges);
        }

        [Test]
        public void Rates_OnlyChangeWhileTheBuffIsActive() {
            PickupBuffConfig config = new PickupBuffConfig { meleeCooldownMultiplier = 0.5f, parryCooldownMultiplier = 0.25f, parryDurationMultiplier = 2f };
            MoveData s = new MoveData();
            Assert.AreEqual(1f, PickupBuffs.MeleeCooldownRate(s, config));
            Assert.AreEqual(1f, PickupBuffs.ParryCooldownRate(s, config));
            Assert.AreEqual(1f, PickupBuffs.ParryDurationScale(s, config));
            PickupBuffs.Grant(s, PickupBuffKind.MeleeCooldown, 5f, 0f);
            PickupBuffs.Grant(s, PickupBuffKind.ParryBoost, 5f, 0f);
            Assert.AreEqual(2f, PickupBuffs.MeleeCooldownRate(s, config));
            Assert.AreEqual(4f, PickupBuffs.ParryCooldownRate(s, config));
            Assert.AreEqual(2f, PickupBuffs.ParryDurationScale(s, config));
        }

        ///// Jetpack fuel, on the bare motor /////

        private sealed class Motor : ISurfControllable {
            public MoveData moveData { get; set; }
            public MoveType moveType => moveData.moveType;
            public Collider collider { get; set; }
            public GameObject groundObject { get; set; }
            public Vector3 forward => Vector3.forward;
            public Vector3 right => Vector3.right;
            public Vector3 up => Vector3.up;
            public Vector3 baseVelocity => Vector3.zero;
        }

        private GameObject Box(string name, Vector3 position, Vector3 size, bool trigger = false) {
            GameObject go = new GameObject(name);
            go.transform.position = position;
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.size = size;
            box.isTrigger = trigger;
            _objects.Add(go);
            return go;
        }

        [Test]
        public void Jetpack_RequiringFuel_OnlyThrustsWithFuelAndBurnsIt() {
            Box("Floor", new Vector3(0f, -0.5f, 0f), new Vector3(200f, 1f, 200f));
            GameObject player = Box("Motor", new Vector3(0f, 1f, 0f), new Vector3(1f, 2f, 1f), true);
            Motor motor = new Motor {
                collider = player.GetComponent<Collider>(),
                moveData = new MoveData { origin = new Vector3(0f, 1f, 0f), grounded = true, stamina = 3f, canAirDash = true, jumpTimer = 1f }
            };
            MovementConfig config = new MovementConfig();
            JetpackConfig jetpack = config.experimental.jetpack;
            jetpack.enabled = true;
            jetpack.requiresFuel = true;
            SurfController controller = new SurfController();
            Physics.SyncTransforms();
            MoveData s = motor.moveData;

            void Tick() { controller.ProcessMovement(motor, config, Dt); s.wishJumpDown = false; }

            s.wishJump = s.wishJumpDown = true;
            for (int i = 0; i < 20; i++) Tick();
            Assert.IsFalse(s.grounded);
            Assert.AreEqual(0f, s.jetpackTimer, "no fuel, no jetpack");
            Assert.IsFalse(s.jetpackUsed);

            PickupBuffs.Grant(s, PickupBuffKind.Jetpack, 0f, 0.5f);
            Tick();
            Assert.Greater(s.jetpackTimer, 0f, "fuel in the air starts it");
            int ticks = 1;
            while (s.jetpackFuel > 0f && ticks++ < 200) Tick();
            Assert.AreEqual(0.5f / Dt, ticks, 1.001f, "thrust burns the fuel in real time");
            Tick();
            Assert.AreEqual(0f, s.jetpackTimer, "out of fuel, it stops");
        }

        ///// On a full character /////

        // A character with a punch hitbox and no network components, in the air above its own
        // floor. Without a NetworkedCharacter it resolves punches itself, like the host does.
        private SurfCharacter CreateCharacter() {
            Vector3 position = new Vector3(0f, 300f, 0f);
            Box("BuffFloor", position + Vector3.down * 6.5f, new Vector3(100f, 1f, 100f));
            GameObject root = new GameObject("BuffCharacter");
            _objects.Add(root);
            root.SetActive(false);
            root.transform.position = position;
            GameObject view = new GameObject("View");
            view.transform.SetParent(root.transform, false);
            PlayerAiming aiming = view.AddComponent<PlayerAiming>();
            aiming.bodyTransform = view.transform;
            aiming.enabled = false;
            GameObject hitbox = new GameObject("MeleeHitbox");
            hitbox.transform.SetParent(root.transform, false);
            hitbox.AddComponent<Hitbox>();
            SurfCharacter character = root.AddComponent<SurfCharacter>();
            character.viewTransform = view.transform;
            character.playerRotationTransform = view.transform;
            character.enemyLayerMask = 1 << 30;
            root.SetActive(true);
            character.enabled = false;
            Physics.SyncTransforms();
            return character;
        }

        private MoveData Step(SurfCharacter character, byte buttons, byte justPressed = 0) {
            InputFrame input = InputFrame.Create(++_frame, 1, buttons, 0, 0, justPressed, 0f, 0f);
            return character.SimulationTick(character.moveData, input, Dt, true);
        }

        private void StartLunge(SurfCharacter character) {
            int guard = 0;
            while (character.moveData.meleeState != MoveData.MeleeState.Charging && guard++ < 400)
                Step(character, InputFrame.BTN_MELEE);
            Step(character, 0);
            Assert.AreEqual(MoveData.MeleeState.Lunging, character.moveData.meleeState);
        }

        private void FinishMelee(SurfCharacter character) {
            int guard = 0;
            while (character.moveData.moveType == MoveType.HeavyMelee && guard++ < 800)
                Step(character, 0);
            Assert.AreEqual(MoveType.Walk, character.moveData.moveType);
        }

        private int TicksUntil(SurfCharacter character, System.Func<bool> done) {
            int ticks = 0;
            while (!done() && ticks++ < 2000) Step(character, 0);
            return ticks;
        }

        [Test]
        public void MeleeCooldownBuff_ShortensTheCooldown() {
            SurfCharacter character = CreateCharacter();
            MovementConfig config = character.movementConfig;
            config.heavyMeleeCooldown = 2f;
            config.pickupBuffs.meleeCooldownMultiplier = 0.5f;

            StartLunge(character);
            FinishMelee(character);
            int plain = TicksUntil(character, () => character.moveData.meleeCooldownTimer <= 0f);
            Assert.AreEqual(2f / Dt, plain, 2f);

            PickupBuffs.Grant(character.moveData, PickupBuffKind.MeleeCooldown, 0f, 0f);
            StartLunge(character);
            FinishMelee(character);
            int buffed = TicksUntil(character, () => character.moveData.meleeCooldownTimer <= 0f);
            Assert.AreEqual(1f / Dt, buffed, 2f, "half the cooldown");
        }

        [Test]
        public void ParryBoost_LengthensTheWindowAndShortensTheCooldown() {
            SurfCharacter character = CreateCharacter();
            MovementConfig config = character.movementConfig;
            config.parryDuration = 0.5f;
            config.parryCooldown = 2f;
            config.pickupBuffs.parryDurationMultiplier = 2f;
            config.pickupBuffs.parryCooldownMultiplier = 0.5f;

            Step(character, InputFrame.BTN_BLOCK, InputFrame.BTN_BLOCK);
            Assert.AreEqual(0.5f, character.moveData.parryTimer, 0.0001f);
            int plain = TicksUntil(character, () => character.moveData.parryCooldownTimer <= 0f);
            Assert.AreEqual(2f / Dt, plain, 2f);

            PickupBuffs.Grant(character.moveData, PickupBuffKind.ParryBoost, 0f, 0f);
            Step(character, InputFrame.BTN_BLOCK, InputFrame.BTN_BLOCK);
            Assert.AreEqual(1f, character.moveData.parryTimer, 0.0001f, "twice the window");
            int buffed = TicksUntil(character, () => character.moveData.parryCooldownTimer <= 0f);
            Assert.AreEqual(1f / Dt, buffed, 2f, "half the cooldown");
        }

        [Test]
        public void ParryBreak_LastsForTheLungeAndIsSpentWhenItEnds() {
            SurfCharacter character = CreateCharacter();
            character.movementConfig.heavyMeleeCooldown = 0f;
            PickupBuffs.Grant(character.moveData, PickupBuffKind.ParryBreak, 0f, 1f);

            StartLunge(character);
            Assert.IsTrue(character.PunchBreaksParry, "the charge is there while the hit can land");
            FinishMelee(character);
            Assert.IsFalse(character.PunchBreaksParry, "one punch per charge, hit or miss");
            Assert.AreEqual(0, character.moveData.parryBreakCharges);

            character.movementConfig.pickupBuffs.parryBreakSpentOnMiss = false;
            PickupBuffs.Grant(character.moveData, PickupBuffKind.ParryBreak, 0f, 1f);
            StartLunge(character);
            FinishMelee(character);
            Assert.AreEqual(1, character.moveData.parryBreakCharges, "a miss keeps the charge when configured to");
        }

        [Test]
        public void ShieldAndParryHelpers_ChangeTheVictimsState() {
            SurfCharacter character = CreateCharacter();
            Assert.IsFalse(character.TryAbsorbHitWithShield());
            PickupBuffs.Grant(character.moveData, PickupBuffKind.Shield, 0f, 1f);
            Assert.IsTrue(character.TryAbsorbHitWithShield());
            Assert.IsFalse(character.TryAbsorbHitWithShield(), "one hit per charge");

            Step(character, InputFrame.BTN_BLOCK, InputFrame.BTN_BLOCK);
            Assert.IsTrue(character.IsParrying);
            character.BreakParry();
            Assert.IsFalse(character.IsParrying);
            Step(character, 0);
            Assert.IsFalse(character.IsParrying, "a broken parry stays down");
        }

        [Test]
        public void Buffs_AreLostOnRespawnUnlessKept() {
            SurfCharacter character = CreateCharacter();
            PickupBuffs.Grant(character.moveData, PickupBuffKind.Shield, 0f, 2f);
            PickupBuffs.Grant(character.moveData, PickupBuffKind.Jetpack, 0f, 4f);
            MoveData respawned = character.BuildRespawnState(Vector3.zero, 0f, 0f);
            Assert.AreEqual(0, respawned.shieldCharges);
            Assert.AreEqual(0f, respawned.jetpackFuel);

            character.movementConfig.pickupBuffs.keepOnDeath = true;
            respawned = character.BuildRespawnState(Vector3.zero, 0f, 0f);
            Assert.AreEqual(2, respawned.shieldCharges);
            Assert.AreEqual(4f, respawned.jetpackFuel);
        }

        ///// The pickup in the world /////

        private static void SetField(object target, string name, object value) {
            System.Type type = target.GetType();
            FieldInfo field = null;
            while (type != null && field == null) {
                field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
                type = type.BaseType;
            }
            Assert.IsNotNull(field, name);
            field.SetValue(target, value);
        }

        private PickupDefinition Definition(PickupBuffKind buff, PickupClaimMode mode) {
            BuffPickupEffectDefinition effect = ScriptableObject.CreateInstance<BuffPickupEffectDefinition>();
            SetField(effect, "buff", buff);
            PickupDefinition definition = ScriptableObject.CreateInstance<PickupDefinition>();
            SetField(definition, "effect", effect);
            SetField(definition, "claimMode", mode);
            _objects.Add(effect);
            _objects.Add(definition);
            return definition;
        }

        // A pickup with the placeholder model: a capsule 1 m tall and 0.5 m across.
        private PickupWorldItem CreatePickup(Vector3 position, PickupDefinition definition) {
            GameObject root = new GameObject("TestPickup");
            _objects.Add(root);
            root.SetActive(false);
            root.transform.position = position;
            GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Object.DestroyImmediate(visual.GetComponent<Collider>());
            visual.transform.SetParent(root.transform, false);
            visual.transform.localScale = Vector3.one * 0.5f;
            PickupWorldItem item = root.AddComponent<PickupWorldItem>();
            root.SetActive(true);
            item.Initialize(definition, null);
            Physics.SyncTransforms();
            return item;
        }

        [Test]
        public void Trigger_IsTheModelPlusItsBob() {
            PickupWorldItem item = CreatePickup(new Vector3(50f, 300f, 0f), Definition(PickupBuffKind.Shield, PickupClaimMode.TouchOrPunch));
            Collider[] colliders = item.GetComponents<Collider>();
            Assert.AreEqual(1, colliders.Length);
            CapsuleCollider capsule = (CapsuleCollider)colliders[0];
            Assert.IsTrue(capsule.isTrigger);
            Assert.AreEqual(1, capsule.direction);
            Assert.AreEqual(0.25f, capsule.radius, 0.001f, "as wide as the model");
            Assert.AreEqual(1f + 2f * 0.12f, capsule.height, 0.001f, "as tall as the model and its bob");
            Assert.AreEqual(0f, capsule.center.magnitude, 0.001f);
        }

        [Test]
        public void Punch_ClaimsAPunchOnlyPickupThatTouchDoesNot() {
            SurfCharacter character = CreateCharacter();
            character.movementConfig.heavyMeleeCooldown = 0f;
            Vector3 ahead = character.moveData.origin + Vector3.forward * 6f;
            PickupWorldItem item = CreatePickup(ahead, Definition(PickupBuffKind.Shield, PickupClaimMode.Punch));
            int consumed = 0;
            item.Consumed += _ => consumed++;

            item.SendMessage("OnTriggerEnter", character.collider);
            Assert.AreEqual(0, consumed, "walking into it does nothing");

            StartLunge(character);
            FinishMelee(character);
            Assert.AreEqual(1, consumed, "the punch claims it");
            Assert.IsTrue(PickupBuffs.ShieldActive(character.moveData));
        }

        [Test]
        public void Touch_ClaimsATouchPickupThatPunchDoesNot() {
            SurfCharacter character = CreateCharacter();
            PickupWorldItem item = CreatePickup(character.moveData.origin + Vector3.forward * 6f,
                                                Definition(PickupBuffKind.Jetpack, PickupClaimMode.Touch));
            int consumed = 0;
            item.Consumed += _ => consumed++;

            Assert.IsFalse(item.TryPunch(character));
            Assert.AreEqual(0, consumed);
            item.SendMessage("OnTriggerEnter", character.collider);
            Assert.AreEqual(1, consumed);
            Assert.IsTrue(PickupBuffs.HasJetpackFuel(character.moveData));
        }
    }
}
