using System;

namespace Fragsurf.Movement {

    /// <summary>What <see cref="InputSanitizer.Sanitize"/> had to change or refuse in a frame.</summary>
    [Flags]
    public enum InputCorrection : byte {
        None = 0,
        /// <summary>A stick axis was -128, outside [-127, 127].</summary>
        Stick = 1 << 0,
        /// <summary>The pitch was outside the range the camera allows.</summary>
        Pitch = 1 << 1,
        /// <summary>The yaw was outside [-180, 180] degrees and was wrapped.</summary>
        Yaw = 1 << 2,
        /// <summary>A button was "just pressed" without being held.</summary>
        JustPressed = 1 << 3,
        /// <summary>A button bit no input uses was set.</summary>
        UnknownButtons = 1 << 4,
        /// <summary>The frame names another character. It is not corrected: the caller refuses it.</summary>
        WrongCharacter = 1 << 5,
    }

    /// <summary>
    /// Brings an <see cref="InputFrame"/> into the range a real client can produce. The server
    /// runs it on every remote client's input before simulating it, and the owner runs it on its
    /// own input before predicting, so both sides simulate the same frame.
    ///
    /// A frame that a legitimate client produced comes out unchanged (tests pin this), so this
    /// never alters prediction or what <c>SimulationTick</c> computes for valid input.
    /// </summary>
    public static class InputSanitizer {
        /// <summary>
        /// The pitch limit, in hundredths of a degree. PlayerAiming clamps the camera to
        /// [-89, 89] (minYRotation and maxYRotation on the player prefab); a test checks that
        /// the prefab stays inside this.
        /// </summary>
        public const short MaxPitch100 = 8900;
        /// <summary>Yaw is quantized from [-180, 180] degrees.</summary>
        public const short MaxYaw100 = 18000;
        public const sbyte MaxStick = 127;
        public const byte KnownButtons = InputFrame.BTN_JUMP | InputFrame.BTN_DASH | InputFrame.BTN_MELEE |
                                         InputFrame.BTN_CROUCH | InputFrame.BTN_BLOCK | InputFrame.BTN_ROCKET |
                                         InputFrame.BTN_SLAM;

        public static InputCorrection Sanitize(ref InputFrame input, int expectedCharacterObjectId) {
            InputCorrection corrections = InputCorrection.None;

            if (input.characterObjectId != expectedCharacterObjectId)
                corrections |= InputCorrection.WrongCharacter;

            if (input.stickX < -MaxStick) { input.stickX = -MaxStick; corrections |= InputCorrection.Stick; }
            if (input.stickY < -MaxStick) { input.stickY = -MaxStick; corrections |= InputCorrection.Stick; }

            if (input.lookPitch100 > MaxPitch100) { input.lookPitch100 = MaxPitch100; corrections |= InputCorrection.Pitch; }
            else if (input.lookPitch100 < -MaxPitch100) { input.lookPitch100 = -MaxPitch100; corrections |= InputCorrection.Pitch; }

            if (input.lookYaw100 > MaxYaw100 || input.lookYaw100 < -MaxYaw100) {
                input.lookYaw100 = WrapYaw100(input.lookYaw100);
                corrections |= InputCorrection.Yaw;
            }

            if ((input.buttons & ~KnownButtons) != 0) {
                input.buttons &= KnownButtons;
                corrections |= InputCorrection.UnknownButtons;
            }
            if ((input.justPressed & ~input.buttons) != 0) {
                input.justPressed &= input.buttons;
                corrections |= InputCorrection.JustPressed;
            }

            return corrections;
        }

        /// <summary>Wraps a yaw in hundredths of a degree into [-18000, 18000).</summary>
        public static short WrapYaw100(int yaw100) {
            int full = MaxYaw100 * 2;
            int wrapped = ((yaw100 + MaxYaw100) % full + full) % full - MaxYaw100;
            return (short)wrapped;
        }
    }

    /// <summary>
    /// Counts the frames one connection sent that had to be corrected or refused. A legitimate
    /// client sends none, so the threshold only has to absorb nothing; it is there so one odd
    /// frame does not cost anyone their session.
    /// </summary>
    public sealed class InputViolationCounter {
        public const int DefaultKickThreshold = 30;

        public int Threshold { get; }
        public int Count { get; private set; }
        public InputCorrection Seen { get; private set; }

        public InputViolationCounter(int threshold = DefaultKickThreshold) {
            Threshold = Math.Max(1, threshold);
        }

        /// <summary>Records a frame. True exactly once: on the frame that reaches the threshold.</summary>
        public bool Add(InputCorrection corrections) {
            if (corrections == InputCorrection.None)
                return false;
            Seen |= corrections;
            Count++;
            return Count == Threshold;
        }
    }
}
