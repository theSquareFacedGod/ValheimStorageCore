using System.Collections.Generic;
using UnityEngine;

namespace StorageCore
{
    /// <summary>
    /// The Rune Vault model: a 1 m stone block with cut (chamfered) corners like the obelisk, a darker plinth and top
    /// slab, a glowing rune strip and two carved runes on every side. The metal work shows what the vault is built
    /// from: bands, rivets and corner brackets change with the tier (timber, bronze, iron, silver, black metal, black
    /// marble with eitr glow, flametal). All tier looks are built once; the Vault component shows the right one.
    /// Snap points on all corners let vaults stack and stand side by side on the 1 m building grid.
    /// </summary>
    internal static partial class ObeliskBuilder
    {
        private const float VaultSize = 1f;
        private const float VaultHalf = VaultSize / 2f;
        private const float SlabH = 0.07f;          // plinth and top slab
        private const float BodyHalf = 0.46f;       // the body sits a little inside the slabs
        private const float Chamfer = 0.1f;          // cut corners of the slabs (body/bands scaled to match)
        public const int VaultTierLooks = 7;

        /// <summary>The vault's rune glow (strip, top rune, carved runes): recoloured and dimmed by the Vault component.
        /// Tier accents (eitr, flametal) are not in here and keep their own colour.</summary>
        internal static readonly HashSet<Material> VaultGlowMaterials = new HashSet<Material>();

        private struct TierLook
        {
            public Material Band, Rivet, Accent; // Accent: glowing corner lines (tiers 6 and 7), else null
            public bool Brackets;
        }

