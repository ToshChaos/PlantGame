using System.Collections.Generic;
using UnityEngine;

namespace PlantGame.World
{
    /// <summary>
    /// Procedural leaf blade: a pointed, lanceolate outline lying along local X (tips at +/-X), width along Z, with a raised midrib fold
    /// and an arch along its length. Two-sided (the back is a second, flipped copy) so any material works. Used for the parachute
    /// leaf pickup and for the open glide leaf.
    /// </summary>
    public static class LeafMesh
    {
        static readonly Dictionary<string, Mesh> Cache = new Dictionary<string, Mesh>();

        /// <param name="length">tip to tip, along X</param>
        /// <param name="width">widest point, along Z</param>
        /// <param name="arch">how far the middle rises over the tips (the tips droop)</param>
        /// <param name="fold">how far the edges lift over the midrib (0 = flat blade, positive = a shallow V)</param>
        /// <param name="quilt">height of the puffed blade between the side veins (0 = smooth; needs cols > 1)</param>
        /// <param name="ripple">height of the wavy margin (0 = straight edge)</param>
        /// <param name="cols">vertex columns per half of the blade (1 = edge and midrib only)</param>
        public static Mesh Build(float length, float width, float arch, float fold, int segments = 28, float quilt = 0f, float ripple = 0f, int cols = 1)
        {
            string key = $"{length:F2}/{width:F2}/{arch:F2}/{fold:F2}/{segments}/{quilt:F3}/{ripple:F3}/{cols}";
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            int rows = segments + 1, across = 2 * cols + 1;
            var v = new List<Vector3>(rows * across * 2); var uv = new List<Vector2>(rows * across * 2); var tris = new List<int>(segments * cols * 24);
            for (int side = 0; side < 2; side++)   // 0 = top face, 1 = back face (flipped winding)
            {
                int o = v.Count;
                for (int i = 0; i < rows; i++)
                {
                    float t = i / (float)segments;
                    float x = (t - 0.5f) * length;
                    float hw = width * 0.5f * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(Mathf.PI * Mathf.Pow(t, 0.82f))), 0.75f);   // widest a bit before the middle, pointed at both ends
                    hw *= 1f + 0.04f * Mathf.Sin(t * 70f) * Mathf.Sin(Mathf.PI * t);   // slightly serrated edge
                    float e = 2f * t - 1f;
                    float y = arch * (1f - e * e);
                    float body = Mathf.Sqrt(Mathf.Max(0f, Mathf.Sin(Mathf.PI * t)));   // relief fades out at the stem and the tip
                    for (int j = 0; j < across; j++)
                    {
                        float u = j / (float)(across - 1), z = (2f * u - 1f) * hw, d = Mathf.Abs(2f * u - 1f);
                        float h = y + fold * Mathf.Abs(z);
                        if (quilt > 0f) h += quilt * body * Mathf.Sin(Mathf.PI * Frac(VeinCoord(t, d))) * 4f * d * (1f - d);   // puffed between the side veins, sunk along them
                        if (ripple > 0f) h += ripple * body * d * d * Mathf.Sin(t * Mathf.PI * 2f * 5.5f + (z < 0f ? 1.7f : 0f));   // the margin waves, the two halves out of step
                        v.Add(new Vector3(x, h, z)); uv.Add(new Vector2(t, u));
                    }
                }
                for (int i = 0; i < segments; i++)
                    for (int j = 0; j < across - 1; j++)
                    {
                        int a = o + i * across + j, b = a + across;
                        Quad(tris, a, a + 1, b, b + 1, side == 1);
                    }
            }
            var m = new Mesh { name = "LeafBlade" };
            m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(tris, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            Cache[key] = m;
            return m;
        }

        // ------------------------------------------------------------------ look: side veins shared by the mesh relief and the vein texture
        const int Veins = 13;
        /// <summary>Side-vein coordinate: a vein is where its fractional part is 0. Veins leave the midrib and sweep forward toward the tip.</summary>
        static float VeinCoord(float t, float d) => (t - 0.16f * Mathf.Pow(d, 0.8f)) * Veins;
        static float Frac(float f) => f - Mathf.Floor(f);
        /// <summary>GLSL smoothstep (Mathf.SmoothStep interpolates between its first two arguments instead).</summary>
        static float Smooth(float e0, float e1, float x) { float k = Mathf.Clamp01((x - e0) / (e1 - e0)); return k * k * (3f - 2f * k); }

