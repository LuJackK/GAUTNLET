using System;
using GAUNTLET.Networking;
using UnityEngine;

namespace Fragsurf.Movement {
    /// <summary>
    /// Whether the paired capture tool (<see cref="SessionCaptureCoordinator"/>, which opens TCP
    /// listeners on every address, and <see cref="NetcodeTraceRecorder"/>, which starts writer
    /// threads) may run in this process. It only exists in the editor and development builds.
    /// A dedicated server (-server, or a Unity Dedicated Server build) is reachable from the
    /// internet, so there it also needs -diagnostics. Players, LAN hosts and the editor are
    /// unchanged, so the LAN capture workflow (MOVEMENT_DETERMINISM_PHASE1_RUNBOOK.md) still works.
    /// </summary>
    public static class DiagnosticsPolicy {
        public const string Flag = "-diagnostics";

        private static bool? _allowed;

        public static bool Allowed {
            get {
                if (!_allowed.HasValue)
                    _allowed = Application.isEditor || IsAllowed(Environment.GetCommandLineArgs(), DedicatedServer.IsServerBuild);
                return _allowed.Value;
            }
        }

        /// <summary>True when the build has the capture tool at all.</summary>
        public static bool CompiledIn {
            get {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                return true;
#else
                return false;
#endif
            }
        }

        /// <summary>The rule, for tests: a server needs -diagnostics, anything else does not.</summary>
        public static bool IsAllowed(string[] args, bool serverBuild) {
            bool server = serverBuild, flag = false;
            if (args != null) {
                foreach (string arg in args) {
                    if (string.Equals(arg, "-server", StringComparison.OrdinalIgnoreCase)) server = true;
                    else if (string.Equals(arg, Flag, StringComparison.OrdinalIgnoreCase)) flag = true;
                }
            }
            return !server || flag;
        }
    }
}
