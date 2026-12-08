using System.Collections.Generic;
using System.Text;
using Game.SceneFlow;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace CS2Access
{
    /// <summary>The game's translated texts, and names made readable when there is none.</summary>
    internal static class Text
    {
        public static string Translate(string id)
        {
            var lm = GameManager.instance?.localizationManager;
            if (lm == null || id == null) return null;
            if (!lm.activeDictionary.TryGetValue(id, out var value) || string.IsNullOrWhiteSpace(value)) return null;
            // Some names end in a line break; say them on one line.
            return System.Text.RegularExpressions.Regex.Replace(value, @"\s+", " ").Trim();
        }

        // "SimpleCurve" -> "Simple Curve", "Small_Road" -> "Small Road".
        public static string Humanize(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '_' || c == '-') { sb.Append(' '); continue; }
                if (i > 0 && char.IsUpper(c) && char.IsLower(s[i - 1])) sb.Append(' ');
                sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        // Compass direction of a vector on the map (x east, z north).
        public static string Compass(float dx, float dz)
        {
            if (Mathf.Abs(dx) < 0.5f && Mathf.Abs(dz) < 0.5f) return "here";
            float deg = Mathf.Atan2(dx, dz) * Mathf.Rad2Deg;
            if (deg < 0) deg += 360f;
            string[] names = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };
            return names[(int)((deg + 22.5f) / 45f) % 8];
        }
    }

    /// <summary>
    /// Key presses with repeat while held, like a text editor: a press, then after a moment
    /// repeats. Held keys are tracked per key.
    /// </summary>
    internal static class KeyRepeat
    {
        private const float Delay = 0.4f, Rate = 0.09f;
        private static readonly Dictionary<KeyControl, float> next = new Dictionary<KeyControl, float>();

        public static bool Pressed(KeyControl key)
        {
            float now = Time.realtimeSinceStartup;
            if (key.wasPressedThisFrame) { next[key] = now + Delay; return true; }
            if (!key.isPressed) { next.Remove(key); return false; }
            if (next.TryGetValue(key, out var t) && now >= t) { next[key] = now + Rate; return true; }
            return false;
        }
    }
}