        static Material _plantLeaf, _plantLeaflet, _heldLeaf;

        /// <summary>The big leaves on the parachute leaf plant: yellow-orange, orange along the midrib and the base, veined (runtime copy of M_GlideLeaf).</summary>
        public static Material PlantLeafMaterial() => _plantLeaf != null ? _plantLeaf
            : _plantLeaf = Veined("M_GlideLeafPlant", Hex(0xF07A1E), Hex(0xF6C23A), Hex(0xFFE7A0), Hex(0xF29A2E) * 0.2f);

        /// <summary>The small leaflets low on the parachute leaf plant: plain amber.</summary>
        public static Material PlantLeafletMaterial()
        {
            if (_plantLeaflet != null) return _plantLeaflet;
            var src = Kit.Mat("M_GlideLeaf");
            if (src == null) return Kit.Mat("M_FoliageLight");
            _plantLeaflet = new Material(src) { name = "M_GlideLeaflet", hideFlags = HideFlags.DontSave };
            var c = Hex(0xF2A23A); _plantLeaflet.SetColor("_BaseColor", c); _plantLeaflet.SetColor("_Color", c);
            if (_plantLeaflet.HasProperty("_EmissionColor")) _plantLeaflet.SetColor("_EmissionColor", c * 0.12f);
            return _plantLeaflet;
        }

        /// <summary>The open glide leaf: the pickup's yellow with a golden midrib, paler side veins and mottling, so it does not read flat.</summary>
        public static Material HeldLeafMaterial() => _heldLeaf != null ? _heldLeaf
            : _heldLeaf = Veined("M_GlideLeafHeld", Hex(0xE7B83A), Hex(0xF4DA55), Hex(0xFFF3B8), Core.Palette.LeafYellow * 0.18f);