        public static void BuildVault(GameObject root, List<GameObject> prefabs, Color glow)
        {
            int layer = root.layer;
            if (Util.Headless) { AddVaultCollision(root); return; } // dedicated server: no model needed

            Material stone, carved;
            var baked = StoneBake.Get(prefabs);
            var standard = FindShader(prefabs, "Standard");
            float bright = ModConfig.ObeliskStoneBrightness.Value;
            if (baked != null && standard != null)
            {
                stone = StandardStone(standard, baked, baked.Tint * bright);
                carved = StandardStone(standard, baked, baked.Tint * bright * 0.72f);
            }
            else
            {
                stone = Lit(Textures.Stone(), Color.white * Mathf.Clamp01(bright + 0.1f), 1.25f);
                carved = Lit(Textures.Stone(), Color.white * Mathf.Clamp01(bright * 0.72f), 1.25f);
            }
            var darkIron = Lit(Textures.Iron(), new Color(0.55f, 0.55f, 0.6f), 1f);
            NoShadow.Add(darkIron); // only the thin bars beside the rune strip
            _emissiveShader = standard;
            var glowMat = Emissive(glow, 0f, 2.2f);
            var runeGlowMat = Emissive(glow, 0f, 1.5f);
            VaultGlowMaterials.Add(glowMat);
            VaultGlowMaterials.Add(runeGlowMat);

            var model = new GameObject("VaultModel");
            model.transform.SetParent(root.transform, false);
            model.layer = layer;

            float bodyChamfer = Chamfer * BodyHalf / VaultHalf;
            float bodyH = VaultSize - 2 * SlabH;
            MeshPart(model, "Plinth", carved, OctPrism(VaultHalf, Chamfer, SlabH), Vector3.zero);
            MeshPart(model, "Body", stone, OctPrism(BodyHalf, bodyChamfer, bodyH), new Vector3(0, SlabH, 0));
            MeshPart(model, "Top", carved, OctPrism(VaultHalf, Chamfer, SlabH), new Vector3(0, VaultSize - SlabH, 0));

            const float bandHalf = 0.472f, bandH = 0.045f;
            float bandChamfer = Chamfer * bandHalf / VaultHalf;
            float[] bandY = { SlabH + 0.09f, VaultSize - SlabH - 0.09f - bandH };
            float stripBottom = bandY[0] + bandH, stripTop = bandY[1];
            float stripMid = (stripBottom + stripTop) / 2, stripLen = stripTop - stripBottom;

            for (int i = 0; i < 4; i++)
            {
                var q = Quaternion.Euler(0, i * 90f, 0);
                // glowing rune strip between the bands in a dark iron frame
                Box(model, "Strip", glowMat, q * new Vector3(0, stripMid, BodyHalf + 0.004f), new Vector3(0.05f, stripLen, 0.012f), q);
                foreach (float x in new[] { -0.042f, 0.042f })
                    Box(model, "StripBar", darkIron, q * new Vector3(x, stripMid, BodyHalf + 0.008f), new Vector3(0.024f, stripLen + 0.02f, 0.02f), q);
                // two runes carved into the stone (same chiselled style as the obelisk), faint glow in the grooves
                var face = new GameObject("Face" + i);
                face.layer = layer;
                face.transform.SetParent(model.transform, false);
                face.transform.localRotation = q;
                face.transform.localPosition = q * new Vector3(0, 0, BodyHalf);
                var groove = new MeshBuilder();
                var thread = new MeshBuilder();
                Rune(groove, thread, i * 2, new Vector2(-0.21f, stripMid), 0.075f);
                Rune(groove, thread, i * 2 + 1, new Vector2(0.21f, stripMid), 0.075f);
                MeshPart(face, "Runes", carved, groove.Build("StorageVault_Runes", true), Vector3.zero);
                MeshPart(face, "RuneGlow", runeGlowMat, thread.Build("StorageVault_RuneGlow", true), Vector3.zero);
            }
            // flat rune inlay on top (flat, so vaults still stack)
            Box(model, "TopRune", glowMat, new Vector3(0, VaultSize + 0.002f, 0), new Vector3(0.13f, 0.004f, 0.13f), Quaternion.Euler(0, 45, 0));

            // --- the metal work of every tier; only the vault's own tier is shown
            var looks = TierLooks(prefabs);
            var tierParts = new GameObject("TierParts");
            tierParts.layer = layer;
            tierParts.transform.SetParent(model.transform, false);
            var groups = new List<GameObject>();
            for (int t = 0; t < looks.Length; t++)
            {
                var look = looks[t];
                NoShadow.Add(look.Rivet);
                var g = new GameObject("Tier" + (t + 1));
                g.layer = layer;
                g.transform.SetParent(tierParts.transform, false);
                foreach (float y in bandY)
                    MeshPart(g, "Band", look.Band, OctPrism(bandHalf, bandChamfer, bandH), new Vector3(0, y, 0));
                for (int i = 0; i < 4; i++)
                {
                    var q = Quaternion.Euler(0, i * 90f, 0);
                    foreach (float y in bandY)
                        foreach (float x in new[] { -0.26f, 0.26f })
                            Box(g, "Rivet", look.Rivet, q * new Vector3(x, y + bandH / 2, bandHalf + 0.005f), new Vector3(0.03f, 0.03f, 0.014f), q);
                    if (!look.Brackets) continue;
                    // corner bracket on the cut corner, from band to band
                    var diag = Quaternion.Euler(0, i * 90f + 45f, 0);
                    float d = (BodyHalf - bodyChamfer / 2f) * 1.41421f + 0.008f;
                    float h0 = bandY[0], h1 = bandY[1] + bandH;
                    Box(g, "Bracket", look.Band, diag * new Vector3(0, (h0 + h1) / 2, d), new Vector3(0.075f, h1 - h0, 0.014f), diag);
                    if (look.Accent != null)
                        Box(g, "BracketGlow", look.Accent, diag * new Vector3(0, (h0 + h1) / 2, d + 0.008f), new Vector3(0.014f, h1 - h0 - 0.04f, 0.006f), diag);
                }
                groups.Add(g);
            }

            AddVaultCollision(root);

            CombineStatic(model, tierParts);
            for (int t = 0; t < groups.Count; t++)
            {
                CombineStatic(groups[t], null);
                groups[t].SetActive(t == 0); // a new vault is tier 1
            }

            // 1 m block; hidden below 0.8 % of the screen height (~100 m). The inactive tier looks are included.
            AddCulling(root, model, VaultSize, new Vector3(0, VaultHalf, 0), 0.008f);
        }

        /// <summary>
        /// Collision of the whole block and snap points on all eight corners (also on a dedicated server). The collider is
        /// on the "piece" layer: the placement ray and building support only see that layer; the chest's root layer is not
        /// in it, which made it impossible to place a vault on top of another one.
        /// </summary>
        private static void AddVaultCollision(GameObject root)
        {
            int layer = root.layer;
            int pieceLayer = LayerMask.NameToLayer("piece");
            var col = new GameObject("Collision");
            col.layer = pieceLayer >= 0 ? pieceLayer : layer;
            col.transform.SetParent(root.transform, false);
            AddBox(col, new Vector3(0, VaultSize / 2, 0), new Vector3(VaultSize, VaultSize, VaultSize));

            foreach (float y in new[] { 0f, VaultSize })
                foreach (float x in new[] { -VaultHalf, VaultHalf })
                    foreach (float z in new[] { -VaultHalf, VaultHalf })
                    {
                        var sp = new GameObject("_snappoint");
                        sp.layer = layer;
                        sp.tag = "snappoint";
                        sp.transform.SetParent(root.transform, false);
                        sp.transform.localPosition = new Vector3(x, y, z);
                    }
        }

