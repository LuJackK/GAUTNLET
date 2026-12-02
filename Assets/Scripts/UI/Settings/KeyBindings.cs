using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAUNTLET.UI
{
    /// <summary>The player actions that can be bound to keys.</summary>
    public enum GameAction
    {
        MoveForward,
        MoveBack,
        MoveLeft,
        MoveRight,
        Jump,
        Dash,
        Crouch,
        Melee,
        Block,
        Rocket,
        Slam,
    }

    /// <summary>
    /// Which keys (or mouse buttons) do what. Each <see cref="GameAction"/> has two slots, saved in
    /// PlayerPrefs (<c>gauntlet.bind.Action.0</c>) as soon as they change. LocalInputCollector reads
    /// <see cref="Held"/> and <see cref="MoveAxis"/>; the Controls tab of <see cref="SettingsScreen"/>
    /// edits them.
    ///
    /// Escape and Tab are kept by the menus and cannot be bound. To add an action: a value in
    /// <see cref="GameAction"/>, its defaults and label in <see cref="Defaults"/>, and the read in
    /// LocalInputCollector.
    /// </summary>
    public static class KeyBindings
    {
        public const int Slots = 2;
        private const string Prefix = "gauntlet.bind.";

        public struct ActionInfo
        {
            public GameAction action;
            public string label;
            public string group;
            public KeyCode primary;
            public KeyCode secondary;
        }

        /// <summary>Every action, in the order the Controls tab lists them, with its default keys.</summary>
        public static readonly ActionInfo[] Defaults =
        {
            new ActionInfo { action = GameAction.MoveForward, label = "Move forward", group = "Movement", primary = KeyCode.W, secondary = KeyCode.UpArrow },
            new ActionInfo { action = GameAction.MoveBack, label = "Move back", group = "Movement", primary = KeyCode.S, secondary = KeyCode.DownArrow },
            new ActionInfo { action = GameAction.MoveLeft, label = "Move left", group = "Movement", primary = KeyCode.A, secondary = KeyCode.LeftArrow },
            new ActionInfo { action = GameAction.MoveRight, label = "Move right", group = "Movement", primary = KeyCode.D, secondary = KeyCode.RightArrow },
            new ActionInfo { action = GameAction.Jump, label = "Jump", group = "Movement", primary = KeyCode.Space },
            new ActionInfo { action = GameAction.Dash, label = "Dash", group = "Movement", primary = KeyCode.LeftShift },
            new ActionInfo { action = GameAction.Crouch, label = "Crouch / slide", group = "Movement", primary = KeyCode.LeftControl },
            new ActionInfo { action = GameAction.Melee, label = "Heavy melee (hold to charge)", group = "Combat", primary = KeyCode.Q },
            new ActionInfo { action = GameAction.Block, label = "Parry", group = "Combat", primary = KeyCode.F },
            new ActionInfo { action = GameAction.Rocket, label = "Rocket (experimental)", group = "Combat", primary = KeyCode.E, secondary = KeyCode.Mouse1 },
            new ActionInfo { action = GameAction.Slam, label = "Slam (experimental)", group = "Combat", primary = KeyCode.R },
        };

        /// <summary>Raised after any binding changes.</summary>
        public static event Action Changed;

        private static KeyCode[,] keys;

        public static bool IsReserved(KeyCode key) => key == KeyCode.Escape || key == KeyCode.Tab;

        public static KeyCode Get(GameAction action, int slot)
        {
            EnsureLoaded();
            return keys[(int)action, slot];
        }

        /// <summary>Binds <paramref name="key"/> (None to clear). A reserved key is refused.</summary>
        public static bool Set(GameAction action, int slot, KeyCode key)
        {
            if (IsReserved(key))
                return false;
            EnsureLoaded();
            keys[(int)action, slot] = key;
            PlayerPrefs.SetInt(Key(action, slot), (int)key);
            Changed?.Invoke();
            return true;
        }

        public static void Reset(GameAction action)
        {
            EnsureLoaded();
            ActionInfo info = Info(action);
            for (int slot = 0; slot < Slots; slot++)
            {
                PlayerPrefs.DeleteKey(Key(action, slot));
                keys[(int)action, slot] = slot == 0 ? info.primary : info.secondary;
            }
            Changed?.Invoke();
        }

        public static void ResetAll()
        {
            foreach (ActionInfo info in Defaults)
                Reset(info.action);
        }

        public static bool IsDefault(GameAction action)
        {
            ActionInfo info = Info(action);
            return Get(action, 0) == info.primary && Get(action, 1) == info.secondary;
        }

        /// <summary>The other actions bound to <paramref name="key"/>, for the conflict warning.</summary>
        public static List<GameAction> ActionsUsing(KeyCode key, GameAction except)
        {
            var result = new List<GameAction>();
            if (key == KeyCode.None)
                return result;
            EnsureLoaded();
            foreach (ActionInfo info in Defaults)
            {
                if (info.action == except)
                    continue;
                for (int slot = 0; slot < Slots; slot++)
                    if (keys[(int)info.action, slot] == key)
                        result.Add(info.action);
            }
            return result;
        }

        /// <summary>Either key of <paramref name="action"/> is down.</summary>
        public static bool Held(GameAction action)
        {
            EnsureLoaded();
            for (int slot = 0; slot < Slots; slot++)
            {
                KeyCode key = keys[(int)action, slot];
                if (key != KeyCode.None && Input.GetKey(key))
                    return true;
            }
            return false;
        }

        /// <summary>-1, 0 or 1 from a pair of opposite actions; both held cancel out.</summary>
        public static float MoveAxis(GameAction negative, GameAction positive)
        {
            return (Held(positive) ? 1f : 0f) - (Held(negative) ? 1f : 0f);
        }

        public static ActionInfo Info(GameAction action)
        {
            foreach (ActionInfo info in Defaults)
                if (info.action == action)
                    return info;
            return new ActionInfo { action = action, label = action.ToString() };
        }

        /// <summary>A short name for a key, as keycaps show it: "L SHIFT", "MOUSE 2", "1".</summary>
        public static string KeyName(KeyCode key)
        {
            switch (key)
            {
                case KeyCode.None: return "—";
                case KeyCode.Mouse0: return "MOUSE 1";
                case KeyCode.Mouse1: return "MOUSE 2";
                case KeyCode.Mouse2: return "MOUSE 3";
                case KeyCode.Mouse3: return "MOUSE 4";
                case KeyCode.Mouse4: return "MOUSE 5";
                case KeyCode.Mouse5: return "MOUSE 6";
                case KeyCode.Mouse6: return "MOUSE 7";
                case KeyCode.LeftShift: return "L SHIFT";
                case KeyCode.RightShift: return "R SHIFT";
                case KeyCode.LeftControl: return "L CTRL";
                case KeyCode.RightControl: return "R CTRL";
                case KeyCode.LeftAlt: return "L ALT";
                case KeyCode.RightAlt: return "R ALT";
                case KeyCode.UpArrow: return "↑";
                case KeyCode.DownArrow: return "↓";
                case KeyCode.LeftArrow: return "←";
                case KeyCode.RightArrow: return "→";
                case KeyCode.Return: return "ENTER";
                case KeyCode.BackQuote: return "`";
                case KeyCode.Minus: return "-";
                case KeyCode.Equals: return "=";
                case KeyCode.LeftBracket: return "[";
                case KeyCode.RightBracket: return "]";
                case KeyCode.Backslash: return "\\";
                case KeyCode.Semicolon: return ";";
                case KeyCode.Quote: return "'";
                case KeyCode.Comma: return ",";
                case KeyCode.Period: return ".";
                case KeyCode.Slash: return "/";
            }
            string name = key.ToString();
            if (name.StartsWith("Alpha", StringComparison.Ordinal))
                return name.Substring(5);
            if (name.StartsWith("Keypad", StringComparison.Ordinal))
                return "NUM " + name.Substring(6).ToUpperInvariant();
            return name.ToUpperInvariant();
        }

        private static string Key(GameAction action, int slot) => $"{Prefix}{action}.{slot}";

        private static void EnsureLoaded()
        {
            if (keys != null)
                return;
            keys = new KeyCode[Enum.GetValues(typeof(GameAction)).Length, Slots];
            foreach (ActionInfo info in Defaults)
            {
                for (int slot = 0; slot < Slots; slot++)
                {
                    KeyCode fallback = slot == 0 ? info.primary : info.secondary;
                    int saved = PlayerPrefs.GetInt(Key(info.action, slot), (int)fallback);
                    keys[(int)info.action, slot] = Enum.IsDefined(typeof(KeyCode), saved) && !IsReserved((KeyCode)saved)
                        ? (KeyCode)saved
                        : fallback;
                }
            }
        }
    }
}
