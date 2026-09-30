using System.Collections.Generic;
using UnityEngine;

namespace StorageCore
{
    /// <summary>
    /// Per-obelisk glow colour. The colour is stored on the obelisk itself (its ZDO), so every player sees the same
    /// colour, and each obelisk can have its own. Recolours without new materials (MaterialPropertyBlocks), so it
    /// costs nothing when nothing changes.
    /// </summary>
    internal class ObeliskColor : MonoBehaviour
    {
        public const string Key = "StorageCore_GlowColor";
        private static readonly int KeyHash = Key.GetStableHashCode();
        private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        /// <summary>The colours offered in the Storage Core window.</summary>
        public static readonly Color[] Swatches =
        {
            new Color(0.435f, 0.847f, 0.918f), // frost cyan (default)
            new Color(0.30f, 0.50f, 1.00f),    // blue
            new Color(0.62f, 0.40f, 1.00f),    // violet
            new Color(1.00f, 0.38f, 0.85f),    // pink
            new Color(1.00f, 0.25f, 0.20f),    // red
            new Color(1.00f, 0.55f, 0.15f),    // ember orange
            new Color(1.00f, 0.84f, 0.30f),    // gold
            new Color(0.40f, 0.95f, 0.40f),    // green
            new Color(0.92f, 0.95f, 1.00f),    // white
        };

        private struct Slot
        {
            public Renderer Renderer;
            public int Index;
            public ObeliskBuilder.GlowSpec Spec;
        }

        private ZNetView _nview;
        private readonly List<Slot> _slots = new List<Slot>();
        private ParticleSystem[] _particles;
        private Light[] _lights;
        private MaterialPropertyBlock _block;
        private int _applied = int.MinValue;
        private float _nextCheck;

        private void Awake()
        {
            _nview = GetComponent<ZNetView>();
            foreach (var r in GetComponentsInChildren<MeshRenderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                    if (mats[i] != null && ObeliskBuilder.GlowSpecs.TryGetValue(mats[i], out var spec))
                        _slots.Add(new Slot { Renderer = r, Index = i, Spec = spec });
            }
            _particles = GetComponentsInChildren<ParticleSystem>(true);
            _lights = GetComponentsInChildren<Light>(true);
        }

        private void Update()
        {
            if (Time.time < _nextCheck) return;
            _nextCheck = Time.time + 1f + Random.value * 0.2f;
            Apply();
        }

        /// <summary>Stored colour as 0xRRGGBB, or -1 when the obelisk uses the default colour.</summary>
        private int Stored()
        {
            if (_nview == null || !_nview.IsValid()) return -1;
            return _nview.GetZDO().GetInt(KeyHash, -1);
        }

        public void Apply()
        {
            int packed = Stored();
            if (packed == _applied) return;
            _applied = packed;
            var glow = packed < 0 ? ModConfig.ObeliskGlow.Value : Unpack(packed);
            if (_block == null) _block = new MaterialPropertyBlock();
            foreach (var s in _slots)
            {
                if (s.Renderer == null) continue;
                var c = Color.Lerp(glow, Color.white, s.Spec.WhiteMix);
                _block.Clear();
                if (s.Spec.Standard)
                {
                    _block.SetColor(EmissionId, new Color(c.r * s.Spec.Intensity, c.g * s.Spec.Intensity, c.b * s.Spec.Intensity, 1f));
                    _block.SetColor(ColorId, new Color(c.r * 0.12f, c.g * 0.12f, c.b * 0.12f, 1f));
                }
                else _block.SetColor(ColorId, new Color(c.r * s.Spec.Intensity, c.g * s.Spec.Intensity, c.b * s.Spec.Intensity, 1f));
                s.Renderer.SetPropertyBlock(_block, s.Index);
            }
            var crystal = ObeliskBuilder.CrystalColor(glow);
            if (_particles != null)
                foreach (var ps in _particles)
                {
                    if (ps == null) continue;
                    var main = ps.main;
                    main.startColor = ObeliskBuilder.Recolor(main.startColor, crystal);
                }
            if (_lights != null)
                foreach (var l in _lights) if (l != null) l.color = glow;
        }

        /// <summary>Sets the colour of this obelisk for everyone (the obelisk is claimed like vanilla signs do).</summary>
        public static bool Set(CoreBlock core, Color color)
        {
            if (core == null) return false;
            var nview = core.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid()) return false;
            nview.ClaimOwnership();
            nview.GetZDO().Set(KeyHash, Pack(color));
            var oc = core.GetComponent<ObeliskColor>();
            if (oc != null) oc.Apply();
            return true;
        }

        public static int Pack(Color c) =>
            (Mathf.Clamp(Mathf.RoundToInt(c.r * 255f), 0, 255) << 16) |
            (Mathf.Clamp(Mathf.RoundToInt(c.g * 255f), 0, 255) << 8) |
            Mathf.Clamp(Mathf.RoundToInt(c.b * 255f), 0, 255);

        public static Color Unpack(int v) => new Color(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, 1f);

        /// <summary>The current colour of an obelisk (for highlighting the chosen swatch).</summary>
        public static Color Current(CoreBlock core)
        {
            var nview = core != null ? core.GetComponent<ZNetView>() : null;
            int v = nview != null && nview.IsValid() ? nview.GetZDO().GetInt(KeyHash, -1) : -1;
            return v < 0 ? ModConfig.ObeliskGlow.Value : Unpack(v);
        }
    }
}