        /// <summary>What the metal work of each tier is made of (bands, rivets, corner brackets, glow).</summary>
        private static TierLook[] TierLooks(List<GameObject> prefabs)
        {
            var woodSrc = FindMaterial(prefabs, "wood_pole", "wood_pole2", "wood_beam", "woodwall");
            var wood = Lit(MainTexture(woodSrc) ?? Textures.Iron(), new Color(0.62f, 0.44f, 0.27f), 1f);
            Material Metal(float r, float g, float b) => Lit(Textures.Iron(), new Color(r, g, b), 1f);
            var iron = Metal(1f, 1f, 1f);
            var ironRivet = Metal(1.25f, 1.25f, 1.3f);
            var bronze = Metal(1.2f, 0.78f, 0.42f);
            var silver = Metal(1.55f, 1.6f, 1.7f);
            var black = Metal(0.34f, 0.34f, 0.38f);
            var marble = Metal(0.28f, 0.24f, 0.34f);
            var flametal = Metal(1.35f, 0.62f, 0.34f);
            return new[]
            {
                new TierLook { Band = wood, Rivet = Metal(1f, 1f, 1f), Brackets = false },                             // 1 timber (own rivets: tier 3's iron bands keep their shadow)
                new TierLook { Band = bronze, Rivet = Metal(1.4f, 0.95f, 0.5f), Brackets = true },                      // 2 bronze
                new TierLook { Band = iron, Rivet = ironRivet, Brackets = true },                                       // 3 iron
                new TierLook { Band = silver, Rivet = Metal(1.8f, 1.85f, 1.95f), Brackets = true },                     // 4 silver
                new TierLook { Band = black, Rivet = Metal(0.55f, 0.55f, 0.6f), Brackets = true },                     // 5 black metal
                // own rivet material (same colour as tier 5's bands): rivets cast no shadow, the bands do
                new TierLook { Band = marble, Rivet = Metal(0.34f, 0.34f, 0.38f), Brackets = true, Accent = Emissive(new Color(0.62f, 0.36f, 1f), 0f, 2.2f) }, // 6 eitr
                new TierLook { Band = flametal, Rivet = Metal(1.5f, 0.8f, 0.45f), Brackets = true, Accent = Emissive(new Color(1f, 0.45f, 0.12f), 0f, 2.4f) }, // 7 flametal
            };
        }

        /// <summary>
        /// Upright prism with an octagonal cross section: a square of half width 'half' whose four vertical corners are
        /// cut by 'chamfer'. Bottom at y = 0, top at y = h, flat caps.
        /// </summary>
        private static Mesh OctPrism(float half, float chamfer, float h)
        {
            float a = half - chamfer;
            var ring = new[]
            {
                new Vector3(a, 0, half), new Vector3(half, 0, a), new Vector3(half, 0, -a), new Vector3(a, 0, -half),
                new Vector3(-a, 0, -half), new Vector3(-half, 0, -a), new Vector3(-half, 0, a), new Vector3(-a, 0, half)
            };
            var mb = new MeshBuilder();
            var up = Vector3.up * h;
            float u = 0f;
            for (int i = 0; i < ring.Length; i++)
            {
                var p0 = ring[i];
                var p1 = ring[(i + 1) % ring.Length];
                var mid = (p0 + p1) / 2;
                var n = new Vector3(mid.x, 0, mid.z).normalized;
                float len = (p1 - p0).magnitude;
                mb.Quad(p0, p0 + up, p1 + up, p1, n, new Vector2(u, 0), new Vector2(u, h), new Vector2(u + len, h), new Vector2(u + len, 0));
                u += len;
                // caps: fan from the centre
                mb.Tri(up, p0 + up, p1 + up, Vector3.up, new Vector2(0.5f, 0.5f), new Vector2(0.5f + p0.x, 0.5f + p0.z), new Vector2(0.5f + p1.x, 0.5f + p1.z));
                mb.Tri(Vector3.zero, p1, p0, Vector3.down, new Vector2(0.5f, 0.5f), new Vector2(0.5f + p1.x, 0.5f + p1.z), new Vector2(0.5f + p0.x, 0.5f + p0.z));
            }
            return mb.Build("StorageVault_Prism", true);
        }
    }
}
