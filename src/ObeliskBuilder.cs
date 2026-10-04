using System.Collections.Generic;
using UnityEngine;

namespace StorageCore
{
    /// <summary>
    /// Builds the "Storage Obelisk" model from the concept art out of simple shapes at runtime,
    /// so the mod needs no asset bundle. About 2.6 m tall with a 1.2 m square footprint; the roots
    /// dip into the ground right away and have no collision, so they never block other pieces.
    /// </summary>
    internal static partial class ObeliskBuilder
    {
        // Dimensions in meters (from the front-view board, scaled to ~2.6 m).
        private const float PlinthSize = 1.2f, PlinthH = 0.18f;
        private const float StepSize = 0.8f, StepH = 0.14f;
        private const float ShaftBottom = 0.28f, ShaftTop = 0.17f, ShaftH = 1.62f; // half widths
        private const float CapH = 0.28f;
        private const float WindowHeight = 1.2f;

        private static float ShaftY0 => PlinthH + StepH;
        private static float ShaftY1 => ShaftY0 + ShaftH;

        /// <summary>How a glowing material is derived from the obelisk colour (used to recolour obelisks in game).</summary>
        internal struct GlowSpec
        {
            public float WhiteMix, Intensity;
            public bool Standard;
        }

        internal static readonly Dictionary<Material, GlowSpec> GlowSpecs = new Dictionary<Material, GlowSpec>();

        /// <summary>Collision of the solid body only (no roots or gems), so building next to it is easy. Also on a dedicated server.</summary>
        private static void AddObeliskCollision(GameObject root, float scale)
        {
            var col = new GameObject("Collision");
            col.layer = root.layer;
            col.transform.SetParent(root.transform, false);
            AddBox(col, new Vector3(0, PlinthH / 2, 0), new Vector3(PlinthSize, PlinthH, PlinthSize));
            AddBox(col, new Vector3(0, PlinthH + StepH / 2, 0), new Vector3(StepSize, StepH, StepSize));
            AddBox(col, new Vector3(0, ShaftY0 + ShaftH / 2, 0), new Vector3(ShaftBottom * 1.8f, ShaftH, ShaftBottom * 1.8f));
            AddBox(col, new Vector3(0, ShaftY1 + CapH / 2, 0), new Vector3(ShaftTop * 1.6f, CapH, ShaftTop * 1.6f));
            if (!Mathf.Approximately(scale, 1f)) col.transform.localScale = Vector3.one * scale;
        }

        /// <summary>Materials of tiny parts (rivets, thin bars) that cast no shadow; glowing materials never do.</summary>
        private static readonly HashSet<Material> NoShadow = new HashSet<Material>();

