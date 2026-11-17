using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fragsurf.Movement {

    /// <summary>
    /// Makes a player material in any colour out of one authored in a single colour.
    ///
    /// The helmet, gauntlet and rocket textures are painted in the player's colour (red in the
    /// template set) with grey and dark detail around it. Recolouring finds the hue that
    /// dominates the texture and moves only the pixels near that hue to the target colour,
    /// keeping each pixel's shading, so the detail survives and no second set of art is needed.
    /// Results are cached; a colour is computed once per source material.
    /// </summary>
    public static class PlayerColorizer {

        private const int HueBins = 36;
        // Pixels this close to the dominant hue are fully recoloured; the effect fades to
        // nothing at the far limit, so anti-aliased edges do not band.
        private const float NearHue = 30f / 360f;
        private const float FarHue = 50f / 360f;

        private static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        private static readonly int MainTex = Shader.PropertyToID("_MainTex");
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int LegacyColor = Shader.PropertyToID("_Color");

        private static readonly Dictionary<long, Material> Cache = new Dictionary<long, Material>();
        private static readonly List<Object> Generated = new List<Object>();

        /// <summary>
        /// The source material in the target colour. The source itself when it is null or when
        /// nothing is rendered (a server without graphics).
        /// </summary>
        public static Material Recolor(Material source, Color target) {
            if (source == null || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                return source;

            Color32 target32 = target;
            long key = ((long)source.GetInstanceID() << 32) | (uint)((target32.r << 16) | (target32.g << 8) | target32.b);
            if (Cache.TryGetValue(key, out Material cached) && cached != null)
                return cached;

            Material result = new Material(source) {
                name = $"{source.name} ({ColorUtility.ToHtmlStringRGB(target)})",
                hideFlags = HideFlags.DontSave,
            };
            Generated.Add(result);

            Texture texture = source.HasProperty(BaseMap) ? source.GetTexture(BaseMap)
                : source.HasProperty(MainTex) ? source.GetTexture(MainTex) : null;
            Texture2D recolored = texture != null ? RecolorTexture(texture, target) : null;
            if (recolored != null) {
                if (result.HasProperty(BaseMap)) result.SetTexture(BaseMap, recolored);
                if (result.HasProperty(MainTex)) result.SetTexture(MainTex, recolored);
            } else if (texture == null) {
                // Nothing painted to move: the material's own colour is the player colour.
                if (result.HasProperty(BaseColor)) result.SetColor(BaseColor, target);
                if (result.HasProperty(LegacyColor)) result.SetColor(LegacyColor, target);
            }

            Cache[key] = result;
            return result;
        }

        /// <summary>Destroys everything generated so far.</summary>
        public static void Clear() {
            for (int i = 0; i < Generated.Count; i++) {
                if (Generated[i] != null)
                    Object.Destroy(Generated[i]);
            }
            Generated.Clear();
            Cache.Clear();
        }

        private static Texture2D RecolorTexture(Texture source, Color target) {
            Color32[] pixels = ReadPixels(source);
            if (pixels == null || !RecolorPixels(pixels, target))
                return null;

            Texture2D result = new Texture2D(source.width, source.height, TextureFormat.RGBA32, true, false) {
                name = $"{source.name} ({ColorUtility.ToHtmlStringRGB(target)})",
                filterMode = source.filterMode,
                wrapMode = source.wrapMode,
                anisoLevel = source.anisoLevel,
                hideFlags = HideFlags.DontSave,
            };
            result.SetPixels32(pixels);
            result.Apply(true, true);
            Generated.Add(result);
            return result;
        }

        // Imported textures are not readable from script; drawing one into a render texture and
        // reading that back is.
        private static Color32[] ReadPixels(Texture source) {
            RenderTexture target = RenderTexture.GetTemporary(source.width, source.height, 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture previous = RenderTexture.active;
            Texture2D readable = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false, false);
            try {
                Graphics.Blit(source, target);
                RenderTexture.active = target;
                readable.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
                readable.Apply();
                return readable.GetPixels32();
            } finally {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(readable);
            }
        }

        /// <summary>
        /// Moves the pixels around the dominant hue to the target colour, in place. False, with
        /// the pixels untouched, when the image has no dominant hue (greys, black).
        /// </summary>
        public static bool RecolorPixels(Color32[] pixels, Color target) {
            if (pixels == null || pixels.Length == 0)
                return false;

            // The dominant hue: the fullest bin of a hue histogram of the saturated pixels.
            float[] bins = new float[HueBins];
            for (int i = 0; i < pixels.Length; i++) {
                Color.RGBToHSV(pixels[i], out float h, out float s, out float v);
                if (pixels[i].a == 0 || s < 0.25f || v < 0.2f)
                    continue;
                bins[Mathf.Min(HueBins - 1, (int)(h * HueBins))] += s * v;
            }

            int best = 0;
            for (int i = 1; i < HueBins; i++)
                if (bins[i] > bins[best])
                    best = i;
            if (bins[best] <= 0f)
                return false;
            float binHue = (best + 0.5f) / HueBins;

            // Its exact hue and typical saturation and brightness, from the pixels around that bin.
            float sumX = 0f, sumY = 0f, sumS = 0f, sumV = 0f, weight = 0f;
            for (int i = 0; i < pixels.Length; i++) {
                Color.RGBToHSV(pixels[i], out float h, out float s, out float v);
                if (pixels[i].a == 0 || s < 0.25f || v < 0.2f || Mathf.Abs(SignedHueDelta(h, binHue)) > NearHue)
                    continue;
                float w = s * v;
                sumX += Mathf.Cos(h * Mathf.PI * 2f) * w;
                sumY += Mathf.Sin(h * Mathf.PI * 2f) * w;
                sumS += s * w;
                sumV += v * w;
                weight += w;
            }
            if (weight <= 0f)
                return false;

            float sourceHue = Mathf.Repeat(Mathf.Atan2(sumY, sumX) / (Mathf.PI * 2f), 1f);
            float sourceS = Mathf.Max(0.01f, sumS / weight);
            float sourceV = Mathf.Max(0.01f, sumV / weight);
            Color.RGBToHSV(target, out float targetHue, out float targetS, out float targetV);

            for (int i = 0; i < pixels.Length; i++) {
                Color32 pixel = pixels[i];
                Color.RGBToHSV(pixel, out float h, out float s, out float v);
                if (s < 0.1f)
                    continue;
                float delta = SignedHueDelta(h, sourceHue);
                float distance = Mathf.Abs(delta);
                if (distance >= FarHue)
                    continue;

                float amount = distance <= NearHue ? 1f : 1f - (distance - NearHue) / (FarHue - NearHue);
                Color moved = Color.HSVToRGB(Mathf.Repeat(targetHue + delta, 1f),
                                             Mathf.Clamp01(s * targetS / sourceS),
                                             Mathf.Clamp01(v * targetV / sourceV));
                Color32 blended = Color.Lerp(pixel, moved, amount);
                blended.a = pixel.a;
                pixels[i] = blended;
            }

            return true;
        }

        // Shortest way round the hue circle from b to a, in turns (-0.5 to 0.5).
        private static float SignedHueDelta(float a, float b) {
            return Mathf.Repeat(a - b + 0.5f, 1f) - 0.5f;
        }
    }
}