        static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);

        static Material Veined(string name, Color centre, Color edge, Color vein, Color emission)
        {
            var src = Kit.Mat("M_GlideLeaf");
            if (src == null) return Kit.Mat("M_FoliageLight");
            var m = new Material(src) { name = name, hideFlags = HideFlags.DontSave };   // session-shared, like the other runtime looks
            var tex = VeinTexture(centre, edge, vein);
            m.SetColor("_BaseColor", Color.white); m.SetColor("_Color", Color.white);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission);
            return m;
        }

        /// <summary>Leaf colour map in the blade's UVs (u along the length, v across, midrib at v = 0.5): centre-to-edge gradient, a raised pale midrib,
        /// side veins matching the mesh relief, a darker rim and soft mottling.</summary>
        static Texture2D VeinTexture(Color centre, Color edge, Color vein)
        {
            const int W = 512, H = 256;
            var px = new Color32[W * H];
            for (int yi = 0; yi < H; yi++)
                for (int xi = 0; xi < W; xi++)
                {
                    float t = (xi + 0.5f) / W, v = (yi + 0.5f) / H, d = Mathf.Abs(2f * v - 1f);
                    var c = Color.Lerp(centre, edge, Smooth(0f, 1f, Mathf.Clamp01(d * 1.3f + (t - 0.3f) * 0.35f)));   // deeper colour at the midrib and the stem end
                    float mott = Mathf.PerlinNoise(t * 22f, v * 9f) * 0.6f + Mathf.PerlinNoise(t * 60f + 7f, v * 25f + 3f) * 0.4f;
                    c *= 0.9f + 0.16f * mott;
                    // side veins: thin, fading toward the margin, thinning toward the tip
                    float f = Frac(VeinCoord(t, d)), dist = Mathf.Min(f, 1f - f) / Veins * 1f;   // distance in t units
                    float vw = Mathf.Lerp(0.0045f, 0.0018f, d) * (1.2f - 0.5f * t);
                    float side = (1f - Smooth(vw * 0.5f, vw, dist)) * (1f - Smooth(0.75f, 0.97f, d)) * Smooth(0.02f, 0.06f, d);
                    // a faint net of finer veins between them
                    float g = Frac(VeinCoord(t, d) * 3f), net = (1f - Smooth(0.02f, 0.06f, Mathf.Min(g, 1f - g))) * 0.25f * (1f - d);
                    // midrib: wide at the stem, a hairline at the tip, with a soft shadow beside it
                    float rw = Mathf.Lerp(0.035f, 0.006f, t);
                    float rib = 1f - Smooth(rw * 0.6f, rw, d);
                    float ribShadow = (1f - Smooth(rw, rw * 2.6f, d)) * (1f - rib) * 0.18f;
                    c = Color.Lerp(c, vein, Mathf.Max(side * 0.75f, net));
                    c *= 1f - ribShadow;
                    c = Color.Lerp(c, vein, rib * 0.9f);
                    c *= 1f - 0.22f * Smooth(0.86f, 1f, d);   // darker rim
                    c.a = 1f;
                    px[yi * W + xi] = c;
                }
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, true) { name = "T_GlideLeafVeins", hideFlags = HideFlags.DontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            tex.SetPixels32(px); tex.Apply(true, true);
            return tex;
        }

        /// <summary>
        /// The glide leaf as the player holds it: one big leaf blade lying sideways over the head, long axis from the left hand to the right hand, its stem and its tip
        /// both running down to the hands. `parent` is the player model; returns the root ("GlideLeaf").
        /// </summary>
        public static GameObject CreateHeld(Transform parent, Material stem)
        {
            var blade = HeldLeafMaterial();
            var root = new GameObject("GlideLeaf");
            root.transform.SetParent(parent, false);
            const float L = 3.2f, W = 2.5f, H = 2.4f;
            // the leaf lies sideways over the head, long axis from the left hand to the right hand: the stem end and the tip are each held in a hand
            var leftHand = new Vector3(-0.5f, 1.25f, 0.15f); var rightHand = new Vector3(0.5f, 1.25f, 0.15f);
            var leftEnd = new Vector3(-L * 0.5f + 0.1f, H - 0.05f, 0f); var rightEnd = new Vector3(L * 0.5f - 0.1f, H - 0.05f, 0f);
            var b = new GameObject("Blade"); b.transform.SetParent(root.transform, false);
            b.transform.localPosition = new Vector3(0f, H, 0f);
            b.transform.localRotation = Quaternion.Euler(-24f, 0f, 0f);   // the blade tip (+X) points to the player's right; the front edge lifts so the chase camera sees the top
            b.AddComponent<MeshFilter>().sharedMesh = Build(L, W, 0.35f, 0.1f, 64, 0.06f, 0.07f, 8);   // quilted between the side veins, wavy margin
            var mr = b.AddComponent<MeshRenderer>(); mr.sharedMaterial = blade; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            b.AddComponent<Core.FadeWhenBlocking>().alpha = 0.3f;   // the blade (not the stems held in the hands) turns see-through while it hangs between the chase camera and the way ahead
            Arm(root.transform, leftHand, leftEnd, new Vector3(-0.95f, 1.9f, 0.1f), 0.075f, stem);    // the leaf's stem, thicker
            Arm(root.transform, rightHand, rightEnd, new Vector3(0.95f, 1.9f, 0.1f), 0.05f, stem);    // a thinner vine from the tip
            return root;
        }

        /// <summary>A curved stem (quadratic Bezier) from `from` to `to` bending through `ctrl`, in 6 segments.</summary>
        static void Arm(Transform parent, Vector3 from, Vector3 to, Vector3 ctrl, float radius, Material m)
        {
            Vector3 prev = from;
            for (int i = 1; i <= 6; i++)
            {
                float t = i / 6f; var q = (1 - t) * (1 - t) * from + 2 * (1 - t) * t * ctrl + t * t * to;
                Segment(parent, prev, q, radius * (1f - 0.25f * t), m); prev = q;
            }
        }

        static void Segment(Transform parent, Vector3 a, Vector3 b, float radius, Material m)
        {
            var c = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.Destroy(c.GetComponent<Collider>());
            c.transform.SetParent(parent, false);
            c.transform.localPosition = (a + b) * 0.5f; c.transform.localScale = new Vector3(radius * 2f, (b - a).magnitude * 0.5f, radius * 2f);
            c.transform.localRotation = Quaternion.FromToRotation(Vector3.up, b - a);
            var r = c.GetComponent<MeshRenderer>(); r.sharedMaterial = m; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        static void Quad(List<int> t, int a0, int a1, int b0, int b1, bool flip)
        {
            if (!flip) { t.Add(a0); t.Add(b0); t.Add(a1); t.Add(a1); t.Add(b0); t.Add(b1); }
            else { t.Add(a0); t.Add(a1); t.Add(b0); t.Add(a1); t.Add(b1); t.Add(b0); }
        }
    }
}