        /// <summary>
        /// Distance culling and shadows. The LOD group of the cloned vanilla piece was removed with its model, so the
        /// model was drawn (with shadows) at any distance while loaded. Like Valheim's own pieces it now disappears
        /// when it is only a few pixels tall; glowing and tiny parts cast no shadow. Size and centre are given by hand:
        /// the prefab is inactive, so its renderers have no bounds to measure.
        /// </summary>
        /// <param name="size">Largest dimension of the model in meters (local space of the root).</param>
        /// <param name="cullHeight">Screen height fraction below which the model is hidden.</param>
        private static void AddCulling(GameObject root, GameObject model, float size, Vector3 center, float cullHeight)
        {
            try
            {
                var renderers = model.GetComponentsInChildren<Renderer>(true);
                foreach (var r in renderers)
                {
                    var m = r.sharedMaterial;
                    if (r is MeshRenderer && m != null && (GlowSpecs.ContainsKey(m) || NoShadow.Contains(m)))
                        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
                var lod = root.GetComponent<LODGroup>();
                if (lod == null) lod = root.AddComponent<LODGroup>();
                lod.localReferencePoint = center;
                lod.size = size;
                lod.SetLODs(new[] { new LOD(cullHeight, renderers) });
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Could not add distance culling (the model still works): " + e.Message);
            }
        }

        /// <summary>The colour used for the crystal, gems and sparks (a bit lighter than the rune glow).</summary>
        internal static Color CrystalColor(Color glow) => Color.Lerp(glow, Color.white, 0.3f);

        /// <param name="scale">1 = the normal 2.6 m obelisk; 1.5 = the 4 m version (everything scaled).</param>
        public static void Build(GameObject root, List<GameObject> prefabs, Color glow, bool light, float scale = 1f)
        {
            if (Util.Headless) { AddObeliskCollision(root, scale); return; } // dedicated server: no model needed
            int layer = root.layer;
            var woodSrc = FindMaterial(prefabs, "wood_pole", "wood_pole2", "wood_beam", "woodwall");

            // Stone: Valheim's own stone (copied from the vanilla stone pillar) on Unity's Standard shader, which
            // Valheim itself uses for the ward statue. Falls back to the built-in texture if that fails.
            Material stone, carved;
            var baked = StoneBake.Get(prefabs);
            var standard = FindShader(prefabs, "Standard");
            float bright = ModConfig.ObeliskStoneBrightness.Value;
            if (baked != null && standard != null)
            {
                stone = StandardStone(standard, baked, baked.Tint * bright);
                carved = StandardStone(standard, baked, baked.Tint * bright * 0.8f);
            }
            else if (baked != null)
            {
                // No Standard shader: still Valheim's stone colours, just without the bump detail.
                stone = Lit(baked.Albedo, baked.Tint * bright, 1f);
                stone.mainTextureScale = baked.Scale;
                carved = Lit(baked.Albedo, baked.Tint * bright * 0.8f, 1f);
                carved.mainTextureScale = baked.Scale;
            }
            else
            {
                stone = Lit(Textures.Stone(), Color.white * Mathf.Clamp01(bright + 0.1f), 1.25f);
                carved = Lit(Textures.Stone(), Color.white * Mathf.Clamp01(bright * 0.8f), 1.25f);
            }
            var ironMat = Lit(Textures.Iron(), Color.white, 1f);
            var rivetMat = Lit(Textures.Iron(), new Color(1.25f, 1.25f, 1.3f), 2f);
            NoShadow.Add(rivetMat);
            var rootMat = Lit(MainTexture(woodSrc) ?? Textures.Stone(), new Color(0.30f, 0.20f, 0.12f), 1f);
            // Brighter than white on purpose: Valheim's bloom only makes HDR-bright pixels glow.
            // Solid (opaque) emissive materials: they write depth, so water, fog and other see-through effects
            // behind them can no longer paint over the glow.
            _emissiveShader = standard;
            var glowMat = Emissive(glow, 0f, 2.6f);
            var runeGlowMat = Emissive(glow, 0f, 1.5f); // faint glow deep in the carved runes
            var crystalColor = CrystalColor(glow);
            // One material per facet brightness, so the gems still show their cut.
            var crystalMats = new Material[GemShades.Length];
            for (int i = 0; i < GemShades.Length; i++) crystalMats[i] = Emissive(glow, 0.3f, 1.8f * GemShades[i], 0.75f);
            string info = $"Obelisk materials: stone shader '{stone.shader.name}' (supported={stone.shader.isSupported}), texture '{stone.mainTexture?.name}' scale {stone.mainTextureScale}, " +
                          $"{(baked != null ? "Valheim stone from " + baked.Source : "built-in texture (stone copy failed)")}, Standard shader {(standard != null ? "found" : "NOT found")}, glow '{glowMat.shader.name}'";
            Plugin.Log.LogInfo(info);

            var model = new GameObject("ObeliskModel");
            model.transform.SetParent(root.transform, false);
            model.layer = layer;

            // --- stepped plinth
            MeshPart(model, "Plinth", stone, Block(new Vector3(PlinthSize, PlinthH, PlinthSize), 0.3f), new Vector3(0, PlinthH / 2, 0));
            MeshPart(model, "Step", stone, Block(new Vector3(StepSize, StepH, StepSize), 0.1f), new Vector3(0, PlinthH + StepH / 2, 0));
            // small glowing runes on the step
            for (int i = 0; i < 4; i++)
            {
                var q = Quaternion.Euler(0, i * 90f, 0);
                var p = q * new Vector3(0, PlinthH + StepH * 0.5f, StepSize / 2 + 0.003f);
                Box(model, "StepRune", glowMat, p, new Vector3(0.018f, 0.08f, 0.006f), q);
                Box(model, "StepRuneA", glowMat, p + q * new Vector3(-0.022f, 0.02f, 0), new Vector3(0.05f, 0.012f, 0.006f), q * Quaternion.Euler(0, 0, 40));
                Box(model, "StepRuneB", glowMat, p + q * new Vector3(0.022f, 0.02f, 0), new Vector3(0.05f, 0.012f, 0.006f), q * Quaternion.Euler(0, 0, -40));
            }

            // --- tapered shaft + iron bands + pyramid cap
            MeshPart(model, "Shaft", stone, Frustum(ShaftBottom, ShaftTop, ShaftH), new Vector3(0, ShaftY0, 0));
            Box(model, "BandLow", ironMat, new Vector3(0, ShaftY0 + 0.03f, 0), new Vector3(ShaftBottom * 2 + 0.04f, 0.06f, ShaftBottom * 2 + 0.04f));
            Box(model, "BandHigh", ironMat, new Vector3(0, ShaftY1 - 0.025f, 0), new Vector3(ShaftTop * 2 + 0.05f, 0.05f, ShaftTop * 2 + 0.05f));
            MeshPart(model, "Cap", stone, Pyramid(ShaftTop + 0.015f, CapH), new Vector3(0, ShaftY1, 0));
            for (int i = 0; i < 4; i++)
            {
                var q = Quaternion.Euler(0, i * 90f, 0);
                float lowHalf = ShaftBottom + 0.02f, highHalf = ShaftTop + 0.025f;
                foreach (float x in new[] { -0.2f, 0f, 0.2f })
                    Box(model, "Rivet", rivetMat, q * new Vector3(x, ShaftY0 + 0.03f, lowHalf + 0.006f), new Vector3(0.028f, 0.028f, 0.014f), q);
                foreach (float x in new[] { -0.11f, 0.11f })
                    Box(model, "Rivet", rivetMat, q * new Vector3(x, ShaftY1 - 0.025f, highHalf + 0.006f), new Vector3(0.024f, 0.024f, 0.012f), q);
                // iron band around the step's top edge, like the concept art
                Box(model, "StepBand", ironMat, q * new Vector3(0, PlinthH + StepH - 0.012f, StepSize / 2 + 0.004f), new Vector3(StepSize + 0.008f, 0.024f, 0.012f), q);
            }

            // --- faces: heart window with iron lattice and rune channels (all four sides match)
            float tilt = Mathf.Atan2(ShaftBottom - ShaftTop, ShaftH) * Mathf.Rad2Deg;
            float cos = Mathf.Cos(tilt * Mathf.Deg2Rad);
            float Along(float y) => (y - ShaftY0) / cos; // distance along the slanted face
            float winS = Along(WindowHeight);
            const float winW = 0.26f, winH = 0.24f;
            for (int i = 0; i < 4; i++)
            {
                var face = new GameObject("Face" + i);
                face.layer = layer;
                face.transform.SetParent(model.transform, false);
                face.transform.localRotation = Quaternion.Euler(0, i * 90f, 0) * Quaternion.Euler(-tilt, 0, 0);
                face.transform.localPosition = Quaternion.Euler(0, i * 90f, 0) * new Vector3(0, ShaftY0, ShaftBottom);

                // window: glowing pane, iron frame, 3x3 lattice
                Box(face, "Pane", glowMat, new Vector3(0, winS, 0.004f), new Vector3(winW, winH, 0.008f));
                float fw = 0.022f;
                Box(face, "FrameT", ironMat, new Vector3(0, winS + winH / 2, 0.012f), new Vector3(winW + fw * 2, fw, 0.02f));
                Box(face, "FrameB", ironMat, new Vector3(0, winS - winH / 2, 0.012f), new Vector3(winW + fw * 2, fw, 0.02f));
                Box(face, "FrameL", ironMat, new Vector3(-winW / 2, winS, 0.012f), new Vector3(fw, winH, 0.02f));
                Box(face, "FrameR", ironMat, new Vector3(winW / 2, winS, 0.012f), new Vector3(fw, winH, 0.02f));
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(face, "BarV", ironMat, new Vector3(k * winW / 6, winS, 0.012f), new Vector3(0.012f, winH, 0.014f));
                    Box(face, "BarH", ironMat, new Vector3(0, winS + k * winH / 6, 0.012f), new Vector3(winW, 0.012f, 0.014f));
                }

                // Carved runes: chiselled V-grooves (two slanted walls that catch the light differently)
                // with a faint glow deep inside, plus a carved zigzag band under the cap.
                var groove = new MeshBuilder();
                var thread = new MeshBuilder();
                Rune(groove, thread, 0, new Vector2(-0.15f, Along(0.95f)), 0.08f);
                Rune(groove, thread, 1, new Vector2(0.15f, Along(0.95f)), 0.08f);
                Rune(groove, thread, 2, new Vector2(-0.12f, Along(1.62f)), 0.06f);
                Rune(groove, thread, 3, new Vector2(0.12f, Along(1.62f)), 0.06f);
                float zz = Along(ShaftY1 - 0.12f);
                float halfW = ShaftTop + (ShaftBottom - ShaftTop) * (1f - (ShaftY1 - 0.12f - ShaftY0) / ShaftH);
                int teeth = 6;
                for (int k = 0; k < teeth * 2; k++)
                {
                    float x0 = -halfW + 0.03f + k * (halfW * 2 - 0.06f) / (teeth * 2);
                    float x1 = -halfW + 0.03f + (k + 1) * (halfW * 2 - 0.06f) / (teeth * 2);
                    float y0 = zz + (k % 2 == 0 ? -0.018f : 0.018f), y1 = zz + (k % 2 == 0 ? 0.018f : -0.018f);
                    Groove(groove, null, new Vector2(x0, y0), new Vector2(x1, y1), 0.016f, 0.0015f + (k % 2) * 0.0004f);
                }
                MeshPart(face, "Runes", carved, groove.Build("StorageObelisk_Runes", true), Vector3.zero);
                MeshPart(face, "RuneGlow", runeGlowMat, thread.Build("StorageObelisk_RuneGlow", true), Vector3.zero);

                // rune channels: two down to the base, two up towards the cap
                float lowTop = winS - winH / 2 - fw, lowBot = Along(ShaftY0 + 0.07f);
                float highBot = winS + winH / 2 + fw, highTop = Along(ShaftY1 - 0.06f);
                foreach (float x in new[] { -0.075f, 0.075f })
                {
                    Channel(face, glowMat, x, lowBot, lowTop);
                    Channel(face, glowMat, x * 0.6f, highBot, highTop);
                }
            }

            // --- floating crystal with a few orbiting stones
            var crown = new GameObject("Crown");
            crown.layer = layer;
            crown.transform.SetParent(model.transform, false);
            crown.transform.localPosition = new Vector3(0, ShaftY1 + CapH + 0.08f + 0.18f, 0);
            var crystal = new MeshBuilder();
            Gem(crystal, Vector3.zero, Quaternion.identity, 0.09f, 0.18f);
            MeshPart(crown, "Crystal", crystalMats, crystal.Build("StorageObelisk_Crystal", true), Vector3.zero);
            for (int i = 0; i < 3; i++)
            {
                var q = Quaternion.Euler(0, i * 120f + 20f, 0);
                MeshPart(crown, "Pebble", stone, Block(new Vector3(0.035f, 0.03f, 0.03f), i * 0.3f), q * new Vector3(0.22f, -0.04f + i * 0.03f, 0), q * Quaternion.Euler(20, 30, 10));
            }
            crown.AddComponent<ObeliskFloat>();
            if (ModConfig.ObeliskAura.Value) AddAura(crown, prefabs, crystalColor);

            // --- root cables and glowing gems around the base (visual only, one mesh each, no collision)
            var roots = new MeshBuilder();
            var rootGlow = new MeshBuilder();
            BuildRoots(roots, rootGlow);
            MeshPart(model, "Roots", rootMat, roots.Build("StorageObelisk_Roots", true), Vector3.zero);
            MeshPart(model, "RootGlow", glowMat, rootGlow.Build("StorageObelisk_RootGlow", true), Vector3.zero);
            var gems = new MeshBuilder();
            BuildBaseGems(gems);
            MeshPart(model, "BaseGems", crystalMats, gems.Build("StorageObelisk_BaseGems", true), Vector3.zero);

            if (light)
            {
                var lgo = new GameObject("Glow");
                lgo.transform.SetParent(model.transform, false);
                lgo.transform.localPosition = new Vector3(0, WindowHeight + 0.2f, 0);
                var l = lgo.AddComponent<Light>();
                l.type = LightType.Point;
                l.color = glow;
                l.range = 4f;
                l.intensity = 0.8f;
                l.shadows = LightShadows.None;
            }

            AddObeliskCollision(root, scale);

            // Fewer draw calls: everything that does not move is merged into one mesh per material.
            CombineStatic(model, crown);

            if (!Mathf.Approximately(scale, 1f))
            {
                model.transform.localScale = Vector3.one * scale;
                foreach (var l in model.GetComponentsInChildren<Light>(true)) l.range *= scale;
            }

            // About 2.8 m from the ground to the top of the crystal; hidden below 1.5 % of the screen height (~150 m).
            AddCulling(root, model, 2.8f * scale, new Vector3(0, 1.4f * scale, 0), 0.015f);
        }

