using UnityEngine;
using FishNet.Object;
using GAUNTLET.UI;

namespace Fragsurf.Movement {

    public class LocalInputCollector : MonoBehaviour {

        private struct BufferedInputState {
            public byte Buttons;
            public sbyte StickX;
            public sbyte StickY;
            public float Yaw;
            public float Pitch;
        }

        // Presses that take their look direction from the frame they were pressed on, and
        // held charges that take it from the frame they were released on.
        private const byte AimedPressButtons = InputFrame.BTN_DASH | InputFrame.BTN_MELEE | InputFrame.BTN_ROCKET | InputFrame.BTN_SLAM;
        private const byte ChargeButtons = InputFrame.BTN_MELEE | InputFrame.BTN_SLAM;

        private byte _prevButtons;
        private NetworkObject _networkObject;
        private PlayerAiming _playerAiming;
        private BufferedInputState _bufferedState;
        private BufferedInputState _pendingDirectionalState;
        private BufferedInputState _pendingReleaseDirectionalState;
        private byte _pendingPressedButtons;
        private byte _pendingJustPressed;
        private bool _hasPendingDirectionalState;
        private bool _hasPendingReleaseDirectionalState;

        private void Awake() {
            _networkObject = GetComponent<NetworkObject>();
            _playerAiming = GetComponentInChildren<PlayerAiming>(true);
            if (_networkObject == null) {
                Debug.LogWarning("[LocalInputCollector] NetworkObject not found on this GameObject.", this);
            }

            SampleBufferedState();
        }

        private void OnEnable() {
            SampleBufferedState();
        }

        private void Update() {
            SampleBufferedState();
        }

        public InputFrame GatherInput(int frame) {
            byte justPressed = _pendingJustPressed;
            bool usePressDirectionalSnapshot = _hasPendingDirectionalState
                && (justPressed & AimedPressButtons) != 0;
            byte buttons = (byte)(_bufferedState.Buttons | _pendingPressedButtons);
            bool useReleaseDirectionalSnapshot = !usePressDirectionalSnapshot
                && _hasPendingReleaseDirectionalState
                && (buttons & ChargeButtons) == 0;
            BufferedInputState state = usePressDirectionalSnapshot
                ? _pendingDirectionalState
                : (useReleaseDirectionalSnapshot ? _pendingReleaseDirectionalState : _bufferedState);
            _pendingPressedButtons = 0;
            _pendingJustPressed = 0;
            _hasPendingDirectionalState = false;
            _hasPendingReleaseDirectionalState = false;

            int characterObjectId = (_networkObject != null) ? _networkObject.ObjectId : -1;
            return InputFrame.Create(
                frame,
                characterObjectId,
                buttons,
                state.StickX,
                state.StickY,
                justPressed,
                state.Yaw,
                state.Pitch
            );
        }

        public void ResetState(bool preserveHeldButtons = false) {
            _pendingPressedButtons = 0;
            _pendingJustPressed = 0;
            _hasPendingDirectionalState = false;
            _hasPendingReleaseDirectionalState = false;
            _bufferedState = default;
            _pendingDirectionalState = default;
            _pendingReleaseDirectionalState = default;
            _prevButtons = preserveHeldButtons ? ReadCurrentButtons() : (byte)0;
            SampleBufferedState();
        }

        private void SampleBufferedState() {
            if (UIRoot.BlocksGameplay) {
                _bufferedState = default;
                _pendingDirectionalState = default;
                _pendingReleaseDirectionalState = default;
                _pendingPressedButtons = 0;
                _pendingJustPressed = 0;
                _hasPendingDirectionalState = false;
                _hasPendingReleaseDirectionalState = false;
                _prevButtons = 0;
                return;
            }

            BufferedInputState state = default;
            state.Buttons = ReadCurrentButtons();
            state.StickX = AxisByte(KeyBindings.MoveAxis(GameAction.MoveLeft, GameAction.MoveRight));
            state.StickY = AxisByte(KeyBindings.MoveAxis(GameAction.MoveBack, GameAction.MoveForward));
            ReadCurrentLook(out state.Yaw, out state.Pitch);

            byte justPressed = (byte)(state.Buttons & ~_prevButtons);
            if (justPressed != 0) {
                _pendingPressedButtons |= justPressed;
                _pendingJustPressed |= justPressed;
                if ((justPressed & AimedPressButtons) != 0) {
                    _pendingDirectionalState = state;
                    _hasPendingDirectionalState = true;
                }
            }

            byte justReleased = (byte)(_prevButtons & ~state.Buttons);
            if ((justReleased & ChargeButtons) != 0) {
                _pendingReleaseDirectionalState = state;
                _hasPendingReleaseDirectionalState = true;
            }

            _bufferedState = state;
            _prevButtons = state.Buttons;
        }

        private void ReadCurrentLook(out float yaw, out float pitch) {
            yaw = transform.eulerAngles.y;
            pitch = 0f;

            // Look angles come from PlayerAiming, never from the rendered camera transform.
            if (_playerAiming != null) {
                yaw = _playerAiming.Yaw;
                pitch = _playerAiming.Pitch;
            }
        }

        private static sbyte AxisByte(float value) {
            return (sbyte)Mathf.RoundToInt(Mathf.Clamp(value, -1f, 1f) * 127f);
        }

        // Keys come from the player's bindings (KeyBindings; Settings > Controls), defaults
        // W A S D, Space, Left Shift, Left Ctrl, Q, F, E or right mouse, R.
        private static byte ReadCurrentButtons() {
            byte buttons = 0;
            if (KeyBindings.Held(GameAction.Jump))   buttons |= InputFrame.BTN_JUMP;
            if (KeyBindings.Held(GameAction.Dash))   buttons |= InputFrame.BTN_DASH;
            if (KeyBindings.Held(GameAction.Melee))  buttons |= InputFrame.BTN_MELEE;
            if (KeyBindings.Held(GameAction.Crouch)) buttons |= InputFrame.BTN_CROUCH;
            if (KeyBindings.Held(GameAction.Block))  buttons |= InputFrame.BTN_BLOCK;
            // Experimental abilities.
            if (KeyBindings.Held(GameAction.Rocket)) buttons |= InputFrame.BTN_ROCKET;
            if (KeyBindings.Held(GameAction.Slam))   buttons |= InputFrame.BTN_SLAM;
            return buttons;
        }
    }
}
