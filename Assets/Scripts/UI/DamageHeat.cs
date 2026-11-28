using UnityEngine;

namespace GAUNTLET.UI
{
    /// <summary>
    /// Knockback mode: the colour a damage percentage is shown in. White at zero, then yellow,
    /// orange, red, and dark red at <c>fullAt</c> and above. Colour alone is not enough for every
    /// player (red and orange are hard to tell apart for many), so the number is always shown too.
    /// </summary>
    public static class DamageHeat
    {
        private static readonly Color[] Stops =
        {
            new Color(1f, 1f, 1f),        // 0
            new Color(1f, 0.92f, 0.25f),  // yellow
            new Color(1f, 0.55f, 0.1f),   // orange
            new Color(0.95f, 0.15f, 0.1f),// red
            new Color(0.62f, 0.04f, 0.04f)// dark red, at fullAt
        };

        public static Color Evaluate(float percent, float fullAt)
        {
            float t = Mathf.Clamp01(percent / Mathf.Max(1f, fullAt)) * (Stops.Length - 1);
            int index = Mathf.Min(Mathf.FloorToInt(t), Stops.Length - 2);
            return Color.Lerp(Stops[index], Stops[index + 1], t - index);
        }

        /// <summary>The percentage as shown: whole numbers, with a percent sign.</summary>
        public static string Format(float percent)
        {
            return Mathf.FloorToInt(Mathf.Max(0f, percent)) + "%";
        }
    }
}