        /// <summary>
        /// Merges all static parts of the model (stone, iron, runes, roots, gems ...) into one mesh per material.
        /// The floating crown keeps its own parts because it moves. Looks identical, but ~150 renderers become ~12.
        /// </summary>
        private static void CombineStatic(GameObject model, GameObject keep)
        {
            try
            {
                var toModel = model.transform.worldToLocalMatrix;
                var groups = new Dictionary<Material, List<CombineInstance>>();
                var order = new List<Material>();
                var remove = new List<GameObject>();
                foreach (var r in model.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (keep != null && r.transform.IsChildOf(keep.transform)) continue;
                    var mf = r.GetComponent<MeshFilter>();
                    var mesh = mf != null ? mf.sharedMesh : null;
                    if (mesh == null || !mesh.isReadable) continue;
                    var mats = r.sharedMaterials;
                    for (int i = 0; i < mesh.subMeshCount && i < mats.Length; i++)
                    {
                        if (mats[i] == null) continue;
                        if (!groups.TryGetValue(mats[i], out var list)) { groups[mats[i]] = list = new List<CombineInstance>(); order.Add(mats[i]); }
                        list.Add(new CombineInstance { mesh = mesh, subMeshIndex = i, transform = toModel * r.transform.localToWorldMatrix });
                    }
                    remove.Add(r.gameObject);
                }
                foreach (var m in order)
                {
                    var combined = new Mesh { name = "StorageObelisk_" + m.name };
                    combined.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                    combined.CombineMeshes(groups[m].ToArray(), true, true);
                    combined.RecalculateBounds();
                    var go = new GameObject("Part_" + m.name);
                    go.layer = model.layer;
                    go.transform.SetParent(model.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = combined;
                    go.AddComponent<MeshRenderer>().sharedMaterial = m;
                }
                // Remove the originals (their GameObjects only held the mesh; lights and the crown stay).
                foreach (var go in remove)
                {
                    if (go == null) continue;
                    foreach (var r in go.GetComponents<MeshRenderer>()) Object.DestroyImmediate(r);
                    foreach (var f in go.GetComponents<MeshFilter>()) Object.DestroyImmediate(f);
                }
                RemoveEmpty(model.transform, keep != null ? keep.transform : null);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Could not merge the obelisk meshes (it still works, just a bit slower): " + e.Message);
            }
        }

        private static void RemoveEmpty(Transform t, Transform keep)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
            {
                var c = t.GetChild(i);
                if (c == keep) continue;
                RemoveEmpty(c, keep);
                if (c.childCount == 0 && c.GetComponents<Component>().Length == 1) Object.DestroyImmediate(c.gameObject);
            }
        }

