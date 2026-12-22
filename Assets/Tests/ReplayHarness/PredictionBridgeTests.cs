using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FishNet.Managing;
using FishNet.Managing.Predicting;
using FishNet.Object;
using FishNet.Object.Prediction;
using FishNet.Object.Prediction.Delegating;
using FishNet.Transporting;
using Fragsurf.Combat;
using Fragsurf.Movement;
using GAUNTLET.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Fragsurf.ReplayHarness {

    /// <summary>
    /// Prediction, rollback, input-sanitization, epoch-isolation, side-effect-isolation,
    /// and live server/client socket reconciliation bridges.
    /// </summary>
    public class PredictionBridgeTests {
        private TestHarness _h;
        private bool _oldAutoCreate;
        private NetworkManager _socketServer;
        private NetworkManager _socketClient;
        private Action _sendSocketInput;

        [SetUp]
        public void SetUp() {
            _h = new TestHarness();
            _oldAutoCreate = PlayerSpawnService.AutoCreateEnabled;
        }

        [UnityTearDown]
        public IEnumerator TearDown() {
            if (_socketClient != null && _sendSocketInput != null)
                _socketClient.TimeManager.OnTick -= _sendSocketInput;
            _sendSocketInput = null;
            _socketClient = null;
            _socketServer = null;
            yield return _h.DisposeNetworkedAndScenes();
            PlayerSpawnService.AutoCreateEnabled = _oldAutoCreate;
        }

        [TestCase(0f)]
        [TestCase(1f)]
        public void ReconcileRestoresOnce_ThenFishNetReplayMatchesCleanForwardSim(float correction) {
            NetworkManager manager = _h.CreateNetworkManager("RollbackManagerTest", out _);
            NetworkedCharacter nc = _h.CreateNetworkedCharacter(out SurfCharacter character, out RollbackManager rollback, out var service);
            character.moveData.frame = 0;
            character.moveData.origin = Vector3.up * 100f;
            character.moveData.velocity = new Vector3(2f, 3f, 4f);
            rollback.Initialize(character);

            var inputs = new Dictionary<int, InputFrame>();
            for (int tick = 1; tick <= 12; tick++) {
                inputs[tick] = InputFrame.Create(tick, nc.ObjectId, 0, 40, 100, 0, 20f, 0f);
                rollback.SimulatePredictedTick(inputs[tick], TestHarness.Dt60, allowGameplaySideEffects: false);
            }

            MoveData present = character.moveData.Clone();
            Assert.IsTrue(rollback.TryGetPredictedState(4, out MoveData baseline));
            baseline.origin.x += correction;
            character.moveData = baseline;
            NetworkedCharacterReconcileData packet = TestHarness.WireRoundTrip(service.BuildReconcileData(900), manager);
            packet.SetTick(4); // Server clock differs from owner's input clock.
            character.moveData = present;

            service.ApplyReconcile(packet, TestHarness.Dt60);
            Assert.AreEqual(4, rollback.CurrentTick, "Reconcile must restore without running a nested replay.");
            Assert.AreEqual(baseline.origin, character.moveData.origin);

            // Replay through FishNet's own Replicate_Replay_Authoritative dispatcher.
            InputFrame last = default;
            bool hasLast = false;
            MethodInfo replay = typeof(NetworkBehaviour)
                .GetMethod("Replicate_Replay_Authoritative", BindingFlags.Instance | BindingFlags.NonPublic)
                .MakeGenericMethod(typeof(NetworkedCharacterReplicateData));
            Type historyType = replay.GetParameters()[2].ParameterType;
            object history = Activator.CreateInstance(historyType);
            Type entryType = historyType.GetGenericArguments()[0];
            ReplicateUserLogicDelegate<NetworkedCharacterReplicateData> logic = (data, state, channel) =>
                service.RunReplicate(data, state, TestHarness.Dt60, ref last, ref hasLast);

            for (int tick = 5; tick <= 12; tick++) {
                var wireInput = TestHarness.WireRoundTrip(new NetworkedCharacterReplicateData(inputs[tick]), manager);
                object entry = Activator.CreateInstance(entryType, wireInput, Channel.Unreliable, (uint)tick, true);
                historyType.GetMethod("Add").Invoke(history, new[] { entry });
                replay.Invoke(nc, new object[] { (uint)tick, logic, history });
                Assert.AreEqual(tick, character.moveData.frame);
                Assert.AreEqual(tick, rollback.CurrentTick);
            }

            MoveData replayed = character.moveData.Clone();
            character.LoadState(baseline);
            rollback.Initialize(character);
            for (int tick = 5; tick <= 12; tick++)
                rollback.SimulatePredictedTick(inputs[tick], TestHarness.Dt60, allowGameplaySideEffects: false);

            TestHarness.AssertMoveDataEqual(character.moveData, replayed);
        }

        [Test]
        public void InputResolutionAndSanitizer_HandleMissingForgedAndValidFrames() {
            const int entityId = 7;
            InputFrame previous = InputFrame.Create(7, entityId, InputFrame.BTN_DASH, 45, 127, InputFrame.BTN_DASH, 123f, -12f);

            // Missing input repeats held controls with press edges cleared.
            var missing = default(NetworkedCharacterReplicateData);
            missing.SetTick(8);
            Assert.IsTrue(NetworkedCharacterPredictionReconcileService.TryResolveInput(missing, ReplicateState.Ticked, previous, entityId, out InputFrame resolved));
            Assert.AreEqual(8, resolved.frame);
            Assert.AreEqual(previous.buttons, resolved.buttons);
            Assert.AreEqual(previous.lookYaw100, resolved.lookYaw100);
            Assert.Zero(resolved.justPressed);

            // Created input keeps press edges and rejects a mismatched entity.
            InputFrame pressed = InputFrame.Create(7, entityId, InputFrame.BTN_BLOCK, 0, 0, InputFrame.BTN_BLOCK, 0f, 0f);
            var created = new NetworkedCharacterReplicateData(pressed);
            created.SetTick(8);
            Assert.IsTrue(NetworkedCharacterPredictionReconcileService.TryResolveInput(created, ReplicateState.Created | ReplicateState.Replayed, InputFrame.Empty(), entityId, out resolved));
            Assert.AreEqual(InputFrame.BTN_BLOCK, resolved.justPressed);
            created.Input.characterObjectId++;
            Assert.IsFalse(NetworkedCharacterPredictionReconcileService.TryResolveInput(created, ReplicateState.Created, InputFrame.Empty(), entityId, out _));

            // Sanitizer leaves valid frames untouched and clamps/strips forged values.
            var rng = new System.Random(1234);
            for (int i = 0; i < 500; i++) {
                byte buttons = (byte)(rng.Next(0, 256) & InputSanitizer.KnownButtons);
                byte just = (byte)(rng.Next(0, 256) & buttons);
                InputFrame valid = InputFrame.Create(i, entityId, buttons,
                    (sbyte)rng.Next(-127, 128), (sbyte)rng.Next(-127, 128), just,
                    (float)(rng.NextDouble() * 720.0 - 360.0),
                    Mathf.Clamp((float)(rng.NextDouble() * 180.0 - 90.0), -89f, 89f));
                InputFrame copy = valid;
                Assert.AreEqual(InputCorrection.None, InputSanitizer.Sanitize(ref copy, entityId));
                Assert.AreEqual(valid.ToString(), copy.ToString());
            }

            var forged = new InputFrame {
                frame = 10, characterObjectId = entityId,
                stickX = sbyte.MinValue, stickY = sbyte.MinValue,
                lookPitch100 = 12000, lookYaw100 = 27000,
                buttons = 0x80 | InputFrame.BTN_JUMP,
                justPressed = InputFrame.BTN_JUMP | InputFrame.BTN_DASH
            };
            InputCorrection corrections = InputSanitizer.Sanitize(ref forged, entityId);
            Assert.AreEqual(InputCorrection.Stick | InputCorrection.Pitch | InputCorrection.Yaw |
                            InputCorrection.UnknownButtons | InputCorrection.JustPressed, corrections);
            Assert.AreEqual(-127, forged.stickX);
            Assert.AreEqual(InputSanitizer.MaxPitch100, forged.lookPitch100);
            Assert.AreEqual(-9000, forged.lookYaw100);
            Assert.AreEqual(InputFrame.BTN_JUMP, forged.buttons);
            Assert.AreEqual(InputFrame.BTN_JUMP, forged.justPressed);

            var wrongOwner = InputFrame.Create(1, 99, 0, 0, 0, 0, 0f, 0f);
            Assert.AreEqual(InputCorrection.WrongCharacter, InputSanitizer.Sanitize(ref wrongOwner, entityId));

            // Violation counter asks for a kick exactly once at threshold.
            var counter = new InputViolationCounter(3);
            Assert.IsFalse(counter.Add(InputCorrection.None));
            Assert.IsFalse(counter.Add(InputCorrection.Pitch));
            Assert.IsFalse(counter.Add(InputCorrection.Stick));
            Assert.IsTrue(counter.Add(InputCorrection.Yaw));
            Assert.IsFalse(counter.Add(InputCorrection.Yaw));
        }

        [Test]
        public void OldMovementEpoch_CannotReconcileOrReplayNewLife() {
            _h.CreateNetworkManager("EpochManager", out _);
            NetworkedCharacter nc = _h.CreateNetworkedCharacter(out SurfCharacter character, out RollbackManager rollback, out var service);
            InputFrame input = InputFrame.Create(1, nc.ObjectId, 0, 0, 100, 0, 0f, 0f);
            for (int tick = 1; tick <= 4; tick++) {
                input.frame = tick;
                rollback.SimulatePredictedTick(input, TestHarness.Dt60, false);
            }

            NetworkedCharacterReconcileData oldPacket = service.BuildReconcileData(4);
            Assert.IsTrue(nc.AcceptMovementEpoch(1));
            character.LoadState(character.BuildRespawnState(new Vector3(30f, 100f, 40f), 0f, 0f));
            rollback.Initialize(character);
            MoveData spawned = character.moveData.Clone();

            service.ApplyReconcile(oldPacket, TestHarness.Dt60);
            InputFrame last = default;
            bool hasLast = false;
            var staleInput = new NetworkedCharacterReplicateData(InputFrame.Create(5, nc.ObjectId, 0, 0, 100, 0, 0f, 0f), movementEpoch: 0);
            staleInput.SetTick(5);
            service.RunReplicate(staleInput, ReplicateState.Replayed | ReplicateState.Created, TestHarness.Dt60, ref last, ref hasLast);

            TestHarness.AssertMoveDataEqual(spawned, character.moveData);
            Assert.IsFalse(rollback.TryGetPredictedState(4, out _));
        }

        [Test]
        public void ReplayPass_SuppressesMeleeAndBlastSideEffects() {
            SurfCharacter character = _h.CreateCharacter(position: new Vector3(0f, 200f, 0f), withFloor: true, floorDrop: 6f);
            var hbObj = new GameObject("MeleeHitbox");
            hbObj.transform.SetParent(character.transform, false);
            Hitbox hitbox = hbObj.AddComponent<Hitbox>();
            hitbox.definition = new HitboxDefinition { shape = ShapeType.Sphere, radius = 3f };
            hitbox.targetLayer = 1;
            character.meleeHitbox = hitbox;

            int meleeHits = 0;
            GameObject meleeTarget = _h.Box("MeleeTarget", character.moveData.origin + Vector3.forward, Vector3.one, trigger: true);
            meleeTarget.AddComponent<Hurtbox>().OnTakeHit += _ => meleeHits++;

            int blastHits = 0;
            GameObject blastTarget = _h.Box("BlastTarget", new Vector3(2f, 194.5f, 0f), Vector3.one, trigger: true);
            blastTarget.AddComponent<Hurtbox>().OnTakeHit += _ => blastHits++;
            Physics.SyncTransforms();

            // 1) Melee lunge replay must not hit; authoritative hits once; follow-up replay does not repeat.
            MoveData lunge = character.moveData.Clone();
            lunge.moveType = MoveType.HeavyMelee;
            lunge.meleeState = MoveData.MeleeState.Lunging;
            lunge.velocity = Vector3.forward * 15f;
            InputFrame input = InputFrame.Create(10, 1, 0, 0, 0, 0, 0f, 0f);

            MoveData replayed = character.SimulationTick(lunge.Clone(), input, TestHarness.Dt60, allowGameplaySideEffects: false);
            Assert.IsFalse(replayed.hasHitTarget);
            Assert.Zero(meleeHits);

            MoveData auth = character.SimulationTick(lunge.Clone(), input, TestHarness.Dt60, allowGameplaySideEffects: true);
            Assert.IsTrue(auth.meleeHitResolved);
            Assert.AreEqual(1, meleeHits);

            character.SimulationTick(auth.Clone(), InputFrame.Create(11, 1, 0, 0, 0, 0, 0f, 0f), TestHarness.Dt60, allowGameplaySideEffects: false);
            Assert.AreEqual(1, meleeHits);

            // 2) Rocket blast hits once authoritatively and never during replay, while replay matches state.
            character.LoadState(character.BuildRespawnState(new Vector3(0f, 200f, 0f), 0f, 90f));
            character.movementConfig.experimental.rocket.enabled = true;
            _h.Step(character, TestHarness.Dt64, InputFrame.BTN_ROCKET, InputFrame.BTN_ROCKET, pitch: 90f, sideEffects: true);
            MoveData fired = character.moveData.Clone();
            int firedFrame = _h.LastFrame;
            int ticks = 0;
            while (character.moveData.rocketActive && ticks++ < 300)
                _h.Step(character, TestHarness.Dt64, pitch: 90f, sideEffects: true);
            Assert.AreEqual(1, blastHits);
            MoveData authExploded = character.moveData.Clone();

            character.moveData = fired.Clone();
            for (int i = 1; i <= ticks; i++)
                character.SimulationTick(character.moveData, InputFrame.Create(firedFrame + i, 1, 0, 0, 0, 0, 0f, 90f), TestHarness.Dt64, allowGameplaySideEffects: false);
            Assert.AreEqual(1, blastHits, "Replay must not hit blast targets again.");
            Assert.AreEqual(authExploded.origin, character.moveData.origin);
            Assert.AreEqual(authExploded.velocity, character.moveData.velocity);
        }

        [UnityTest]
        public IEnumerator ConnectedSocket_ReplaysCleanlyUnderLatency_AndSyncsRespawnAndBuffs() {
            PlayerSpawnService.AutoCreateEnabled = false;
            if (PlayerSpawnService.Instance != null)
                Object.DestroyImmediate(PlayerSpawnService.Instance.gameObject);

            _socketServer = _h.CreateNetworkManager("RollbackServer", out _);
            _socketClient = _h.CreateNetworkManager("RollbackClient", out _);
            NetworkObject prefab = _h.CreateNetworkedCharacterPrefab(gravity: 0f);
            _socketServer.SpawnablePrefabs.AddObject(prefab);
            _socketClient.SpawnablePrefabs.AddObject(prefab);

            ushort port = TestHarness.FreeUdpPort();
            Assert.IsTrue(_socketServer.ServerManager.StartConnection(port));
            yield return TestHarness.Until(() => _socketServer.ServerManager.Started, "server start");
            Assert.IsTrue(_socketClient.ClientManager.StartConnection("127.0.0.1", port));
            yield return TestHarness.Until(() => _socketServer.ServerManager.Clients.Values.Any(c => c.LoadedStartScenes(true)), "client handshake");

            var conn = _socketServer.ServerManager.Clients.Values.First(c => c.LoadedStartScenes(true));
            NetworkObject serverNob = Object.Instantiate(prefab, new Vector3(0f, 100f, 0f), Quaternion.identity);
            _h.Track(serverNob.gameObject);
            serverNob.gameObject.SetActive(true);
            _socketServer.ServerManager.Spawn(serverNob, conn);
            _socketServer.SceneManager.AddOwnerToDefaultScene(serverNob);
            NetworkedCharacter serverPlayer = serverNob.GetComponent<NetworkedCharacter>();
            serverPlayer.Character.enabled = false;
            serverPlayer.ApplyAuthoritativeSpawnPoseServer(new Vector3(0f, 100f, 0f), Quaternion.identity);

            yield return TestHarness.Until(() => _socketClient.ClientManager.Objects.Spawned.Values.Any(o => o.IsOwner), "client spawn");
            NetworkedCharacter clientPlayer = _socketClient.ClientManager.Objects.Spawned.Values.First(o => o.IsOwner).GetComponent<NetworkedCharacter>();
            _h.Track(clientPlayer.gameObject);
            clientPlayer.Character.enabled = false;
            Assert.IsTrue(clientPlayer.IsOwner && !clientPlayer.IsServerInitialized);

            // Replace local input polling with a deterministic forward stream.
            var normalTick = (Action)Delegate.CreateDelegate(typeof(Action), clientPlayer,
                typeof(NetworkedCharacter).GetMethod("TimeManager_OnTick", BindingFlags.Instance | BindingFlags.NonPublic));
            _socketClient.TimeManager.OnTick -= normalTick;
            MethodInfo runInputs = typeof(NetworkedCharacter).GetMethod("RunInputs", BindingFlags.Instance | BindingFlags.NonPublic);
            _sendSocketInput = () => {
                int tick = (int)_socketClient.TimeManager.LocalTick;
                InputFrame input = InputFrame.Create(tick, clientPlayer.ObjectId, 0, 0, 127, 0, 0f, 0f);
                runInputs.Invoke(clientPlayer, new object[] {
                    new NetworkedCharacterReplicateData(input, clientPlayer.MovementEpoch), ReplicateState.Invalid, Channel.Unreliable
                });
            };
            _socketClient.TimeManager.OnTick += _sendSocketInput;
            yield return TestHarness.Until(() => clientPlayer.MovementEpoch == 1 && clientPlayer.ReconcilePacketsReceived > 5, "initial reconcile");

            // Enable simulated latency/loss/reorder and verify replay steps exactly one tick per frame.
            var latency = _socketClient.TransportManager.LatencySimulator;
            latency.SetLatency(60);
            latency.SetOutOfOrder(0.1);
            latency.SetPacketLoss(0.05);
            latency.SetEnabled(true);
            // Let pre-epoch-1 inputs age out of FishNet's history before asserting every replay tick advances.
            yield return new WaitForSecondsRealtime(0.4f);

            var failures = new List<string>();
            int checkedReplayTicks = 0;
            bool monitor = true, checking = false;
            float beforeTimer = 0f;
            PredictionManager prediction = _socketClient.GetComponent<PredictionManager>();
            prediction.OnPreReplicateReplay += (local, _) => {
                checking = monitor && clientPlayer.IsBehaviourReconciling &&
                           clientPlayer.LastCorrectedTick == (int)prediction.ClientStateTick;
                if (!checking) return;
                if (clientPlayer.CurrentMoveFrame != (int)local - 1 && failures.Count < 5)
                    failures.Add($"Before replay {local}: state was {clientPlayer.CurrentMoveFrame}.");
                beforeTimer = clientPlayer.CurrentMoveData.jumpTimer;
            };
            prediction.OnPostReplicateReplay += (local, _) => {
                if (!checking) return;
                checkedReplayTicks++;
                if (clientPlayer.CurrentMoveFrame != (int)local && failures.Count < 5)
                    failures.Add($"After replay {local}: state was {clientPlayer.CurrentMoveFrame}.");
                float advanced = clientPlayer.CurrentMoveData.jumpTimer - beforeTimer;
                if (Mathf.Abs(advanced - (float)_socketClient.TimeManager.TickDelta) > 0.00001f && failures.Count < 5)
                    failures.Add($"Replay {local} advanced timer by {advanced}.");
            };

            Vector3 startPos = serverPlayer.CurrentPosition;
            yield return TestHarness.Until(() => checkedReplayTicks >= 20 && serverPlayer.CurrentPosition.z > startPos.z + 0.1f, "delayed owner replay");
            Assert.IsEmpty(failures, string.Join("\n", failures));

            // Respawn epoch + server-granted upgrade + pickup buffs must cross the real wire.
            monitor = false;
            MoveData serverState = serverPlayer.CurrentMoveData;
            serverState.maxStaminaBonus = 2f;
            serverPlayer.ApplyAuthoritativeSpawnPoseServer(new Vector3(30f, 100f, 40f), Quaternion.identity);
            PickupBuffs.Grant(serverPlayer.CurrentMoveData, PickupBuffKind.Shield, 0f, 2f);
            PickupBuffs.Grant(serverPlayer.CurrentMoveData, PickupBuffKind.Jetpack, 0f, 4f);
            PickupBuffs.Grant(serverPlayer.CurrentMoveData, PickupBuffKind.MeleeCooldown, 0f, 0f);

            yield return TestHarness.Until(
                () => clientPlayer.MovementEpoch == 2
                   && clientPlayer.CurrentPosition.x > 29f
                   && clientPlayer.CurrentMoveData.shieldCharges == 2
                   && Mathf.Approximately(clientPlayer.CurrentMoveData.jetpackFuel, 4f),
                "respawn epoch and buffs sync");

            Assert.AreEqual(2f, clientPlayer.CurrentMoveData.maxStaminaBonus);
            Assert.AreEqual(PickupBuffs.Unlimited, clientPlayer.CurrentMoveData.meleeCooldownBuffTimer);

            // Let epoch-1 inputs age out before monitoring post-respawn replays.
            yield return new WaitForSecondsRealtime(0.4f);
            checkedReplayTicks = 0;
            monitor = true;
            yield return TestHarness.Until(() => checkedReplayTicks >= 15, "post-respawn replay");
            Assert.IsEmpty(failures, string.Join("\n", failures));
            Assert.Greater(clientPlayer.CurrentPosition.x, 29f, "Stale-epoch traffic must not undo respawn.");
        }
    }
}
