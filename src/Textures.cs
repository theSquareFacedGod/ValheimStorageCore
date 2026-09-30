using UnityEngine;

namespace StorageCore
{
    /// <summary>Small procedurally generated textures for the obelisk (no asset files needed).</summary>
    internal static class Textures
    {
        private static Texture2D _stone, _iron;

        private static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                int h = x * 374761393 + y * 668265263 + seed * 144269504;
                h = (h ^ (h >> 13)) * 1274126177;
                return ((h ^ (h >> 16)) & 0xffff) / 65535f;
            }
        }

        // Tileable value noise.
        private static float Noise(float x, float y, int period, int seed)
        {
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            fx = fx * fx * (3 - 2 * fx);
            fy = fy * fy * (3 - 2 * fy);
            int Wrap(int v) => ((v % period) + period) % period;
            float a = Hash(Wrap(x0), Wrap(y0), seed), b = Hash(Wrap(x0 + 1), Wrap(y0), seed);
            float c = Hash(Wrap(x0), Wrap(y0 + 1), seed), d = Hash(Wrap(x0 + 1), Wrap(y0 + 1), seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        private static float Fbm(int px, int py, int size, int seed)
        {
            float v = 0, amp = 0.55f, total = 0;
            int period = 4;
            for (int o = 0; o < 5; o++)
            {
                float f = period / (float)size;
                v += Noise(px * f, py * f, period, seed + o * 31) * amp;
                total += amp;
                amp *= 0.5f;
                period *= 2;
            }
            return v / total;
        }

        private static Texture2D Make(string name, int size, System.Func<int, int, Color> pixel)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, anisoLevel = 2 };
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    px[y * size + x] = pixel(x, y);
            tex.SetPixels(px);
            tex.Apply(true, false);
            return tex;
        }

        /// <summary>Dark weathered grey stone with speckles, moss-free.</summary>
        public static Texture2D Stone()
        {
            if (_stone != null) return _stone;
            const int size = 128;
            var baseCol = new Color(0.33f, 0.32f, 0.30f);
            var warm = new Color(0.38f, 0.34f, 0.29f);
            _stone = Make("StorageObelisk_Stone", size, (x, y) =>
            {
                float n = Fbm(x, y, size, 11);
                float tint = Fbm(x + 37, y + 91, size, 57);
                float grain = Hash(x, y, 3);
                var c = Color.Lerp(baseCol, warm, tint * 0.8f) * (0.72f + 0.55f * n);
                if (grain > 0.965f) c *= 1.25f;      // light speckles
                else if (grain < 0.03f) c *= 0.7f;   // dark pits
                // faint cracks
                float crack = Mathf.Abs(Noise(x * 0.09f, y * 0.03f, 12, 77) - 0.5f);
                if (crack < 0.018f) c *= 0.72f;
                c.a = 1f;
                return c;
            });
            return _stone;
        }

        /// <summary>Wrought iron: blue-grey metal with hammer marks and a little rust.</summary>
        public static Texture2D Iron()
        {
            if (_iron != null) return _iron;
            const int size = 64;
            var metal = new Color(0.40f, 0.42f, 0.45f);
            var rust = new Color(0.42f, 0.28f, 0.18f);
            _iron = Make("StorageObelisk_Iron", size, (x, y) =>
            {
                float n = Fbm(x, y, size, 5);
                float streak = Noise(x * 0.5f, y * 0.06f, 32, 9);
                var c = metal * (0.75f + 0.4f * n + 0.15f * (streak - 0.5f));
                float r = Fbm(x + 13, y + 7, size, 21);
                if (r > 0.68f) c = Color.Lerp(c, rust, (r - 0.68f) * 2.2f);
                if (Hash(x, y, 8) > 0.97f) c *= 1.3f;
                c.a = 1f;
                return c;
            });
            return _iron;
        }
    }
}