        // ------------------------------------------------------------------ runes
        // Elder-futhark style runes as line segments in a -1..1 box.
        private static readonly Vector2[][] RuneShapes =
        {
            new[] { new Vector2(0, -1), new Vector2(0, 1), new Vector2(0, 0.1f), new Vector2(-0.7f, 0.9f), new Vector2(0, 0.1f), new Vector2(0.7f, 0.9f) }, // algiz
            new[] { new Vector2(0, -1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(-0.6f, 0.4f), new Vector2(0, 1), new Vector2(0.6f, 0.4f) },   // tiwaz
            new[] { new Vector2(-0.3f, -1), new Vector2(-0.3f, 1), new Vector2(-0.3f, 0.1f), new Vector2(0.5f, 0.55f), new Vector2(-0.3f, 0.6f), new Vector2(0.5f, 1f) }, // fehu
            new[] { new Vector2(0, -1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(0.6f, 0.5f), new Vector2(0.6f, 0.5f), new Vector2(0, 0), new Vector2(0, 0), new Vector2(0.6f, -0.5f) } // raido-ish
        };

        private static void Rune(MeshBuilder groove, MeshBuilder thread, int type, Vector2 center, float size)
        {
            var pts = RuneShapes[type % RuneShapes.Length];
            for (int i = 0, n = 0; i + 1 < pts.Length; i += 2, n++)
                Groove(groove, thread, center + pts[i] * size, center + pts[i + 1] * size, size * 0.3f, 0.0015f + n * 0.0004f);
        }

        /// <summary>
        /// A chiselled V-groove from a to b on the face (face normal = +z). Both long walls and both pointed ends
        /// get their own slanted normal, so light and shadow make it read as cut into the stone.
        /// </summary>
        private static void Groove(MeshBuilder mb, MeshBuilder thread, Vector2 a, Vector2 b, float width, float z)
        {
            var d = b - a;
            if (d.sqrMagnitude < 1e-8f) return;
            var t = d.normalized;
            var n = new Vector2(-t.y, t.x);
            float e = width * 0.5f;
            Vector3 P(Vector2 p) => new Vector3(p.x, p.y, z);
            Vector2 UV(Vector2 p) => new Vector2(0.5f - p.x, p.y); // same layout as the shaft faces
            var l0 = a - t * e + n * e; var l1 = b + t * e + n * e;
            var r0 = a - t * e - n * e; var r1 = b + t * e - n * e;
            const float k = 0.95f; // wall slope (about 45 degrees)
            var out3 = Vector3.forward;
            var nL = (out3 - new Vector3(n.x, n.y, 0) * k).normalized;
            var nR = (out3 + new Vector3(n.x, n.y, 0) * k).normalized;
            var nS = (out3 + new Vector3(t.x, t.y, 0) * k).normalized;
            var nE = (out3 - new Vector3(t.x, t.y, 0) * k).normalized;
            mb.Quad(P(l0), P(l1), P(b), P(a), nL, UV(l0), UV(l1), UV(b), UV(a));
            mb.Quad(P(r1), P(r0), P(a), P(b), nR, UV(r1), UV(r0), UV(a), UV(b));
            mb.Tri(P(r0), P(l0), P(a), nS, UV(r0), UV(l0), UV(a));
            mb.Tri(P(l1), P(r1), P(b), nE, UV(l1), UV(r1), UV(b));
            if (thread != null)
            {
                float g = width * 0.09f;
                var gz = z + 0.0006f;
                mb = thread;
                mb.Quad(new Vector3(a.x + n.x * g, a.y + n.y * g, gz), new Vector3(b.x + n.x * g, b.y + n.y * g, gz),
                        new Vector3(b.x - n.x * g, b.y - n.y * g, gz), new Vector3(a.x - n.x * g, a.y - n.y * g, gz),
                        out3, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            }
        }

        private static void Channel(GameObject face, Material glow, float x, float s0, float s1)
        {
            if (s1 <= s0) return;
            Box(face, "Rune", glow, new Vector3(x, (s0 + s1) / 2, 0.003f), new Vector3(0.016f, s1 - s0, 0.006f));
            Box(face, "RuneDot", glow, new Vector3(x, s0, 0.004f), new Vector3(0.03f, 0.03f, 0.008f), Quaternion.Euler(0, 0, 45));
        }

        // ------------------------------------------------------------------ roots and gems
        private static void BuildRoots(MeshBuilder wood, MeshBuilder glow)
        {
            float edge = PlinthSize / 2;
            for (int side = 0; side < 4; side++)
            {
                var q = Quaternion.Euler(0, side * 90f, 0);
                Vector3 S(float x, float y, float zOut) => q * new Vector3(x, y, zOut);

                // Thick root out of the plinth side near a corner, bending straight into the ground.
                float cx = 0.4f + (side % 2) * 0.05f;
                Cable(wood, glow, new[] { S(cx, 0.11f, edge - 0.03f), S(cx + 0.03f, 0.08f, edge + 0.1f), S(cx + 0.07f, -0.02f, edge + 0.2f), S(cx + 0.1f, -0.24f, edge + 0.27f) },
                      0.068f, 0.04f, true);

                // Cables that come out from under the step, run over the plinth and drape down its edge.
                float[][] drapes =
                {
                    new[] { 0.22f, 0.05f }, new[] { -0.26f, -0.06f }, new[] { 0.3f, 0.07f }, new[] { -0.2f, -0.04f }
                };
                var dr = drapes[side];
                Drape(wood, glow, S, dr[0], dr[1], 0.045f);
                if (side == 2) Drape(wood, glow, S, -0.1f, -0.05f, 0.035f);
                if (side == 0) Drape(wood, glow, S, -0.05f, 0.03f, 0.032f);

                // Small tendrils low on the plinth sides.
                float[] tx = { -0.12f + side * 0.03f, -0.38f + (side % 2) * 0.06f };
                for (int k = 0; k < tx.Length; k++)
                {
                    float x = tx[k], dx = k == 0 ? 0.05f : -0.06f;
                    Cable(wood, glow, new[] { S(x, 0.06f, edge - 0.02f), S(x + dx * 0.4f, 0.03f, edge + 0.07f), S(x + dx, -0.12f, edge + 0.13f) },
                          0.028f, 0.018f, (side + k) % 2 == 0);
                }
            }
        }

        private static void Drape(MeshBuilder wood, MeshBuilder glow, System.Func<float, float, float, Vector3> S, float x, float dx, float r)
        {
            float top = PlinthH + r * 0.55f;
            Cable(wood, glow, new[]
            {
                S(x, top, StepSize / 2 - 0.03f),
                S(x + dx * 0.3f, top, PlinthSize / 2 - 0.1f),
                S(x + dx * 0.55f, PlinthH - 0.01f, PlinthSize / 2 + r * 0.5f),
                S(x + dx * 0.75f, 0.04f, PlinthSize / 2 + r * 1.0f),
                S(x + dx, -0.2f, PlinthSize / 2 + 0.1f)
            }, r, r * 0.65f, true);
        }

        /// <summary>A smooth tapered tube through the control points, with an optional glowing vein on top.</summary>
        private static void Cable(MeshBuilder wood, MeshBuilder glow, Vector3[] ctrl, float r0, float r1, bool vein)
        {
            var pts = CatmullRom(ctrl, 5);
            int n = pts.Count;
            const int sides = 7;
            var tan = new Vector3[n];
            for (int i = 0; i < n; i++)
                tan[i] = (pts[Mathf.Min(i + 1, n - 1)] - pts[Mathf.Max(i - 1, 0)]).normalized;
            var nrm = new Vector3[n];
            var start = Vector3.Cross(tan[0], Vector3.up);
            if (start.sqrMagnitude < 1e-4f) start = Vector3.Cross(tan[0], Vector3.right);
            nrm[0] = start.normalized;
            for (int i = 1; i < n; i++)
            {
                var v = nrm[i - 1] - tan[i] * Vector3.Dot(nrm[i - 1], tan[i]);
                nrm[i] = v.sqrMagnitude > 1e-6f ? v.normalized : nrm[i - 1];
            }
            float len = 0;
            var rings = new Vector3[n, sides + 1];
            var dirs = new Vector3[n, sides + 1];
            var vcoord = new float[n];
            for (int i = 0; i < n; i++)
            {
                if (i > 0) len += (pts[i] - pts[i - 1]).magnitude;
                vcoord[i] = len * 3f;
                float r = Mathf.Lerp(r0, r1, (float)i / (n - 1)) * (1f + 0.08f * Mathf.Sin(i * 1.7f));
                var bi = Vector3.Cross(tan[i], nrm[i]);
                for (int s = 0; s <= sides; s++)
                {
                    float a = s * Mathf.PI * 2f / sides;
                    var dir = nrm[i] * Mathf.Cos(a) + bi * Mathf.Sin(a);
                    dirs[i, s] = dir;
                    rings[i, s] = pts[i] + dir * r;
                }
            }
            for (int i = 0; i + 1 < n; i++)
                for (int s = 0; s < sides; s++)
                {
                    wood.Quad(rings[i, s], rings[i, s + 1], rings[i + 1, s + 1], rings[i + 1, s],
                        dirs[i, s], dirs[i, s + 1], dirs[i + 1, s + 1], dirs[i + 1, s],
                        new Vector2((float)s / sides, vcoord[i]), new Vector2((float)(s + 1) / sides, vcoord[i]),
                        new Vector2((float)(s + 1) / sides, vcoord[i + 1]), new Vector2((float)s / sides, vcoord[i + 1]));
                }
            if (!vein) return;
            // Glowing vein along the outer top side of the cable.
            var vpts = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                var radial = new Vector3(pts[i].x, 0, pts[i].z).normalized;
                var o = Vector3.up + radial * 0.6f;
                o = (o - tan[i] * Vector3.Dot(o, tan[i])).normalized;
                float r = Mathf.Lerp(r0, r1, (float)i / (n - 1));
                vpts[i] = pts[i] + o * r * 0.85f;
            }
            for (int i = 0; i + 1 < n; i++)
            {
                var side = Vector3.Cross(tan[i], (vpts[i] - pts[i]).normalized).normalized * 0.006f;
                var up = (vpts[i] - pts[i]).normalized * 0.006f;
                var side2 = Vector3.Cross(tan[i + 1], (vpts[i + 1] - pts[i + 1]).normalized).normalized * 0.006f;
                var up2 = (vpts[i + 1] - pts[i + 1]).normalized * 0.006f;
                // two crossed strips, so the vein is visible from every angle (unlit, drawn from both sides)
                var flatN = (vpts[i] - pts[i]).normalized;              // normal of the flat strip
                var edgeN = Vector3.Cross(tan[i], flatN).normalized;     // normal of the upright strip
                glow.QuadBothSides(vpts[i] - side, vpts[i] + side, vpts[i + 1] + side2, vpts[i + 1] - side2, flatN);
                glow.QuadBothSides(vpts[i] - up, vpts[i] + up, vpts[i + 1] + up2, vpts[i + 1] - up2, edgeN);
            }
        }

        private static List<Vector3> CatmullRom(Vector3[] c, int perSpan)
        {
            var res = new List<Vector3>();
            for (int i = 0; i + 1 < c.Length; i++)
            {
                var p0 = c[Mathf.Max(i - 1, 0)];
                var p1 = c[i];
                var p2 = c[i + 1];
                var p3 = c[Mathf.Min(i + 2, c.Length - 1)];
                for (int s = 0; s < perSpan; s++)
                {
                    float t = (float)s / perSpan, t2 = t * t, t3 = t2 * t;
                    res.Add(0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3));
                }
            }
            res.Add(c[c.Length - 1]);
            return res;
        }

        /// <summary>Glowing crystal clusters on the plinth corners and a few in the ground between the roots.</summary>
        private static void BuildBaseGems(MeshBuilder mb)
        {
            var rnd = new System.Random(4711);
            float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
            void Cluster(Vector3 at, int count, float scale)
            {
                for (int i = 0; i < count; i++)
                {
                    float h = R(0.045f, 0.09f) * scale * (i == 0 ? 1.3f : 1f);
                    float r = h * R(0.28f, 0.36f);
                    var off = i == 0 ? Vector3.zero : Quaternion.Euler(0, R(0, 360), 0) * new Vector3(R(0.03f, 0.06f) * scale, 0, 0);
                    var tiltDir = i == 0 ? Vector3.zero : off.normalized;
                    var rot = Quaternion.FromToRotation(Vector3.up, (Vector3.up + tiltDir * R(0.2f, 0.6f)).normalized) * Quaternion.Euler(0, R(0, 90), 0);
                    // sunk a little into whatever it grows from
                    Gem(mb, at + off + rot * new Vector3(0, h * 0.55f, 0), rot, r, h);
                }
            }
            float c = PlinthSize / 2 - 0.1f;
            Cluster(new Vector3(c, PlinthH, c), 3, 1f);
            Cluster(new Vector3(-c, PlinthH, c - 0.04f), 2, 0.8f);
            Cluster(new Vector3(-c + 0.03f, PlinthH, -c), 3, 0.9f);
            Cluster(new Vector3(c - 0.02f, PlinthH, -c + 0.03f), 2, 0.75f);
            // on the ground between the roots
            foreach (float ang in new[] { 25f, 118f, 205f, 300f })
                Cluster(Quaternion.Euler(0, ang, 0) * new Vector3(0, -0.01f, PlinthSize / 2 + 0.14f), 3, 0.85f);
            // two tiny ones where the step meets the plinth
            Cluster(new Vector3(StepSize / 2 + 0.03f, PlinthH, 0.18f), 1, 0.5f);
            Cluster(new Vector3(-0.2f, PlinthH, -StepSize / 2 - 0.03f), 1, 0.5f);
        }

        /// <summary>An octahedral gem; each facet gets its own brightness so the unlit glow still shows its cut.</summary>
        private static void Gem(MeshBuilder mb, Vector3 center, Quaternion rot, float r, float halfH)
        {
            Vector3[] ring = { new Vector3(r, 0, 0), new Vector3(0, 0, r), new Vector3(-r, 0, 0), new Vector3(0, 0, -r) };
            var up = new Vector3(0, halfH, 0);
            var down = new Vector3(0, -halfH, 0);
            int[] facet = { 0, 2, 1, 3, 0, 2, 1, 3 }; // index into GemShades per triangle
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                var outDir = rot * (ring[i] + ring[j]);
                mb.Sub = facet[i * 2];
                mb.Tri(center + rot * ring[i], center + rot * ring[j], center + rot * up, (outDir + rot * up).normalized, Vector2.zero, Vector2.zero, Vector2.zero);
                mb.Sub = facet[i * 2 + 1];
                mb.Tri(center + rot * ring[j], center + rot * ring[i], center + rot * down, (outDir + rot * down).normalized, Vector2.zero, Vector2.zero, Vector2.zero);
            }
            mb.Sub = 0;
        }

