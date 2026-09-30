using System.Collections.Generic;
using UnityEngine;

namespace StorageCore
{
    /// <summary>
    /// The Rune Vault model: a 1 m stone block with cut (chamfered) corners like the obelisk, a darker plinth and top
    /// slab, two iron bands with rivets and a glowing rune strip on every side. Built from the obelisk's parts and
    /// materials; snap points on all corners let vaults stack and stand side by side on the 1 m building grid.
    /// </summary>
    internal static partial class ObeliskBuilder
    {
        private const float VaultSize = 1f;
        private const float VaultHalf = VaultSize / 2f;
        private const float SlabH = 0.07f;          // plinth and top slab
        private const float BodyHalf = 0.46f;       // the body sits a little inside the slabs
        private const float Chamfer = 0.1f;          // cut corners of the slabs (body/bands scaled to match)

        public static void BuildVault(GameObject root, List<GameObject> prefabs, Color glow)
        {
            int layer = root.layer;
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
            var ironMat = Lit(Textures.Iron(), Color.white, 1f);
            var rivetMat = Lit(Textures.Iron(), new Color(1.25f, 1.25f, 1.3f), 2f);
            _emissiveShader = standard;
            var glowMat = Emissive(glow, 0f, 2.2f);

            var model = new GameObject("VaultModel");
            model.transform.SetParent(root.transform, false);
            model.layer = layer;

            float bodyChamfer = Chamfer * BodyHalf / VaultHalf;
            float bodyH = VaultSize - 2 * SlabH;
            MeshPart(model, "Plinth", carved, OctPrism(VaultHalf, Chamfer, SlabH), Vector3.zero);
            MeshPart(model, "Body", stone, OctPrism(BodyHalf, bodyChamfer, bodyH), new Vector3(0, SlabH, 0));
            MeshPart(model, "Top", carved, OctPrism(VaultHalf, Chamfer, SlabH), new Vector3(0, VaultSize - SlabH, 0));

            // two iron bands around the body
            const float bandHalf = 0.472f, bandH = 0.045f;
            float bandChamfer = Chamfer * bandHalf / VaultHalf;
            float[] bandY = { SlabH + 0.09f, VaultSize - SlabH - 0.09f - bandH };
            foreach (float y in bandY)
                MeshPart(model, "Band", ironMat, OctPrism(bandHalf, bandChamfer, bandH), new Vector3(0, y, 0));

            float stripBottom = bandY[0] + bandH, stripTop = bandY[1];
            float stripMid = (stripBottom + stripTop) / 2, stripLen = stripTop - stripBottom;
            for (int i = 0; i < 4; i++)
            {
                var q = Quaternion.Euler(0, i * 90f, 0);
                // rivets on the bands
                foreach (float y in bandY)
                    foreach (float x in new[] { -0.26f, 0.26f })
                        Box(model, "Rivet", rivetMat, q * new Vector3(x, y + bandH / 2, bandHalf + 0.005f), new Vector3(0.03f, 0.03f, 0.014f), q);
                // glowing rune strip between the bands, framed by two iron bars
                Box(model, "Strip", glowMat, q * new Vector3(0, stripMid, BodyHalf + 0.004f), new Vector3(0.05f, stripLen, 0.012f), q);
                foreach (float x in new[] { -0.042f, 0.042f })
                    Box(model, "StripBar", ironMat, q * new Vector3(x, stripMid, BodyHalf + 0.008f), new Vector3(0.024f, stripLen + 0.02f, 0.02f), q);
                // one rune left of the strip (tier 1; each higher tier lights one more, see TierRunes below)
                RuneGlyph(model, glowMat, q, new Vector3(-0.2f, stripMid, BodyHalf + 0.003f));
            }

            // Runes of tiers 2-7: one more on every side per tier, switched on by the Vault component.
            var tierRunes = new GameObject("TierRunes");
            tierRunes.layer = layer;
            tierRunes.transform.SetParent(model.transform, false);
            Vector2[] slots = { new Vector2(0.2f, 0f), new Vector2(-0.2f, 0.19f), new Vector2(0.2f, 0.19f),
                                new Vector2(-0.2f, -0.19f), new Vector2(0.2f, -0.19f), new Vector2(-0.31f, 0f) };
            var tierGroups = new List<GameObject>();
            for (int t = 0; t < slots.Length; t++)
            {
                var g = new GameObject("Tier" + (t + 2));
                g.layer = layer;
                g.transform.SetParent(tierRunes.transform, false);
                for (int i = 0; i < 4; i++)
                {
                    var q = Quaternion.Euler(0, i * 90f, 0);
                    RuneGlyph(g, glowMat, q, new Vector3(slots[t].x, stripMid + slots[t].y, BodyHalf + 0.003f));
                }
                tierGroups.Add(g);
            }
            // flat rune inlay on top (flat, so vaults still stack)
            Box(model, "TopRune", glowMat, new Vector3(0, VaultSize + 0.002f, 0), new Vector3(0.13f, 0.004f, 0.13f), Quaternion.Euler(0, 45, 0));

            // collision: the whole block
            var col = new GameObject("Collision");
            col.layer = layer;
            col.transform.SetParent(root.transform, false);
            AddBox(col, new Vector3(0, VaultSize / 2, 0), new Vector3(VaultSize, VaultSize, VaultSize));

            // snap points on all eight corners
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

            CombineStatic(model, tierRunes);
            foreach (var g in tierGroups)
            {
                CombineStatic(g, null);
                g.SetActive(false); // a new vault is tier 1
            }
        }

        /// <summary>A small glowing rune (a stave with two slanted twigs) on a vault face.</summary>
        private static void RuneGlyph(GameObject parent, Material glowMat, Quaternion q, Vector3 localPos)
        {
            var p = q * localPos;
            Box(parent, "Rune", glowMat, p, new Vector3(0.018f, 0.12f, 0.006f), q);
            Box(parent, "RuneA", glowMat, p + q * new Vector3(-0.026f, 0.03f, 0), new Vector3(0.06f, 0.014f, 0.006f), q * Quaternion.Euler(0, 0, 40));
            Box(parent, "RuneB", glowMat, p + q * new Vector3(0.026f, 0.03f, 0), new Vector3(0.06f, 0.014f, 0.006f), q * Quaternion.Euler(0, 0, -40));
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
