using UnityEngine;

namespace CoinChain.Game
{
    /// <summary>
    /// The few geometric primitives drawn in code (selection region, confetti, meters): plain white shapes tinted from the theme.
    /// All game art (coins, tiers, backgrounds, icons) comes from the exported sprites in Resources/CoinChainArt.
    /// </summary>
    public static class Art
    {
        public static Sprite White, Circle, SoftCircle, SoftLine, Glow, RoundRect, GradientUp, SoftRing;

        public static void Init()
        {
            if (White != null) return;
            White = Make(4, 4, (x, y, s) => 1f, "white");
            Circle = Make(128, 128, (x, y, s) => Mathf.Clamp01(62f - Vector2.Distance(new Vector2(x + .5f, y + .5f), new Vector2(64, 64)) + 0.5f), "circle");
            // blurred stroke profile: solid core, smooth feather over the outer ~30% (a Gaussian-blurred band)
            System.Func<float, float> feather = d => { float k = Mathf.Clamp01((1f - d) / 0.32f); return k * k * (3f - 2f * k); };
            SoftCircle = Make(128, 128, (x, y, s) => feather(Vector2.Distance(new Vector2(x + .5f, y + .5f), new Vector2(64, 64)) / 64f), "softCircle");
            SoftLine = Make(4, 64, (x, y, s) => feather(Mathf.Abs((y + 0.5f) / 64f - 0.5f) * 2f), "softLine");
            // gaussian glow (bar flight)
            Glow = Make(128, 128, (x, y, s) =>
            {
                float d = Vector2.Distance(new Vector2(x + .5f, y + .5f), new Vector2(64, 64)) / 64f;
                return Mathf.Exp(-d * d * 5f) * Mathf.Clamp01((1f - d) * 5f);
            }, "glow");
            // 9-sliced rounded square (radius 13 px at 1:1): the selection region's cell shape
            RoundRect = MakeSliced(32, 13f, "roundRect");
            // transparent at the top, opaque at the bottom (smoothstep): soft fades behind bottom buttons
            // a soft ring with a faint fill (the next wish's spot marker, round 3)
            SoftRing = Make(128, 128, (x, y, s) =>
            {
                float d = Vector2.Distance(new Vector2(x + .5f, y + .5f), new Vector2(64, 64)) / 64f;
                float ring = Mathf.Exp(-Mathf.Pow((d - 0.8f) / 0.1f, 2f));
                float fill = d < 0.8f ? 0.22f : 0f;
                return Mathf.Max(ring, fill);
            }, "softRing");
            GradientUp = Make(4, 64, (x, y, s) => { float k = 1f - (y + 0.5f) / 64f; return k * k * (3f - 2f * k); }, "gradientUp");
        }

        static Sprite MakeSliced(int size, float radius, string name)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[size * size];
            float c0 = radius, c1 = size - radius;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float fx = x + .5f, fy = y + .5f;
                    float dx = fx < c0 ? c0 - fx : fx > c1 ? fx - c1 : 0f, dy = fy < c0 ? c0 - fy : fy > c1 ? fy - c1 : 0f;
                    px[y * size + x] = new Color(1, 1, 1, Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f));
                }
            t.SetPixels(px);
            t.Apply(false, true);
            float b = Mathf.Ceil(radius) + 1f;
            return Sprite.Create(t, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(b, b, b, b));
        }

        static Sprite Make(int w, int h, System.Func<int, int, int, float> alpha, string name)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    px[y * w + x] = new Color(1, 1, 1, alpha(x, y, 0));
            t.SetPixels(px);
            t.Apply(false, true);
            return Sprite.Create(t, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }
    }
}
