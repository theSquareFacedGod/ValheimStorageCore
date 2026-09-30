using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace StorageCore
{
    /// <summary>
    /// Makes a clean, tileable copy of what Valheim's own stone pillar looks like.
    /// Valheim's stone texture is an atlas (each piece only uses a few small UV islands), so it cannot simply be
    /// wrapped around the obelisk. Instead the front of the vanilla stone pillar (1 m x 2 m) is "photographed"
    /// through its own UVs, pixel by pixel on the CPU, into a new colour texture and a matching normal map.
    /// The result is exactly Valheim's stone, laid out so 1 texture = 1 m wide and 2 m tall.
    /// </summary>
    internal static class StoneBake
    {
        public class Result
        {
            public Texture2D Albedo, Normal;
            public Vector2 Scale;   // mainTextureScale for UVs given in meters
            public float Glossiness;
            public Color Tint;
            public string Source;
        }

        private static Result _cached;
        private static bool _tried;
        private const int PxPerMeter = 128;

        public static Result Get(List<GameObject> prefabs)
        {
            if (_tried) return _cached;
            _tried = true;
            foreach (var name in new[] { "stone_pillar", "stone_wall_1x1", "stone_wall_2x1" })
            {
                try
                {
                    var r = Bake(prefabs, name);
                    if (r != null) { _cached = r; break; }
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning($"Stone bake from {name} failed: {e.Message}");
                }
            }
            if (_cached == null) Plugin.Log.LogWarning("Could not copy Valheim's stone texture, using the built-in one");
            return _cached;
        }

        private struct Tri
        {
            public Vector2 P0, P1, P2;       // position on the face (meters)
            public Vector2 U0, U1, U2;       // albedo uv
            public Vector2 N0, N1, N2;       // normal-map uv
            public float Depth;
            public Vector2 Min, Max;
            public Vector2 T, B;             // texture tangent / bitangent directions on the face
        }

        private static Result Bake(List<GameObject> prefabs, string prefabName)
        {
            GameObject go = null;
            foreach (var p in prefabs) if (p != null && p.name == prefabName) { go = p; break; }
            if (go == null) return null;

            // The full-detail "new" stone renderer (not snow, worn or broken, not the low-poly version).
            MeshRenderer best = null;
            Mesh bestMesh = null;
            foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true))
            {
                var m = r.sharedMaterial;
                var mf = r.GetComponent<MeshFilter>();
                if (m == null || mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
                if (m.shader == null || m.shader.name != "Custom/Piece") continue;
                string mn = m.name.ToLowerInvariant();
                if (mn.Contains("worn") || mn.Contains("broken")) continue;
                if (bestMesh == null || mf.sharedMesh.vertexCount > bestMesh.vertexCount) { best = r; bestMesh = mf.sharedMesh; }
            }
            if (best == null) return null;
            var mat = best.sharedMaterial;
            var albedoTex = mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : null;
            if (albedoTex == null) return null;
            var bumpTex = mat.HasProperty("_BumpMap") ? mat.GetTexture("_BumpMap") : null;
            Vector2 aS = mat.GetTextureScale("_MainTex"), aO = mat.GetTextureOffset("_MainTex");
            Vector2 nS = bumpTex != null ? mat.GetTextureScale("_BumpMap") : Vector2.one;
            Vector2 nO = bumpTex != null ? mat.GetTextureOffset("_BumpMap") : Vector2.zero;

            var alb = ReadTexture(albedoTex, false, out int aw, out int ah);
            Color32[] nrm = null;
            int nw = 0, nh = 0;
            if (bumpTex != null) nrm = ReadTexture(bumpTex, true, out nw, out nh);

            // Mesh in prefab space.
            var toRoot = go.transform.worldToLocalMatrix * best.transform.localToWorldMatrix;
            var verts = bestMesh.vertices;
            var norms = bestMesh.normals;
            var uvs = bestMesh.uv;
            var tris = bestMesh.triangles;
            if (uvs.Length != verts.Length || norms.Length != verts.Length) return null;
            var pos = new Vector3[verts.Length];
            var nor = new Vector3[verts.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                pos[i] = toRoot.MultiplyPoint3x4(verts[i]);
                nor[i] = toRoot.MultiplyVector(norms[i]).normalized;
            }

            // Pick the side that faces most clearly in one horizontal direction.
            Vector3[] dirs = { Vector3.forward, Vector3.back, Vector3.right, Vector3.left };
            Vector3 dir = Vector3.forward;
            float bestArea = -1;
            foreach (var d in dirs)
            {
                float area = 0;
                for (int t = 0; t < tris.Length; t += 3)
                {
                    var n = (nor[tris[t]] + nor[tris[t + 1]] + nor[tris[t + 2]]).normalized;
                    if (Vector3.Dot(n, d) > 0.7f)
                        area += Vector3.Cross(pos[tris[t + 1]] - pos[tris[t]], pos[tris[t + 2]] - pos[tris[t]]).magnitude;
                }
                if (area > bestArea) { bestArea = area; dir = d; }
            }
            var right = Vector3.Cross(dir, Vector3.up); // to the right when looking at this side

            var list = new List<Tri>();
            Vector2 bmin = new Vector2(float.MaxValue, float.MaxValue), bmax = new Vector2(float.MinValue, float.MinValue);
            for (int t = 0; t < tris.Length; t += 3)
            {
                int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                var n = (nor[i0] + nor[i1] + nor[i2]).normalized;
                if (Vector3.Dot(n, dir) < 0.25f) continue;
                var tr = new Tri
                {
                    P0 = new Vector2(Vector3.Dot(pos[i0], right), pos[i0].y),
                    P1 = new Vector2(Vector3.Dot(pos[i1], right), pos[i1].y),
                    P2 = new Vector2(Vector3.Dot(pos[i2], right), pos[i2].y),
                    U0 = Vector2.Scale(uvs[i0], aS) + aO, U1 = Vector2.Scale(uvs[i1], aS) + aO, U2 = Vector2.Scale(uvs[i2], aS) + aO,
                    N0 = Vector2.Scale(uvs[i0], nS) + nO, N1 = Vector2.Scale(uvs[i1], nS) + nO, N2 = Vector2.Scale(uvs[i2], nS) + nO,
                    Depth = (Vector3.Dot(pos[i0], dir) + Vector3.Dot(pos[i1], dir) + Vector3.Dot(pos[i2], dir)) / 3f
                };
                tr.Min = Vector2.Min(tr.P0, Vector2.Min(tr.P1, tr.P2));
                tr.Max = Vector2.Max(tr.P0, Vector2.Max(tr.P1, tr.P2));
                // Direction of +u and +v on the face, so the normal map can be turned to match.
                Vector2 e1 = tr.P1 - tr.P0, e2 = tr.P2 - tr.P0;
                Vector2 d1 = uvs[i1] - uvs[i0], d2 = uvs[i2] - uvs[i0];
                float det = d1.x * d2.y - d2.x * d1.y;
                if (Mathf.Abs(det) < 1e-9f) continue;
                // position = J * uv  ->  columns of J are the face directions of +u and +v
                var T = (e1 * d2.y - e2 * d1.y) / det;
                var B = (e2 * d1.x - e1 * d2.x) / det;
                tr.T = T.sqrMagnitude > 0 ? T.normalized : Vector2.right;
                tr.B = B.sqrMagnitude > 0 ? B.normalized : Vector2.up;
                list.Add(tr);
                bmin = Vector2.Min(bmin, tr.Min);
                bmax = Vector2.Max(bmax, tr.Max);
            }
            if (list.Count == 0) return null;

            var ext = bmax - bmin;
            float wM = Mathf.Min(1f, ext.x);
            float hM = Mathf.Clamp(Mathf.Floor(ext.y + 0.05f), 1f, 2f);
            if (hM > ext.y) hM = ext.y;
            var center = (bmin + bmax) / 2f;
            var origin = center - new Vector2(wM, hM) / 2f;
            int W = Mathf.Max(16, Mathf.RoundToInt(wM * PxPerMeter)), H = Mathf.Max(16, Mathf.RoundToInt(hM * PxPerMeter));

            var outA = new Color32[W * H];
            var outN = new Color32[W * H];
            int covered = 0;
            long sumR = 0, sumG = 0, sumB = 0;
            var hit = new bool[W * H];
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    var p = origin + new Vector2((x + 0.5f) / W * wM, (y + 0.5f) / H * hM);
                    int found = -1;
                    float bestDepth = float.MinValue, fb0 = 0, fb1 = 0, fb2 = 0;
                    for (int k = 0; k < list.Count; k++)
                    {
                        var tr = list[k];
                        if (p.x < tr.Min.x - 1e-4f || p.x > tr.Max.x + 1e-4f || p.y < tr.Min.y - 1e-4f || p.y > tr.Max.y + 1e-4f) continue;
                        if (!Bary(p, tr.P0, tr.P1, tr.P2, out float b0, out float b1, out float b2)) continue;
                        if (tr.Depth <= bestDepth) continue;
                        bestDepth = tr.Depth; found = k; fb0 = b0; fb1 = b1; fb2 = b2;
                    }
                    int o = y * W + x;
                    if (found < 0) continue;
                    var t = list[found];
                    var uv = t.U0 * fb0 + t.U1 * fb1 + t.U2 * fb2;
                    var c = Sample(alb, aw, ah, uv);
                    c.a = 255;
                    outA[o] = c;
                    sumR += c.r; sumG += c.g; sumB += c.b;
                    if (nrm != null)
                    {
                        var nc = Sample(nrm, nw, nh, t.N0 * fb0 + t.N1 * fb1 + t.N2 * fb2);
                        // Unity normal maps: x in red (times alpha) or in alpha (DXT5nm), y in green.
                        float nx = (nc.r / 255f) * (nc.a / 255f) * 2f - 1f;
                        float ny = nc.g / 255f * 2f - 1f;
                        var face = t.T * nx + t.B * ny;
                        float nz = Mathf.Sqrt(Mathf.Max(0f, 1f - face.sqrMagnitude));
                        outN[o] = EncodeNormal(face.x, face.y, nz);
                    }
                    else outN[o] = EncodeNormal(0, 0, 1);
                    hit[o] = true;
                    covered++;
                }
            }
            if (covered < W * H * 0.7f)
            {
                Plugin.Log.LogWarning($"Stone bake from {prefabName}: only {covered * 100 / (W * H)}% covered, skipped");
                return null;
            }
            var avg = new Color32((byte)(sumR / covered), (byte)(sumG / covered), (byte)(sumB / covered), 255);
            for (int i = 0; i < outA.Length; i++)
                if (!hit[i]) { outA[i] = avg; outN[i] = EncodeNormal(0, 0, 1); }

            var albedo = new Texture2D(W, H, TextureFormat.RGBA32, true, false) { name = "StorageObelisk_Stone", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            albedo.SetPixels32(outA);
            albedo.Apply(true, false);
            var normal = new Texture2D(W, H, TextureFormat.RGBA32, true, true) { name = "StorageObelisk_Stone_n", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            normal.SetPixels32(outN);
            normal.Apply(true, false);

            float gloss = mat.HasProperty("_Glossiness") ? mat.GetFloat("_Glossiness") : 0.15f;
            var tint = mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white;
            Plugin.Log.LogInfo($"Copied Valheim stone from {prefabName} ({best.name}, '{mat.name}'): {W}x{H} px for {wM:0.##} x {hM:0.##} m, side {dir}, {covered * 100 / (W * H)}% covered, normal map {(nrm != null ? "yes" : "no")}");
            return new Result { Albedo = albedo, Normal = normal, Scale = new Vector2(1f / wM, 1f / hM), Glossiness = gloss, Tint = tint, Source = prefabName };
        }

        private static bool Bary(Vector2 p, Vector2 a, Vector2 b, Vector2 c, out float u, out float v, out float w)
        {
            Vector2 v0 = b - a, v1 = c - a, v2 = p - a;
            float d00 = Vector2.Dot(v0, v0), d01 = Vector2.Dot(v0, v1), d11 = Vector2.Dot(v1, v1);
            float d20 = Vector2.Dot(v2, v0), d21 = Vector2.Dot(v2, v1);
            float den = d00 * d11 - d01 * d01;
            u = v = w = 0;
            if (Mathf.Abs(den) < 1e-12f) return false;
            v = (d11 * d20 - d01 * d21) / den;
            w = (d00 * d21 - d01 * d20) / den;
            u = 1f - v - w;
            const float eps = -1e-4f;
            return u >= eps && v >= eps && w >= eps;
        }

        private static Color32 Sample(Color32[] px, int w, int h, Vector2 uv)
        {
            float u = uv.x - Mathf.Floor(uv.x), v = uv.y - Mathf.Floor(uv.y);
            int x = Mathf.Clamp((int)(u * w), 0, w - 1), y = Mathf.Clamp((int)(v * h), 0, h - 1);
            return px[y * w + x];
        }

        private static Color32 EncodeNormal(float x, float y, float z)
        {
            byte B(float f) => (byte)Mathf.Clamp(Mathf.RoundToInt((f * 0.5f + 0.5f) * 255f), 0, 255);
            return new Color32(B(x), B(y), B(z), 255);
        }

        /// <summary>GPU copy of any (also compressed, non-readable) texture into CPU pixels.</summary>
        private static Color32[] ReadTexture(Texture src, bool linear, out int w, out int h)
        {
            w = src.width;
            h = src.height;
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32,
                linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            try
            {
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, linear);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                tex.Apply(false);
                var px = tex.GetPixels32();
                Object.Destroy(tex);
                return px;
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

    }
}
