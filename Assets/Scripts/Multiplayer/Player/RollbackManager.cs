using UnityEngine;

namespace Fragsurf.Movement {

    // Predicted-state history for one character. FishNet owns replay: its reconcile callback
    // restores a baseline here, and its Replicate(Replayed) calls advance from it.
    public class RollbackManager : MonoBehaviour {
        [SerializeField] private SurfCharacter _character;

        private RollbackStateHistory _predictedStateHistory;
        private int _currentTick = InputFrame.InvalidFrame;

        public int CurrentTick => _currentTick;
        public int RollbackCount { get; private set; }
        public int LastCorrectedTick { get; private set; } = InputFrame.InvalidFrame;

        public void Initialize(SurfCharacter character, bool recordInitialState = true) {
            _character = character;
            _predictedStateHistory = new RollbackStateHistory();
            _currentTick = (recordInitialState && _character != null && _character.moveData != null)
                ? _character.moveData.frame
                : InputFrame.InvalidFrame;
            RollbackCount = 0;
            LastCorrectedTick = InputFrame.InvalidFrame;

            if (recordInitialState && _character != null && _character.moveData != null && _character.moveData.frame != InputFrame.InvalidFrame)
                _predictedStateHistory.Record(_character.moveData.frame, _character.moveData);
        }

        public void SimulatePredictedTick(InputFrame input, float deltaTime, bool allowGameplaySideEffects = true) {
            if (!CanSimulate() || !input.IsValid || !_character.IsSimulationReady)
                return;

            _character.moveData = _character.SimulationTick(_character.moveData, input, deltaTime, allowGameplaySideEffects);
            _currentTick = input.frame;
            _predictedStateHistory.Record(input.frame, _character.moveData);
        }

        public void RestoreAuthoritativeState(MoveData correctedState) {
            if (!CanSimulate() || correctedState == null || correctedState.frame < 0)
                return;

            if (_currentTick > correctedState.frame)
                RollbackCount++;
            _character.LoadState(correctedState);
            _currentTick = correctedState.frame;
            LastCorrectedTick = correctedState.frame;
            _predictedStateHistory.Record(_currentTick, _character.moveData);
        }

        public bool TryGetPredictedState(int tick, out MoveData state) {
            if (_predictedStateHistory == null) {
                state = null;
                return false;
            }

            return _predictedStateHistory.TryGet(tick, out state);
        }

        private bool CanSimulate() {
            return _character != null && _predictedStateHistory != null;
        }
    }
}
