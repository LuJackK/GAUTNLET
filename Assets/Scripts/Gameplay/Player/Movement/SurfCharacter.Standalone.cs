using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine.Rendering;
using Fragsurf.Combat;
using FishNet.Object;

namespace Fragsurf.Movement {

    // Simulation without a network session (a character placed in a scene with no NetworkManager
    // running): Update steps SimulationTick at the fixed rate itself.
    public partial class SurfCharacter {

        private float _standaloneSimulationAccumulator;

        private const int MaxStandaloneSimulationStepsPerFrame = 4;

        private void RunStandaloneSimulationIfNeeded() {
            if (!ShouldRunStandaloneSimulation())
                return;

            if (_inputCollector == null)
                return;

            if (!_inputCollector.enabled)
                _inputCollector.enabled = true;

            if (_playerAiming != null && !_playerAiming.enabled)
                _playerAiming.enabled = true;

            float simulationDelta = GetStandaloneSimulationDelta();
            _standaloneSimulationAccumulator = Mathf.Min(_standaloneSimulationAccumulator + Time.deltaTime,
                                                        simulationDelta * MaxStandaloneSimulationStepsPerFrame);

            int stepCount = 0;
            while (_standaloneSimulationAccumulator >= simulationDelta && stepCount < MaxStandaloneSimulationStepsPerFrame) {
                int nextFrame = Mathf.Max(_frameCounter, _moveData != null ? _moveData.frame + 1 : 0);
                _frameCounter = nextFrame + 1;

                InputFrame input = _inputCollector.GatherInput(nextFrame);
                _moveData = SimulationTick(_moveData, input, simulationDelta);
                _standaloneSimulationAccumulator -= simulationDelta;
                stepCount++;
            }
        }

        private bool ShouldRunStandaloneSimulation() {
            if (_networkedCharacter == null)
                return true;

            return !_networkedCharacter.IsClientInitialized && !_networkedCharacter.IsServerInitialized;
        }

        private static float GetStandaloneSimulationDelta() {
            if (Time.fixedDeltaTime > 0f)
                return Time.fixedDeltaTime;

            return 1f / 60f;
        }

    }

}