        // ------------------------------------------------------------------ scene helpers
        private static Mesh _cube;

        private static Mesh Colored(PrimitiveType type, ref Mesh cache)
        {
            if (cache != null) return cache;
            var tmp = GameObject.CreatePrimitive(type);
            var src = tmp.GetComponent<MeshFilter>().sharedMesh;
            cache = Object.Instantiate(src);
            cache.name = "StorageObelisk_" + type;
            var cols = new Color[cache.vertexCount];
            for (int i = 0; i < cols.Length; i++) cols[i] = Color.white;
            cache.colors = cols;
            Object.DestroyImmediate(tmp);
            return cache;
        }

        private static GameObject Box(GameObject parent, string name, Material m, Vector3 pos, Vector3 size, Quaternion? rot = null)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.GetComponent<MeshFilter>().sharedMesh = Colored(PrimitiveType.Cube, ref _cube);
            go.name = name;
            go.layer = parent.layer;
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot ?? Quaternion.identity;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = m;
            return go;
        }

        private static void MeshPart(GameObject parent, string name, Material[] mats, Mesh mesh, Vector3 pos, Quaternion? rot = null)
        {
            if (mesh == null) return;
            var go = new GameObject(name);
            go.layer = parent.layer;
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot ?? Quaternion.identity;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            var use = new Material[mesh.subMeshCount];
            for (int i = 0; i < use.Length; i++) use[i] = mats[Mathf.Min(i, mats.Length - 1)];
            r.sharedMaterials = use;
        }

