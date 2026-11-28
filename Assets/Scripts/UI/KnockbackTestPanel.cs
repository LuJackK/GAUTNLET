using System.Collections.Generic;
using Fragsurf.Movement;
using UnityEngine;

namespace GAUNTLET.UI {

    // The gym's knockback readout (Knockback mode). For every launch of the local player (a hit
    // or a KnockbackTestPad) it shows the launch speed, percentage and hitstun, then measures the flight:
    // highest point above the start, level distance from the start, and time until landing.
    // On a host, [ and ] lower and raise the local player's percentage by 10 and \ resets it,
    // so a real punch from another player can be tried at any percentage. Lives on the gym's
    // KNOCKBACK station (BlockoutKit); does nothing in a scene without one.
    public sealed class KnockbackTestPanel : MonoBehaviour {
        private const int HistoryLength = 6;
        private const float MaxFlightSeconds = 10f;
        // A position jump bigger than this in one frame is a respawn, not a flight.
        private const float TeleportDistance = 30f;
        private const float PercentStep = 10f;

        private sealed class Flight {
            public string source;
            public float percent;
            public float speed;
            public float hitstun;
            public Vector3 start;
            public Vector3 last;
            public float apex;
            public float distance;
            public float time;
            public bool leftGround;
        }

        private NetworkedCharacter _player;
        private SurfCharacter _character;
        private Flight _current;
        private readonly List<string> _history = new List<string>();
        private GUIStyle _style;

        private void OnDisable() {
            Unbind();
        }

        private void Update() {
            if (_player == null)
                FindLocalPlayer();
            if (_player == null)
                return;

            HandleKeys();
            Track(Time.deltaTime);
        }

        private void FindLocalPlayer() {
            foreach (NetworkedCharacter candidate in FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None)) {
                if (!candidate.IsOwner)
                    continue;
                Unbind();
                _player = candidate;
                _character = candidate.GetComponent<SurfCharacter>();
                _player.LaunchedLocally += OnLaunched;
                return;
            }
        }

        private void Unbind() {
            if (_player != null)
                _player.LaunchedLocally -= OnLaunched;
            _player = null;
            _character = null;
            _current = null;
        }

        private void HandleKeys() {
            if (!_player.IsServerInitialized || !_player.IsKnockbackMode)
                return;
            if (Input.GetKeyDown(KeyCode.LeftBracket))
                _player.SetDamagePercentServer(_player.DamagePercent - PercentStep);
            if (Input.GetKeyDown(KeyCode.RightBracket))
                _player.SetDamagePercentServer(_player.DamagePercent + PercentStep);
            if (Input.GetKeyDown(KeyCode.Backslash))
                _player.SetDamagePercentServer(0f);
        }

        private void OnLaunched(Vector3 launch, float percent, float hitstunSeconds, string source) {
            if (_current != null)
                Finish();
            Vector3 position = Position();
            _current = new Flight {
                source = string.IsNullOrEmpty(source) ? "hit" : source,
                percent = percent,
                speed = launch.magnitude,
                hitstun = hitstunSeconds,
                start = position,
                last = position,
            };
        }

        private void Track(float deltaTime) {
            if (_current == null || _character == null || _character.moveData == null)
                return;

            Vector3 position = Position();
            if ((position - _current.last).magnitude > TeleportDistance) {
                _current.source += " (respawned)";
                Finish();
                return;
            }
            _current.last = position;
            _current.time += deltaTime;
            _current.apex = Mathf.Max(_current.apex, position.y - _current.start.y);
            Vector3 level = position - _current.start;
            level.y = 0f;
            _current.distance = level.magnitude;

            bool grounded = _character.moveData.grounded;
            if (!grounded)
                _current.leftGround = true;
            if ((_current.leftGround && grounded) || _current.time > MaxFlightSeconds)
                Finish();
        }

        private Vector3 Position() {
            return _character != null && _character.moveData != null ? _character.moveData.origin : _player.transform.position;
        }

        private void Finish() {
            _history.Insert(0, Describe(_current));
            if (_history.Count > HistoryLength)
                _history.RemoveAt(_history.Count - 1);
            _current = null;
        }

        private static string Describe(Flight flight) {
            return $"{flight.source}: {flight.speed:0.0} m/s at {flight.percent:0}%   stun {flight.hitstun:0.00} s   up {flight.apex:0.0} m   out {flight.distance:0.0} m   {flight.time:0.00} s";
        }

        private void OnGUI() {
            if (_player == null)
                return;
            if (_style == null)
                _style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 14, richText = true, wordWrap = false };

            var text = new System.Text.StringBuilder();
            text.Append("<b>KNOCKBACK TEST</b>");
            if (!_player.IsKnockbackMode) {
                text.Append("\nCombat mode is Health. Set Knockback on the player's MovementConfig.");
            } else {
                text.Append($"\nYour percentage: <b>{_player.DamagePercent:0}%</b>");
                text.Append(_player.IsServerInitialized ? "    [ -10   ] +10   \\ reset" : "    (only the host can change it)");
                if (_current != null)
                    text.Append($"\n<color=#ffd040>in flight  {Describe(_current)}</color>");
                foreach (string line in _history)
                    text.Append('\n').Append(line);
                if (_current == null && _history.Count == 0)
                    text.Append("\nStep on a pad, or get hit, to measure a launch.");
            }

            GUIContent content = new GUIContent(text.ToString());
            Vector2 size = _style.CalcSize(content);
            GUI.Box(new Rect(Screen.width - size.x - 16f, 16f, size.x, size.y), content, _style);
        }
    }
}