        private static void MeshPart(GameObject parent, string name, Material m, Mesh mesh, Vector3 pos, Quaternion? rot = null)
        {
            if (mesh == null) return;
            var go = new GameObject(name);
            go.layer = parent.layer;
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot ?? Quaternion.identity;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = m;
        }

        private static void AddBox(GameObject go, Vector3 center, Vector3 size)
        {
            var bc = go.AddComponent<BoxCollider>();
            bc.center = center;
            bc.size = size;
        }

        // ------------------------------------------------------------------ materials
        private static Material FindMaterial(List<GameObject> prefabs, params string[] names)
        {
            foreach (var n in names)
            {
                foreach (var p in prefabs)
                {
                    if (p == null || p.name != n) continue;
                    foreach (var r in p.GetComponentsInChildren<MeshRenderer>(true))
                        if (r.sharedMaterial != null) return r.sharedMaterial;
                }
            }
            return null;
        }

        private static Texture MainTexture(Material m)
        {
            if (m == null) return null;
            try
            {
                if (m.HasProperty("_MainTex") && m.mainTexture != null) return m.mainTexture;
                foreach (var n in m.GetTexturePropertyNames())
                    if (n.IndexOf("Main", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("Albedo", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var t = m.GetTexture(n);
                        if (t != null) return t;
                    }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// Standard shader with exactly the keywords Valheim's ward statue uses (_NORMALMAP _EMISSION), so the
        /// shader variant is guaranteed to be in the game build.
        /// </summary>
        private static Material StandardStone(Shader standard, StoneBake.Result b, Color tint)
        {
            var m = new Material(standard) { name = "StorageObelisk_Stone" };
            m.SetTexture("_MainTex", b.Albedo);
            m.SetTextureScale("_MainTex", b.Scale);
            m.SetColor("_Color", new Color(tint.r, tint.g, tint.b, 1f));
            m.SetTexture("_BumpMap", b.Normal);
            m.SetFloat("_BumpScale", 1f);
            m.SetColor("_EmissionColor", Color.black);
            m.SetFloat("_Glossiness", b.Glossiness);
            m.SetFloat("_Metallic", 0f);
            m.EnableKeyword("_NORMALMAP");
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            return m;
        }

        /// <summary>Shader.Find misses shaders that are only loaded through materials, so also look at loaded shaders and prefabs.</summary>
        private static Shader FindShader(List<GameObject> prefabs, string name)
        {
            var sh = Shader.Find(name);
            if (sh != null && sh.isSupported) return sh;
            try
            {
                foreach (var s in Resources.FindObjectsOfTypeAll<Shader>())
                    if (s != null && s.name == name && s.isSupported) return s;
            }
            catch { }
            foreach (var pn in new[] { "guard_stone", "piece_workbench", "portal_wood" })
                foreach (var p in prefabs)
                {
                    if (p == null || p.name != pn) continue;
                    foreach (var r in p.GetComponentsInChildren<Renderer>(true))
                        foreach (var m in r.sharedMaterials)
                            if (m != null && m.shader != null && m.shader.name == name) return m.shader;
                }
            return null;
        }

        private static Shader LitShader()
        {
            return Shader.Find("Legacy Shaders/Diffuse") ?? Shader.Find("Diffuse") ?? Shader.Find("Standard");
        }

        private static Material Lit(Texture tex, Color color, float tiling)
        {
            var m = new Material(LitShader()) { name = "StorageObelisk_Lit" };
            if (tex != null)
            {
                m.mainTexture = tex;
                m.mainTextureScale = new Vector2(tiling, tiling);
            }
            m.color = color;
            return m;
        }

        private static readonly float[] GemShades = { 1f, 0.85f, 0.68f, 0.52f };
        private static Shader _emissiveShader;

        /// <summary>
        /// Glowing material: Standard shader, nearly black surface plus HDR emission (bloom makes it glow). Opaque, so
        /// it is drawn with the solid geometry and nothing see-through can cover it. Same keywords as Valheim's ward
        /// statue, so the shader variant exists in the game.
        /// </summary>
        private static Material Emissive(Color glow, float whiteMix, float intensity, float gloss = 0.4f)
        {
            var c = Color.Lerp(glow, Color.white, whiteMix);
            if (_emissiveShader == null)
            {
                var u = Unlit(c * intensity);
                GlowSpecs[u] = new GlowSpec { WhiteMix = whiteMix, Intensity = intensity, Standard = false };
                return u;
            }
            var m = new Material(_emissiveShader) { name = "StorageObelisk_Glow" + GlowSpecs.Count };
            GlowSpecs[m] = new GlowSpec { WhiteMix = whiteMix, Intensity = intensity, Standard = true };
            m.SetColor("_Color", new Color(c.r * 0.12f, c.g * 0.12f, c.b * 0.12f, 1f));
            m.SetColor("_EmissionColor", new Color(c.r * intensity, c.g * intensity, c.b * intensity, 1f));
            m.SetFloat("_Glossiness", gloss);
            m.SetFloat("_Metallic", 0f);
            m.EnableKeyword("_NORMALMAP");
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            return m;
        }

        /// <summary>
        /// Copies the ward stone's glow effect (halo, sparks) onto the crystal and recolours it to the crystal colour.
        /// </summary>
        private static void AddAura(GameObject crown, List<GameObject> prefabs, Color color)
        {
            try
            {
                GameObject ward = null;
                foreach (var p in prefabs) if (p != null && p.name == "guard_stone") { ward = p; break; }
                if (ward == null) return;
                GameObject src = null;
                var pa = ward.GetComponent<PrivateArea>();
                if (pa != null && pa.m_enabledEffect != null) src = pa.m_enabledEffect;
                if (src == null) { var t = ward.transform.Find("WayEffect"); if (t != null) src = t.gameObject; }
                if (src == null) return;

                var fx = Object.Instantiate(src, crown.transform, false);
                fx.name = "Aura";
                fx.transform.localPosition = Vector3.zero;
                fx.transform.localRotation = Quaternion.identity;
                fx.transform.localScale = Vector3.one * AuraScale;
                fx.SetActive(true);

                foreach (var ps in fx.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var main = ps.main;
                    main.startColor = Recolor(main.startColor, color);
                    main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                    var col = ps.colorOverLifetime;
                    if (col.enabled) col.color = Recolor(col.color, Color.white);
                }
                foreach (var r in fx.GetComponentsInChildren<ParticleSystemRenderer>(true))
                {
                    var mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (mats[i] == null) continue;
                        var m = new Material(mats[i]);
                        foreach (var prop in new[] { "_TintColor", "_Color" })
                            if (m.HasProperty(prop))
                            {
                                var c = m.GetColor(prop);
                                float l = Mathf.Max(c.r, c.g, c.b); // keep brightness, drop the ward's orange
                                m.SetColor(prop, new Color(l, l, l, c.a));
                            }
                        mats[i] = m;
                    }
                    r.sharedMaterials = mats;
                }
                foreach (var l in fx.GetComponentsInChildren<Light>(true)) l.color = color;
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Could not add the crystal aura: " + e.Message);
            }
        }

        private const float AuraScale = 0.6f;

        internal static ParticleSystem.MinMaxGradient Recolor(ParticleSystem.MinMaxGradient g, Color c)
        {
            switch (g.mode)
            {
                case ParticleSystemGradientMode.Color:
                    return new ParticleSystem.MinMaxGradient(WithAlpha(c, g.color.a));
                case ParticleSystemGradientMode.TwoColors:
                    return new ParticleSystem.MinMaxGradient(WithAlpha(c, g.colorMin.a), WithAlpha(Color.Lerp(c, Color.white, 0.35f), g.colorMax.a));
                case ParticleSystemGradientMode.Gradient:
                    return new ParticleSystem.MinMaxGradient(Tint(g.gradient, c));
                case ParticleSystemGradientMode.TwoGradients:
                    return new ParticleSystem.MinMaxGradient(Tint(g.gradientMin, c), Tint(g.gradientMax, c));
                case ParticleSystemGradientMode.RandomColor:
                    var r = new ParticleSystem.MinMaxGradient(Tint(g.gradient, c));
                    r.mode = ParticleSystemGradientMode.RandomColor;
                    return r;
                default:
                    return g;
            }
        }

        private static Color WithAlpha(Color c, float a) => new Color(c.r, c.g, c.b, a);

        private static Gradient Tint(Gradient src, Color c)
        {
            if (src == null) return null;
            var g = new Gradient();
            var keys = src.colorKeys;
            for (int i = 0; i < keys.Length; i++) keys[i] = new GradientColorKey(c, keys[i].time);
            g.SetKeys(keys, src.alphaKeys);
            g.mode = src.mode;
            return g;
        }

        private static Material Unlit(Color c)
        {
            var sh = Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default") ?? LitShader();
            var m = new Material(sh) { name = "StorageObelisk_Glow" };
            m.color = new Color(c.r, c.g, c.b, 1f);
            m.renderQueue = 2450; // with the opaque geometry, before transparent effects
            return m;
        }

        // ------------------------------------------------------------------ meshes (flat shaded, UVs in meters)
        /// <summary>Box centred on its origin. Texture u runs left to right on each side (0.5 = middle), v from the bottom.</summary>
        private static Mesh Block(Vector3 size, float vOffset)
        {
            var mb = new MeshBuilder();
            var h = size / 2;
            Vector3[] ns = { Vector3.forward, Vector3.back, Vector3.right, Vector3.left, Vector3.up, Vector3.down };
            foreach (var n in ns)
            {
                var u = Mathf.Abs(n.y) > 0.5f ? Vector3.forward : Vector3.up;
                var r = Vector3.Cross(n, u);
                float hw = Mathf.Abs(Vector3.Dot(h, Abs(r))), hh = Mathf.Abs(Vector3.Dot(h, Abs(u)));
                var c = Vector3.Scale(n, h);
                Vector3 lb = c - r * hw - u * hh, lt = c - r * hw + u * hh, rt = c + r * hw + u * hh, rb = c + r * hw - u * hh;
                Vector2 UV(Vector3 p) => new Vector2(0.5f + Vector3.Dot(p, r), Vector3.Dot(p, u) + hh + vOffset);
                mb.Quad(lb, lt, rt, rb, n, UV(lb), UV(lt), UV(rt), UV(rb));
            }
            return mb.Build("StorageObelisk_Block", true);
        }

        private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        private static Mesh Frustum(float b, float t, float h)
        {
            var mb = new MeshBuilder();
            float slant = Mathf.Sqrt(h * h + (b - t) * (b - t));
            Vector3[] dirs = { Vector3.forward, Vector3.right, Vector3.back, Vector3.left };
            foreach (var d in dirs)
            {
                var r = Vector3.Cross(d, Vector3.up);
                Vector3 lb = d * b - r * b, rb = d * b + r * b;
                Vector3 lt = d * t - r * t + Vector3.up * h, rt = d * t + r * t + Vector3.up * h;
                var n = Vector3.Cross(rt - lb, lt - rb); // orientation fixed by the builder
                if (Vector3.Dot(n, d) < 0) n = -n;
                n.Normalize();
                mb.Quad(lb, lt, rt, rb, n, new Vector2(0.5f - b, 0), new Vector2(0.5f - t, slant), new Vector2(0.5f + t, slant), new Vector2(0.5f + b, 0));
            }
            mb.Quad(new Vector3(-t, h, -t), new Vector3(-t, h, t), new Vector3(t, h, t), new Vector3(t, h, -t), Vector3.up,
                Vector2.zero, new Vector2(0, t * 2), new Vector2(t * 2, t * 2), new Vector2(t * 2, 0));
            return mb.Build("StorageObelisk_Shaft", true);
        }

        private static Mesh Pyramid(float b, float h)
        {
            var mb = new MeshBuilder();
            float slant = Mathf.Sqrt(h * h + b * b);
            var apex = new Vector3(0, h, 0);
            Vector3[] dirs = { Vector3.forward, Vector3.right, Vector3.back, Vector3.left };
            foreach (var d in dirs)
            {
                var r = Vector3.Cross(d, Vector3.up);
                Vector3 lb = d * b - r * b, rb = d * b + r * b;
                var n = Vector3.Cross(rb - lb, apex - lb);
                if (Vector3.Dot(n, d) < 0) n = -n;
                mb.Tri(lb, apex, rb, n.normalized, new Vector2(0.5f - b, 1.8f), new Vector2(0.5f, 1.8f + slant), new Vector2(0.5f + b, 1.8f));
            }
            return mb.Build("StorageObelisk_Cap", true);
        }
    }

    /// <summary>Collects triangles and makes sure every one faces the way it is meant to (Unity culls back faces).</summary>
    internal class MeshBuilder
    {
        private readonly List<Vector3> _v = new List<Vector3>();
        private readonly List<Vector3> _n = new List<Vector3>();
        private readonly List<Vector2> _uv = new List<Vector2>();
        private readonly List<Color> _c = new List<Color>();
        private readonly List<List<int>> _t = new List<List<int>> { new List<int>() };
        public Color Color = Color.white;
        /// <summary>Submesh (material slot) that new triangles go into.</summary>
        public int Sub;

        private int Add(Vector3 p, Vector3 n, Vector2 uv)
        {
            _v.Add(p); _n.Add(n); _uv.Add(uv); _c.Add(Color);
            return _v.Count - 1;
        }

        /// <summary>Triangle with one normal; winding is flipped if needed so its front faces along the normal.</summary>
        public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 n, Vector2 ua, Vector2 ub, Vector2 uc)
            => Tri(a, b, c, n, n, n, ua, ub, uc);

        public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Vector2 ua, Vector2 ub, Vector2 uc)
        {
            var facing = na + nb + nc;
            // Unity: clockwise seen from the front; the front side is along Cross(b - a, c - a).
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), facing) < 0)
            {
                var tp = b; b = c; c = tp;
                var tn = nb; nb = nc; nc = tn;
                var tu = ub; ub = uc; uc = tu;
            }
            while (_t.Count <= Sub) _t.Add(new List<int>());
            var t = _t[Sub];
            t.Add(Add(a, na, ua)); t.Add(Add(b, nb, ub)); t.Add(Add(c, nc, uc));
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
            => Quad(a, b, c, d, n, n, n, n, ua, ub, uc, ud);

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd,
                         Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
        {
            Tri(a, b, c, na, nb, nc, ua, ub, uc);
            Tri(a, c, d, na, nc, nd, ua, uc, ud);
        }

        /// <summary>A quad visible from both sides (for thin strips).</summary>
        public void QuadBothSides(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n)
        {
            Quad(a, b, c, d, n, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            Quad(a, b, c, d, -n, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
        }

        public Mesh Build(string name, bool lit)
        {
            if (_v.Count == 0) return null;
            var m = new Mesh { name = name };
            if (_v.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(_v);
            var normals = new List<Vector3>(_n.Count);
            foreach (var n in _n) normals.Add(n.sqrMagnitude > 0 ? n.normalized : Vector3.up);
            m.SetNormals(normals);
            m.SetUVs(0, _uv);
            m.SetColors(_c);
            m.subMeshCount = _t.Count;
            for (int i = 0; i < _t.Count; i++) m.SetTriangles(_t[i], i);
            m.RecalculateBounds();
            if (lit) m.RecalculateTangents();
            return m;
        }
    }

    /// <summary>Slowly floats and turns the crystal above the obelisk.</summary>
    internal class ObeliskFloat : MonoBehaviour
    {
        private Vector3 _base;
        private float _phase;

        private void Start()
        {
            _base = transform.localPosition;
            _phase = Random.value * 10f;
        }

        private void Update()
        {
            float t = Time.time + _phase;
            transform.localPosition = _base + Vector3.up * (Mathf.Sin(t * 1.3f) * 0.025f);
            transform.localRotation = Quaternion.Euler(0, t * 25f, 0);
        }
    }
}
