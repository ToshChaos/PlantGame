using System.Collections.Generic;
using UnityEngine;
using PlantGame.Core;

namespace PlantGame.World
{
    /// <summary>
    /// Seed sources (WorldGenerator.SeedSource): one patch per seed, each in two looks picked by SecondLook from the source's position.
    /// Built to sit next to the imported Quaternius trees: tapered bark-textured tubes (their bark material), leaf blades instead of
    /// squashed spheres, a soft moss mound with grass tufts instead of a flat disc. The still parts of a patch are merged into one mesh
    /// per material (PatchMesh); fruit (Fruit*, Bean, Puffball*, Pumpkin*) stay separate objects so PatchLife can move them.
    /// `rnd` is the source's own stream (index-seeded), so adding draws here changes nothing else in the level.
    /// </summary>
    public static partial class Scenery
    {
        // ------------------------------------------------------------------ builder and shared pieces
        /// <summary>Collects the still pieces of one patch per material and emits one combined mesh per material, positioned at `origin`.</summary>
        sealed class PatchMesh
        {
            readonly Transform _parent; readonly Vector3 _origin; readonly string _name;
            readonly Dictionary<Material, List<CombineInstance>> _parts = new Dictionary<Material, List<CombineInstance>>();
            readonly List<Material> _order = new List<Material>();
            public PatchMesh(Transform parent, Vector3 origin, string name) { _parent = parent; _origin = origin; _name = name; _base = origin; Physics.SyncTransforms(); }

            public void Add(Mesh m, Material mat, Vector3 pos, Quaternion rot, Vector3 scale)
            {
                if (m == null || mat == null) return;
                if (!_parts.TryGetValue(mat, out var l)) { l = new List<CombineInstance>(); _parts[mat] = l; _order.Add(mat); }
                l.Add(new CombineInstance { mesh = m, transform = Matrix4x4.TRS(pos - _origin, rot, scale) });
            }
            public void Add(Mesh m, Material mat, Vector3 pos, Quaternion rot) => Add(m, mat, pos, rot, Vector3.one);
            public void Add(Mesh m, Material mat) => Add(m, mat, Vector3.zero, Quaternion.identity, Vector3.one);   // a mesh built in world space

            public void Emit()
            {
                int i = 0;
                foreach (var mat in _order)
                {
                    var list = _parts[mat]; int verts = 0; foreach (var c in list) verts += c.mesh.vertexCount;
                    var mesh = new Mesh { name = _name + "_" + mat.name, indexFormat = verts > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
                    mesh.CombineMeshes(list.ToArray(), true, true); mesh.RecalculateBounds();
                    var g = new GameObject(_name + (i++)); g.transform.SetParent(_parent, true); g.transform.position = _origin;
                    g.AddComponent<MeshFilter>().sharedMesh = mesh; g.AddComponent<MeshRenderer>().sharedMaterial = mat;
                }
            }
        }

        static Vector3 _base;   // the patch being built: its origin lies on the ground (set by PatchMesh)

        /// <summary>Island ground height under `p` (the IslandTerrain collider; `p.y` when there is none, as in the test gallery).</summary>
        static float GroundY(Vector3 p)
        {
            float best = float.MaxValue, y = p.y;
            foreach (var h in Physics.RaycastAll(p + Vector3.up * 1.5f, Vector3.down, 3.5f, Layers.SolidMask, QueryTriggerInteraction.Ignore))
                if (h.distance < best && h.collider.GetComponentInParent<IslandTerrain>() != null) { best = h.distance; y = h.point.y; }
            return y;
        }

        /// <summary>`p` moved up or down with the ground: its height over the patch origin becomes its height over the ground under it (islands tilt up to 15 degrees).</summary>
        static Vector3 Snap(Vector3 p) => new Vector3(p.x, GroundY(new Vector3(p.x, _base.y, p.z)) + (p.y - _base.y), p.z);

        /// <summary>Lays a mound over the ground: each vertex follows the terrain under it (`rot` turns about Y only).</summary>
        static Mesh Drape(Mesh m, Vector3 at, Quaternion rot)
        {
            var v = m.vertices;
            for (int i = 0; i < v.Length; i++) { var w = at + rot * v[i]; v[i].y += GroundY(new Vector3(w.x, _base.y, w.z)) - _base.y; }
            m.vertices = v; m.RecalculateNormals(); m.RecalculateBounds(); return m;
        }

        static int Sides(int high) => QualityTier.Lite ? Mathf.Max(4, high * 2 / 3) : high;

        /// <summary>A tube along `pts` (world) with bark UVs (u around, v along at `vPerMetre`), parallel-transported rings so it never pinches.
        /// `radius` is a function of 0..1 along the line. The ends are open: bury the foot, taper the tip or cap it with an end disc.</summary>
        static Mesh BarkTube(IList<Vector3> pts, System.Func<float, float> radius, int sides, float vPerMetre = 0.8f)
        {
            int n = pts.Count; var v = new List<Vector3>(n * (sides + 1)); var uv = new List<Vector2>(v.Capacity); var t = new List<int>();
            var tan0 = (pts[1] - pts[0]).normalized;
            var side = Vector3.Cross(tan0, Mathf.Abs(tan0.y) > 0.9f ? Vector3.right : Vector3.up).normalized; var prevTan = tan0;
            float along = 0f;
            for (int i = 0; i < n; i++)
            {
                var tan = (pts[Mathf.Min(n - 1, i + 1)] - pts[Mathf.Max(0, i - 1)]).normalized;
                if (i > 0) { side = Quaternion.FromToRotation(prevTan, tan) * side; side = (side - tan * Vector3.Dot(side, tan)).normalized; along += (pts[i] - pts[i - 1]).magnitude; }
                prevTan = tan;
                var up = Vector3.Cross(tan, side); float r = radius(i / (float)(n - 1));
                for (int k = 0; k <= sides; k++)
                {
                    float a = k * Mathf.PI * 2f / sides;
                    v.Add(pts[i] + (side * Mathf.Cos(a) + up * Mathf.Sin(a)) * r); uv.Add(new Vector2(k / (float)sides, along * vPerMetre));
                }
            }
            for (int i = 0; i < n - 1; i++)
                for (int k = 0; k < sides; k++)
                {
                    int a = i * (sides + 1) + k, b = a + 1, c = a + sides + 1, d = c + 1;
                    t.Add(a); t.Add(c); t.Add(b); t.Add(b); t.Add(c); t.Add(d);
                }
            var m = new Mesh { name = "BarkTube" };
            m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            // faces outward whichever way the frame turned
            var nn = Vector3.Cross(v[t[1]] - v[t[0]], v[t[2]] - v[t[0]]); var mid = (v[t[0]] + v[t[1]] + v[t[2]]) / 3f - pts[0];
            if (Vector3.Dot(nn, mid) < 0f) { var tr = m.triangles; for (int i = 0; i < tr.Length; i += 3) { int tmp = tr[i + 1]; tr[i + 1] = tr[i + 2]; tr[i + 2] = tmp; } m.triangles = tr; }
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        /// <summary>A soft, irregular cushion `radius` m across its middle and `height` m high whose rim sinks below the ground (no hard edge), planar UVs.</summary>
        static Mesh Mound(float radius, float height, int seed, int segs = 24)
        {
            var rnd = new System.Random(seed); float p1 = (float)rnd.NextDouble() * 6.3f, p2 = (float)rnd.NextDouble() * 6.3f;
            float[] rt = { 0.3f, 0.6f, 0.85f, 1.0f, 1.15f }, ht = { 0.95f, 0.75f, 0.42f, 0.15f, -0.45f };
            var v = new List<Vector3> { new Vector3(0f, height, 0f) }; var uv = new List<Vector2> { new Vector2(0.5f, 0.5f) }; var t = new List<int>();
            for (int r = 0; r < rt.Length; r++)
                for (int s = 0; s < segs; s++)
                {
                    float a = s * Mathf.PI * 2f / segs, o = 1f + 0.16f * Mathf.Sin(3f * a + p1) + 0.08f * Mathf.Sin(5f * a + p2);
                    var p = new Vector3(Mathf.Cos(a) * radius * rt[r] * o, height * ht[r] + (r == rt.Length - 1 ? 0f : 0.012f * Mathf.Sin(7f * a + p2 + r)), Mathf.Sin(a) * radius * rt[r] * o);
                    v.Add(p); uv.Add(new Vector2(p.x * 0.6f, p.z * 0.6f));
                }
            for (int s = 0; s < segs; s++) { int s2 = (s + 1) % segs; t.Add(0); t.Add(1 + s2); t.Add(1 + s); }
            for (int r = 0; r < rt.Length - 1; r++)
                for (int s = 0; s < segs; s++)
                {
                    int s2 = (s + 1) % segs, a = 1 + r * segs + s, b = 1 + r * segs + s2, c = a + segs, d = b + segs;
                    t.Add(a); t.Add(b); t.Add(c); t.Add(b); t.Add(d); t.Add(c);
                }
            var m = new Mesh { name = "Mound" }; m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(t, 0); m.RecalculateNormals();
            if (m.normals[0].y < 0f) { var tr = m.triangles; for (int i = 0; i < tr.Length; i += 3) { int tmp = tr[i + 1]; tr[i + 1] = tr[i + 2]; tr[i + 2] = tmp; } m.triangles = tr; m.RecalculateNormals(); }
            m.RecalculateBounds();
            return m;
        }

        static Material MossMat(bool light)
        {
            if (Theme == LevelTheme.Snow) return PatchBase(Mat("M_Foliage"));
            string hex = Theme == LevelTheme.Autumn ? (light ? "5E6E2C" : "4A6229") : (light ? "3E7A3A" : "2F6431");   // a shade under the island moss patches (Overgrowth): flat colour reads lighter than the textured ground
            return Overgrowth.ColourMat(Overgrowth.H(hex));
        }

        /// <summary>Leaf colours that follow the theme (two-sided flat colour, like the litter and moss).</summary>
        static Material LeafGreen(int shade)
        {
            string[] g = Theme == LevelTheme.Autumn ? new[] { "C9822E", "E0A23A", "9C6A2A" } : new[] { "4E9A3E", "6DB34F", "3B7F3A" };
            return Overgrowth.ColourMat(Overgrowth.H(g[shade % 3]));
        }

        static Material _woodEnd, _woodRing;
        static Material Bark() => Kit.Mat("Q_Bark_NormalTree") ?? Kit.Mat("M_Bark");

        /// <summary>The moss cushion under a patch plus a few grass tufts round its rim (tying it into the island ground).</summary>
        static void PatchGround(PatchMesh pm, Transform parent, Vector3 pos, float radius, System.Random rnd, int tufts = 4, Material mat = null)
        {
            var rot = Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f);
            pm.Add(Drape(Mound(radius, 0.08f + radius * 0.03f, rnd.Next()), pos, rot), mat ?? Ground.Top(GroundKind.Grass) ?? MossMat(false), pos + Vector3.down * 0.02f, rot);   // a soft hump of island grass
            if (QualityTier.Lite || Theme == LevelTheme.Snow || !Kit.Has("grass")) return;
            for (int i = 0; i < tufts; i++)
            {
                float a = i * 6.283f / tufts + (float)rnd.NextDouble() * 0.8f, d = radius * (1.0f + 0.25f * (float)rnd.NextDouble());
                Model(parent, i % 2 == 0 ? "grass" : FirstAvailable(rnd, "grass_large", "grass"), Snap(pos + new Vector3(Mathf.Cos(a) * d, 0f, Mathf.Sin(a) * d)), (float)rnd.NextDouble() * 360f, 0.3f + (float)rnd.NextDouble() * 0.25f, false);
            }
        }

        /// <summary>A blade (LeafMesh, along X) with its stem end at `at`, pointing along `dir`, face up.</summary>
        static void Blade(PatchMesh pm, Mesh leaf, Material mat, Vector3 at, Vector3 dir, float length, float roll = 0f)
        {
            dir.Normalize();
            var rot = Quaternion.FromToRotation(Vector3.right, dir); rot = Quaternion.AngleAxis(roll, dir) * rot;
            pm.Add(leaf, mat, at + dir * (length * 0.5f), rot);
        }

        /// <summary>A bean leaf: three leaflets at the end of a short stalk, the middle one ahead, two to the sides.</summary>
        static void Trifoliate(PatchMesh pm, Vector3 at, Vector3 dir, float size, Material stalk, Material leaf, int sides)
        {
            dir.Normalize(); var tip = at + dir * size * 0.35f;
            pm.Add(BarkTube(new[] { at, (at + tip) * 0.5f + Vector3.up * 0.02f, tip }, q => 0.012f * size, sides), stalk);
            var lf = LeafMesh.Build(0.42f * size, 0.3f * size, 0.04f * size, 0.04f * size, 10);
            var flat = new Vector3(dir.x, 0f, dir.z); if (flat.sqrMagnitude < 0.01f) flat = Vector3.right; flat.Normalize();
            var right = Vector3.Cross(Vector3.up, flat);
            Blade(pm, lf, leaf, tip, dir - Vector3.up * 0.25f, 0.42f * size);
            Blade(pm, lf, leaf, tip, (flat * 0.3f + right * 0.95f - Vector3.up * 0.35f), 0.42f * size, 10f);
            Blade(pm, lf, leaf, tip, (flat * 0.3f - right * 0.95f - Vector3.up * 0.35f), 0.42f * size, -10f);
        }

        /// <summary>A coiled tendril starting at `at`, heading along `dir`.</summary>
        static void Tendril(PatchMesh pm, Vector3 at, Vector3 dir, float len, Material mat, int sides)
        {
            dir.Normalize(); var side = Vector3.Cross(dir, Vector3.up); if (side.sqrMagnitude < 0.01f) side = Vector3.right; side.Normalize(); var up = Vector3.Cross(side, dir);
            var pts = new List<Vector3>();
            for (int k = 0; k <= 16; k++) { float q = k / 16f, r = 0.07f * len * q, ang = q * 11f; pts.Add(at + dir * (len * 0.6f * Mathf.Sqrt(q)) + (side * Mathf.Cos(ang) + up * Mathf.Sin(ang)) * r); }
            pm.Add(BarkTube(pts, q => 0.008f * (1f - 0.6f * q), Mathf.Min(sides, 5)), mat);
        }

        /// <summary>End grain of a cut log or stump: three nested lenses in two wood tones (rings), facing `normal`, at `centre`.</summary>
        static void EndGrain(PatchMesh pm, Vector3 centre, Vector3 normal, float r)
        {
            if (_woodEnd == null) { _woodEnd = RuntimeMats.NewLit("M_WoodEnd", Overgrowth.H("C9A574")); _woodRing = RuntimeMats.NewLit("M_WoodRing", Overgrowth.H("9C7448")); }
            var rot = Quaternion.FromToRotation(Vector3.up, normal.normalized); var lens = ShapeMeshes.Ellipsoid(1f, 1f, 18, 4);
            pm.Add(lens, _woodRing, centre, rot, new Vector3(r, 0.02f, r));
            pm.Add(lens, _woodEnd, centre + normal.normalized * 0.004f, rot, new Vector3(r * 0.88f, 0.02f, r * 0.88f));
            pm.Add(lens, _woodRing, centre + normal.normalized * 0.008f, rot, new Vector3(r * 0.55f, 0.02f, r * 0.55f));
            pm.Add(lens, _woodEnd, centre + normal.normalized * 0.012f, rot, new Vector3(r * 0.45f, 0.02f, r * 0.45f));
            pm.Add(lens, _woodRing, centre + normal.normalized * 0.016f, rot, new Vector3(r * 0.12f, 0.02f, r * 0.12f));
        }

        static Material _bracketTop, _bracketRim;
        /// <summary>A shelf fungus on a trunk: a flat, half-buried lens in cream with an orange underside rim. `outward` is the trunk's surface normal there.</summary>
        static void Bracket(PatchMesh pm, Vector3 at, Vector3 outward, float r)
        {
            if (_bracketTop == null) { _bracketTop = RuntimeMats.NewLit("M_BracketTop", Overgrowth.H("E9D9B4")); _bracketRim = RuntimeMats.NewLit("M_BracketRim", Overgrowth.H("D9893A")); }
            var flat = new Vector3(outward.x, 0f, outward.z).normalized; var rot = Quaternion.LookRotation(flat, Vector3.up);
            var lens = ShapeMeshes.Ellipsoid(1f, 1f, 16, 6);
            pm.Add(lens, _bracketRim, at - Vector3.up * 0.02f * r / 0.25f, rot, new Vector3(r * 1.12f, r * 0.2f, r * 0.95f));
            pm.Add(lens, _bracketTop, at, rot, new Vector3(r, r * 0.3f, r * 0.85f));
        }

        static Mesh _capMesh, _gillMesh, _stemMesh;
        /// <summary>A toadstool `s` m tall: flared white stem, domed cap with an inrolled margin (the mushroom-cap material), cream gills, white warts.</summary>
        static void Toadstool(PatchMesh pm, Vector3 at, float s, float lean, float yaw)
        {
            if (_capMesh == null)
            {
                _capMesh = ShapeMeshes.Lathe(new List<Vector2> { new Vector2(0.62f, 0.02f), new Vector2(0.95f, 0.07f), new Vector2(1f, 0.16f), new Vector2(0.9f, 0.38f), new Vector2(0.65f, 0.56f), new Vector2(0.32f, 0.66f), new Vector2(0.001f, 0.69f) }, 20, false, null, "ToadCap");
                _gillMesh = ShapeMeshes.Lathe(new List<Vector2> { new Vector2(0.12f, 0.1f), new Vector2(0.5f, 0.06f), new Vector2(0.93f, 0.08f), new Vector2(0.62f, 0.05f) }, 20, false, null, "ToadGills");
                _stemMesh = ShapeMeshes.Lathe(new List<Vector2> { new Vector2(0.001f, 0f), new Vector2(0.2f, 0f), new Vector2(0.17f, 0.12f), new Vector2(0.12f, 0.5f), new Vector2(0.11f, 0.95f), new Vector2(0.14f, 1.02f), new Vector2(0.001f, 1.02f) }, 12, false, null, "ToadStem");
            }
            var capMat = Kit.Mat("M_MushroomCap") ?? _pink; var white = _white; at = Snap(at);
            var rot = Quaternion.Euler(0f, yaw, lean);
            float stemH = s * 0.62f, capR = s * 0.42f;
            pm.Add(_stemMesh, white, at, rot, new Vector3(s * 0.5f, stemH, s * 0.5f));
            var top = at + rot * Vector3.up * stemH;
            pm.Add(_gillMesh, white, top - rot * Vector3.up * capR * 0.06f, rot, Vector3.one * capR);
            pm.Add(_capMesh, capMat, top - rot * Vector3.up * capR * 0.1f, rot, new Vector3(capR, capR * 0.85f, capR));
            var wart = ShapeMeshes.Ellipsoid(1f, 1f, 8, 4);
            for (int k = 0; k < 6; k++)
            {
                float ka = k * 1.13f + yaw * 0.1f, kr = k == 5 ? 0f : 0.5f + 0.15f * (k % 2);
                float h = k == 5 ? 0.69f : kr < 0.6f ? 0.6f : 0.5f;
                var p = new Vector3(Mathf.Cos(ka) * kr, h * 0.85f - 0.1f, Mathf.Sin(ka) * kr) * capR;
                pm.Add(wart, white, top + rot * p, rot * Quaternion.FromToRotation(Vector3.up, new Vector3(p.x, capR * 0.6f, p.z)), new Vector3(0.09f, 0.03f, 0.09f) * capR);
            }
        }

        static Mesh SoftRock(int seed) => DebrisMeshes.Rock(seed, QualityTier.Lite ? 1 : 2);
        /// <summary>A rock `size` m across, half sunk, turned at random.</summary>
        static void Stone(PatchMesh pm, Vector3 at, float size, float height, System.Random rnd, Material mat = null)
        {
            pm.Add(SoftRock(rnd.Next(8)), mat ?? OrganicProps.RockMat(), Snap(at) + Vector3.up * (height * 0.15f), Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f), new Vector3(size, height, size * (0.8f + 0.3f * (float)rnd.NextDouble())) * 0.62f);
        }

        /// <summary>Ground disc under a seed source: snow-white on snowy levels, otherwise the given foliage material.</summary>
        static Material PatchBase(Material foliage) => Theme == LevelTheme.Snow ? Ground.Top(GroundKind.Grass) : foliage;

        /// <summary>A copy of the seed's shape (its pickup mesh and material) used as fruit on the seed sources.</summary>
        static GameObject Fruit(Transform parent, string name, Vector3 pos, float scale, Mesh mesh, Material mat, Quaternion rot)
        {
            var g = new GameObject(name); g.transform.SetParent(parent, true);
            g.transform.position = pos; g.transform.rotation = rot; g.transform.localScale = Vector3.one * scale;
            g.AddComponent<MeshFilter>().sharedMesh = mesh; g.AddComponent<MeshRenderer>().sharedMaterial = mat;
            return g;
        }

        /// <summary>Test galleries only (PlantGame > Test > Seed Patch Gallery): 0 or 1 forces that look on every seed source, -1 (default) hashes it.</summary>
        public static int ForceLook = -1;

        /// <summary>Which of the two looks a seed source at `pos` gets (hashed from its position, so a seed code always gives the same one; `rnd` is untouched).</summary>
        static bool SecondLook(Vector3 pos, int salt) => ForceLook >= 0 ? ForceLook == 1 : Hash01(Mathf.RoundToInt(pos.x * 10f) * 73856093 ^ Mathf.RoundToInt(pos.z * 10f) * 19349663, salt) >= 0.5f;

        // ------------------------------------------------------------------ heat seed: pumpkins
        /// <summary>Heat-seed source, two looks: a pumpkin patch (creeping vines with big lobed leaves, curly tendrils and small yellow flowers, and ribbed
        /// orange pumpkins with glowing carved faces in the middle), or one giant lantern pumpkin beside the seeds (GiantPumpkin).</summary>
        public static void PumpkinPatch(Transform parent, Vector3 pos, Material fruit, System.Random rnd)
        {
            EnsureMaterials();
            if (SecondLook(pos, 5101)) { GiantPumpkin(parent, pos, fruit, rnd); return; }
            var foliage = Kit.Mat("M_Foliage"); var light = Kit.Mat("M_FoliageLight");   // the Heat Seed patch stays green on every theme: it sits on warm ground
            var pm = new PatchMesh(parent, pos, "PumpkinBed"); pm.Add(Drape(Mound(1.6f, 0.12f, rnd.Next()), pos, Quaternion.identity), foliage, pos + Vector3.down * 0.03f, Quaternion.identity); pm.Emit();
            GameObject At(string n, Mesh m, Material mat, Vector3 off, Vector3 euler, Vector3 sc)
            {
                var g = ShapeMeshes.Obj(n, m, mat, parent, Vector3.zero, euler, sc); g.transform.position = pos + off; return g;
            }
            const int vines = 6;
            var petalMesh = ShapeMeshes.Ellipsoid(0.1f, 0.02f, 8, 5); var centreMesh = ShapeMeshes.Ellipsoid(0.04f, 0.035f, 8, 6);   // shared by every vine-tip flower
            for (int v = 0; v < vines; v++)
            {
                float a0 = v * 6.283f / vines + (float)rnd.NextDouble() * 0.4f, len = 1.7f + (float)rnd.NextDouble() * 0.5f, wig = 0.3f + (float)rnd.NextDouble() * 0.3f, ph = (float)rnd.NextDouble() * 6f;
                var pts = new List<Vector3>();
                for (int i = 0; i <= 10; i++)
                {
                    float q = i / 10f, d = 0.25f + len * q, a = a0 + wig * Mathf.Sin(q * 5f + ph);
                    pts.Add(new Vector3(Mathf.Cos(a) * d, 0.06f + 0.03f * Mathf.Sin(q * 9f + ph), Mathf.Sin(a) * d));
                }
                At("Vine" + v, ShapeMeshes.Tube(pts, q => 0.032f - 0.016f * q, 6), foliage, Vector3.zero, Vector3.zero, Vector3.one);
                for (int i = 2; i <= 8; i += 2)   // big leaves on alternate sides
                {
                    int side = (i / 2 + v) % 2 == 0 ? 1 : -1;
                    var tan = (pts[i + 1] - pts[i - 1]).normalized; var outv = Vector3.Cross(Vector3.up, tan) * side;
                    float ll = 0.75f - 0.05f * i * 0.3f;
                    var leafGo = ShapeMeshes.Obj("Leaf", LeafMesh.Build(ll, ll * 0.85f, 0.05f, 0.06f, 10), (i + v) % 2 == 0 ? light : foliage, parent, Vector3.zero, Vector3.zero, Vector3.one);
                    var dir = (outv + Vector3.up * 0.18f).normalized;
                    leafGo.transform.position = pos + pts[i] + dir * ll * 0.5f; leafGo.transform.rotation = Quaternion.FromToRotation(Vector3.right, dir);
                    if (i == 4)   // a curly tendril next to the leaf
                    {
                        var tp = new List<Vector3>(); var sd = pts[i] + outv * 0.05f;
                        for (int k = 0; k <= 12; k++) { float q = k / 12f, ang = q * 9f; tp.Add(sd + outv * (0.25f * q) + Vector3.up * (0.04f + 0.1f * q * Mathf.Sin(ang)) + tan * (0.1f * q * Mathf.Cos(ang))); }
                        At("Tendril", ShapeMeshes.Tube(tp, q => 0.012f * (1f - 0.5f * q), 5), light, Vector3.zero, Vector3.zero, Vector3.one);
                    }
                }
                // a small yellow flower at the vine tip
                var tip = pts[pts.Count - 1] + Vector3.up * 0.05f;
                for (int pt = 0; pt < 5; pt++)
                {
                    float pa = pt * 1.257f;
                    At("Petal", petalMesh, _yellow, tip + new Vector3(Mathf.Cos(pa) * 0.1f, 0f, Mathf.Sin(pa) * 0.1f), new Vector3(0, -pa * Mathf.Rad2Deg, 20f), new Vector3(1.2f, 1f, 0.7f));
                }
                At("FlowerCentre", centreMesh, _gold, tip + Vector3.up * 0.02f, Vector3.zero, Vector3.one);
            }
            // the pumpkins: ribbed and squat in the seed's warm orange, two paler green-gold ones, each facing its own way on a little leaf pad (the glowing face is in the seed material's emission map)
            var pale = Derived(fruit, "M_PumpkinPale", m => { if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.Lerp(fruit.GetColor("_BaseColor"), new Color(0.55f, 0.75f, 0.25f), 0.65f)); });
            var pumpkin = ShapeMeshes.Pumpkin();
            for (int m = 0; m < 5; m++)
            {
                float a = m * 1.257f + (float)rnd.NextDouble() * 0.4f, d = m == 0 ? 0.1f : 0.7f + (float)rnd.NextDouble() * 0.55f, s = 1.05f + (float)rnd.NextDouble() * 0.5f;
                var g = At("Pumpkin" + m, pumpkin, m % 3 == 2 ? pale : fruit, new Vector3(Mathf.Cos(a) * d, 0.23f * s + 0.03f, Mathf.Sin(a) * d), new Vector3((float)(rnd.NextDouble() - 0.5) * 8f, (float)rnd.NextDouble() * 360f, (float)(rnd.NextDouble() - 0.5) * 8f), Vector3.one * s);
                var padGo = ShapeMeshes.Obj("Pad", LeafMesh.Build(0.9f, 0.7f, 0.02f, 0.03f, 8), light, parent, Vector3.zero, Vector3.zero, Vector3.one);
                padGo.transform.position = pos + new Vector3(Mathf.Cos(a) * d, 0.015f, Mathf.Sin(a) * d); padGo.transform.rotation = Quaternion.Euler(0, a * 57f + 90f * m, 0);
            }
        }

        /// <summary>Heat-seed source, second look: one giant lantern pumpkin (about 1.8 m across, solid) to one side of the seeds, a thick curled stem with
        /// three leaves on top, two small pumpkins leaning on it and three short creeping vines. The seeds drop in the clear middle.</summary>
        static void GiantPumpkin(Transform parent, Vector3 pos, Material fruit, System.Random rnd)
        {
            var foliage = Kit.Mat("M_Foliage"); var light = Kit.Mat("M_FoliageLight");
            var pm = new PatchMesh(parent, pos, "PumpkinBed"); pm.Add(Drape(Mound(1.8f, 0.12f, rnd.Next()), pos, Quaternion.identity), foliage, pos + Vector3.down * 0.03f, Quaternion.identity); pm.Emit();
            GameObject At(string n, Mesh m, Material mat, Vector3 off, Vector3 euler, Vector3 sc)
            {
                var g = ShapeMeshes.Obj(n, m, mat, parent, Vector3.zero, euler, sc); g.transform.position = pos + off; return g;
            }
            float a = (float)rnd.NextDouble() * 6.283f;
            var side = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            var c = side * 1.45f;
            var pumpkin = ShapeMeshes.Pumpkin(12);
            const float S = 3.0f;   // the lathe is 0.6 m across, 0.46 m tall at scale 1
            var big = At("PumpkinGiant", pumpkin, fruit, c + Vector3.up * (0.23f * S - 0.05f), new Vector3(0f, (float)rnd.NextDouble() * 360f, 0f), new Vector3(S, S * 0.9f, S));
            var col = big.AddComponent<SphereCollider>(); col.radius = 0.28f; col.center = Vector3.zero;   // in the mesh's own space: about 0.85 m round
            int gl = LayerMask.NameToLayer(Layers.GroundName); if (gl >= 0) big.layer = gl;
            // the stem: a thick, curling tube out of the top, three leaves round its foot
            var top = c + Vector3.up * (0.46f * S * 0.9f - 0.1f);
            var sp = new List<Vector3>();
            for (int i = 0; i <= 8; i++) { float q = i / 8f; sp.Add(top + Vector3.up * (0.45f * q) + side * (0.25f * q * q) + Vector3.Cross(Vector3.up, side) * (0.12f * Mathf.Sin(q * 3f))); }
            At("Stem", ShapeMeshes.Tube(sp, q => 0.11f - 0.06f * q, 7), foliage, Vector3.zero, Vector3.zero, Vector3.one);
            for (int k = 0; k < 3; k++)
            {
                float la = a + k * 2.094f + 0.5f; var dir = (new Vector3(Mathf.Cos(la), 0f, Mathf.Sin(la)) + Vector3.up * 0.35f).normalized;
                var lf = ShapeMeshes.Obj("Leaf", LeafMesh.Build(0.9f, 0.8f, 0.08f, 0.08f, 10), k % 2 == 0 ? light : foliage, parent, Vector3.zero, Vector3.zero, Vector3.one);
                lf.transform.position = pos + top + dir * 0.45f; lf.transform.rotation = Quaternion.FromToRotation(Vector3.right, dir);
            }
            // two small pumpkins leaning on it, one pale
            var pale = Derived(fruit, "M_PumpkinPale", m => { if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.Lerp(fruit.GetColor("_BaseColor"), new Color(0.55f, 0.75f, 0.25f), 0.65f)); });
            for (int m = 0; m < 2; m++)
            {
                float pa = a + (m == 0 ? 1.0f : -1.1f); float s = 0.95f + (float)rnd.NextDouble() * 0.3f;
                var off = c + new Vector3(Mathf.Cos(pa), 0f, Mathf.Sin(pa)) * 1.15f;
                At("Pumpkin" + m, ShapeMeshes.Pumpkin(), m == 1 ? pale : fruit, off + Vector3.up * (0.23f * s + 0.02f), new Vector3((float)(rnd.NextDouble() - 0.5) * 10f, (float)rnd.NextDouble() * 360f, 0f), Vector3.one * s);
            }
            // three creeping vines out of the giant's foot, away from the seeds
            for (int v = 0; v < 3; v++)
            {
                float a0 = a + (v - 1) * 0.9f, len = 1.3f + (float)rnd.NextDouble() * 0.5f, ph = (float)rnd.NextDouble() * 6f;
                var pts = new List<Vector3>();
                for (int i = 0; i <= 8; i++) { float q = i / 8f, d = 0.7f + len * q, aa = a0 + 0.35f * Mathf.Sin(q * 5f + ph); pts.Add(c + new Vector3(Mathf.Cos(aa) * d, 0.06f + 0.03f * Mathf.Sin(q * 9f + ph), Mathf.Sin(aa) * d)); }
                At("Vine" + v, ShapeMeshes.Tube(pts, q => 0.034f - 0.018f * q, 6), foliage, Vector3.zero, Vector3.zero, Vector3.one);
                for (int i = 3; i <= 7; i += 4)
                {
                    var tan = (pts[i + 1] - pts[i - 1]).normalized; var outv = Vector3.Cross(Vector3.up, tan) * (i == 3 ? 1f : -1f);
                    var dir = (outv + Vector3.up * 0.2f).normalized;
                    var lg = ShapeMeshes.Obj("Leaf", LeafMesh.Build(0.65f, 0.55f, 0.05f, 0.06f, 10), (i + v) % 2 == 0 ? light : foliage, parent, Vector3.zero, Vector3.zero, Vector3.one);
                    lg.transform.position = pos + pts[i] + dir * 0.32f; lg.transform.rotation = Quaternion.FromToRotation(Vector3.right, dir);
                }
            }
        }

        // ------------------------------------------------------------------ parachute leaf
        /// <summary>Parachute leaf plant, two looks: a short pale stalk carrying three huge yellow-orange leaves (the parachute leaves) on curved stems,
        /// or a low rosette of five leaves arching from the ground round a furled one (LeafRosette); both with a soft glow so they stand out on the island.</summary>
        public static void LeafPlant(Transform parent, Vector3 pos, System.Random rnd)
        {
            EnsureMaterials();
            if (SecondLook(pos, 5102)) { LeafRosette(parent, pos, rnd); return; }
            var stem = Mat("M_FoliageLight"); var light = Mat("M_FoliageLight"); var dark = Mat("M_Foliage"); var glow = Kit.Mat("M_PortalGlow");
            // a fleshy stalk with node rings and a swollen root, small yellow leaflets low down, on a moss cushion
            var pm = new PatchMesh(parent, pos, "LeafPlant"); int sides = Sides(10);
            PatchGround(pm, parent, pos, 1.3f, rnd, 4);
            var stalk = new List<Vector3>(); for (int k = 0; k <= 10; k++) { float q = k / 10f; stalk.Add(pos + new Vector3(0.05f * Mathf.Sin(q * 3f), -0.1f + q * 1.85f, 0.04f * Mathf.Cos(q * 2.4f))); }
            pm.Add(BarkTube(stalk, q => Mathf.Lerp(0.13f, 0.07f, q) * (1f + 0.5f * Mathf.Pow(1f - q, 6f)), sides), stem);
            var ringMesh = ShapeMeshes.Torus(1f, 0.18f, 16, 6);
            for (int k = 1; k < 6; k++) { var c = stalk[k * 2 - 1] + Vector3.up * 0.02f; float w = Mathf.Lerp(0.13f, 0.07f, (k * 2 - 1) / 10f); pm.Add(ringMesh, dark, c, Quaternion.identity, new Vector3(w * 1.05f, w, w * 1.05f)); }
            pm.Add(ShapeMeshes.Ellipsoid(0.36f, 0.16f, 14, 6), dark, pos + Vector3.up * 0.06f, Quaternion.identity);
            var leaflet = LeafMesh.Build(0.6f, 0.22f, 0.06f, 0.05f, 10);
            for (int k = 0; k < 5; k++)
            {
                float la = k * 1.2566f + 0.3f; var lo = new Vector3(Mathf.Cos(la), 0, Mathf.Sin(la));
                Blade(pm, leaflet, LeafMesh.PlantLeafletMaterial() ?? light, pos + lo * 0.12f + Vector3.up * (0.18f + 0.12f * k), lo + Vector3.up * 0.35f, 0.6f);
            }
            float a0 = (float)rnd.NextDouble() * 6.28f;
            for (int i = 0; i < 3; i++)
            {
                float a = a0 + i * 2.094f + ((float)rnd.NextDouble() - 0.5f) * 0.4f, R = 1.5f + (float)rnd.NextDouble() * 0.4f;
                var outward = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                var armEnd = pos + Vector3.up * (1.9f + i * 0.12f) + outward * 0.9f;
                var armFrom = pos + Vector3.up * 1.65f;
                pm.Add(BarkTube(new[] { armFrom, armFrom + outward * 0.35f + Vector3.up * 0.2f, armEnd }, q => 0.065f - 0.02f * q, Mathf.Min(sides, 7)), stem);
                pm.Add(ShapeMeshes.Ellipsoid(0.08f, 0.08f, 10, 6), dark, armEnd, Quaternion.identity);   // knuckle where the arm meets the leaf
                // the plant grows big leaves (not canopies): a blade at the end of the arm, its stem on the near side, tip up and outward
                float L = R * 1.9f, W = R * 1.2f;
                var dirUp = (outward * Mathf.Cos(0.35f) + Vector3.up * Mathf.Sin(0.35f)).normalized;
                var leaf = new GameObject("Leaf" + i); leaf.transform.SetParent(parent, true);
                leaf.transform.position = armEnd + dirUp * (L * 0.5f);
                leaf.transform.rotation = Quaternion.FromToRotation(Vector3.right, dirUp);
                leaf.AddComponent<MeshFilter>().sharedMesh = LeafMesh.Build(L, W, 0.25f, 0.3f, 40, 0.035f, 0.05f, 6);
                leaf.AddComponent<MeshRenderer>().sharedMaterial = LeafMesh.PlantLeafMaterial() ?? light;   // yellow-orange, veined (the pickup keeps the plain yellow)
            }
            pm.Emit();
            Prim("Halo", PrimitiveType.Cylinder, parent, pos + Vector3.up * 0.04f, new Vector3(2.6f, 0.02f, 2.6f), glow, false);
            var lg = new GameObject("LeafGlow"); lg.transform.SetParent(parent, true); lg.transform.position = pos + Vector3.up * 2.5f;
            var li = lg.AddComponent<Light>(); li.type = LightType.Point; li.color = new Color(0.6f, 1f, 0.7f); li.range = 7f; li.intensity = 1.2f;
        }

        /// <summary>Parachute leaf plant, second look: no stalk. Five huge yellow-orange leaves arch out of a low leafy crown like a banana rosette, their
        /// tips near the ground, and a furled leaf scroll stands in the middle (the next parachute). Wide and low where the first look is tall.</summary>
        static void LeafRosette(Transform parent, Vector3 pos, System.Random rnd)
        {
            var stem = Mat("M_FoliageLight"); var dark = Mat("M_Foliage"); var glow = Kit.Mat("M_PortalGlow");
            var leafMat = LeafMesh.PlantLeafMaterial() ?? stem;
            var pm = new PatchMesh(parent, pos, "LeafRosette");
            PatchGround(pm, parent, pos, 1.6f, rnd, 5);
            pm.Add(ShapeMeshes.Ellipsoid(0.45f, 0.2f, 14, 6), dark, pos + Vector3.up * 0.1f, Quaternion.identity);
            float a0 = (float)rnd.NextDouble() * 6.28f;
            for (int i = 0; i < 5; i++)
            {
                float a = a0 + i * 1.2566f + ((float)rnd.NextDouble() - 0.5f) * 0.3f, L = 2.3f + (float)rnd.NextDouble() * 0.5f, W = L * 0.6f;
                var outward = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                // a short fleshy petiole rising from the crown, then the blade arching out and down (two halves: the rising inner part and the drooping tip)
                var foot = pos + Vector3.up * 0.3f + outward * 0.25f;
                var knee = foot + outward * 0.45f + Vector3.up * 0.55f;
                pm.Add(BarkTube(new[] { foot - outward * 0.1f - Vector3.up * 0.1f, foot, foot + outward * 0.15f + Vector3.up * 0.35f, knee }, q => 0.075f - 0.025f * q, Sides(7)), stem);
                var dir = (outward * Mathf.Cos(0.12f) - Vector3.up * Mathf.Sin(0.12f)).normalized;   // nearly level, the arch carries the tip down
                var leaf = new GameObject("Leaf" + i); leaf.transform.SetParent(parent, true);
                leaf.transform.position = knee + dir * (L * 0.5f);
                leaf.transform.rotation = Quaternion.FromToRotation(Vector3.right, dir);
                leaf.AddComponent<MeshFilter>().sharedMesh = LeafMesh.Build(L, W, 0.55f, 0.35f, 40, 0.035f, 0.05f, 6);   // a strong arch: the tip bends down toward the ground
                leaf.AddComponent<MeshRenderer>().sharedMaterial = leafMat;
            }
            // the furled leaf in the middle: a tall, slightly twisted scroll, a lighter tip
            var scroll = Prim("LeafScroll", PrimitiveType.Capsule, parent, pos + Vector3.up * 1.0f, new Vector3(0.22f, 0.65f, 0.22f), leafMat, false);
            scroll.transform.rotation = Quaternion.Euler(((float)rnd.NextDouble() - 0.5f) * 10f, 0f, ((float)rnd.NextDouble() - 0.5f) * 10f);
            Prim("ScrollTip", PrimitiveType.Sphere, parent, pos + Vector3.up * 1.68f, new Vector3(0.12f, 0.2f, 0.12f), stem, false);
            pm.Emit();
            Prim("Halo", PrimitiveType.Cylinder, parent, pos + Vector3.up * 0.04f, new Vector3(3.4f, 0.02f, 3.4f), glow, false);
            var lg = new GameObject("LeafGlow"); lg.transform.SetParent(parent, true); lg.transform.position = pos + Vector3.up * 1.6f;
            var li = lg.AddComponent<Light>(); li.type = LightType.Point; li.color = new Color(0.6f, 1f, 0.7f); li.range = 7f; li.intensity = 1.2f;
        }

        // ------------------------------------------------------------------ vine seed: bamboo
        static Material BambooMat(Material fruit) => fruit != null
            ? Derived(fruit, "M_BambooCulm2", m => { var c = Color.Lerp(fruit.GetColor("_BaseColor"), new Color(0.5f, 0.62f, 0.32f), 0.5f) * 0.88f; c.a = 1f; m.SetColor("_BaseColor", c); m.SetColor("_EmissionColor", c * 0.06f); if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.35f); })
            : Mat("M_FoliageLight");

        /// <summary>A spray of narrow drooping bamboo leaves on a thin twig from `at` toward `dir`.</summary>
        static void BambooSpray(PatchMesh pm, Vector3 at, Vector3 dir, float len, Material twig, System.Random rnd, int sides)
        {
            dir.Normalize(); var end = at + dir * len + Vector3.down * len * 0.15f;
            pm.Add(BarkTube(new[] { at, at + dir * len * 0.5f, end }, q => 0.018f * (1f - 0.6f * q), Mathf.Min(sides, 5)), twig);
            int n = QualityTier.Lite ? 4 : 6;
            var leaf = LeafMesh.Build(0.5f, 0.075f, -0.05f, 0.015f, 8);   // negative arch: the blade droops from its stem
            for (int k = 0; k < n; k++)
            {
                float q = 0.35f + 0.65f * k / (n - 1); var p = Vector3.Lerp(at, end, q);
                float a = k * 2.4f + (float)rnd.NextDouble(); var flat = new Vector3(dir.x, 0f, dir.z).normalized; var right = Vector3.Cross(Vector3.up, flat);
                var d = flat * 0.6f + right * Mathf.Cos(a) * 0.8f + Vector3.down * (0.35f + 0.25f * (float)rnd.NextDouble());
                Blade(pm, leaf, LeafGreen(k), p, d, 0.5f, ((float)rnd.NextDouble() - 0.5f) * 40f);
            }
        }

        /// <summary>Vine-seed source, two looks: a grove of tall culms with drooping leaf sprays and young shoots (this), or a stand of three
        /// leaning giants among cut stumps and a fallen culm (BambooStand). Bamboo pieces hang among the leaves in both.</summary>
        public static void BambooGrove(Transform parent, Vector3 pos, Material fruit, Mesh fruitMesh, System.Random rnd)
        {
            EnsureMaterials();
            if (SecondLook(pos, 5103)) { BambooStand(parent, pos, fruit, fruitMesh, rnd); return; }
            var pm = new PatchMesh(parent, pos, "Grove"); var culmMat = BambooMat(fruit); int sides = Sides(8);
            PatchGround(pm, parent, pos, 1.5f, rnd, 5);
            int n = QualityTier.Lite ? 6 : 8; var culms = new List<(Vector3 foot, Quaternion rot, float h)>();
            for (int i = 0; i < n; i++)
            {
                float a = i * 6.28f / n + (float)rnd.NextDouble() * 0.5f, d = i == 0 ? 0f : 0.4f + (float)rnd.NextDouble() * 0.55f;
                int tier = (i + rnd.Next(3)) % 3;
                float h = tier == 0 ? 2.4f + (float)rnd.NextDouble() * 0.9f : tier == 1 ? 3.6f + (float)rnd.NextDouble() * 1.1f : 5.0f + (float)rnd.NextDouble() * 1.3f;
                var foot = pos + new Vector3(Mathf.Cos(a) * d, -0.15f, Mathf.Sin(a) * d);
                var rot = Quaternion.Euler(Mathf.Sin(a) * (4f + 4f * d), 0, -Mathf.Cos(a) * (4f + 4f * d));
                pm.Add(SeedMeshes.Culm(h, 0.1f + (float)rnd.NextDouble() * 0.035f, Mathf.Clamp(Mathf.RoundToInt(h * 1.4f), 3, 9), false), culmMat, foot, rot);
                culms.Add((foot, rot, h));
                // sprays from the upper joints, turning round the culm
                int sprays = h > 4.5f ? 4 : 3;
                for (int l = 0; l < sprays; l++)
                {
                    float y = h * (0.55f + 0.42f * l / Mathf.Max(1, sprays - 1)), la = l * 2.3f + i * 1.1f;
                    var at = foot + rot * Vector3.up * y; var dir = new Vector3(Mathf.Cos(la), 0.55f, Mathf.Sin(la));
                    BambooSpray(pm, at, dir, 0.55f + 0.2f * (float)rnd.NextDouble(), culmMat, rnd, sides);
                }
                // a sheath at the foot
                pm.Add(LeafMesh.Build(0.35f, 0.12f, 0.02f, 0.06f, 6), LeafGreen(2), foot + Vector3.up * 0.3f + rot * new Vector3(0.09f, 0f, 0f), Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 75f));
            }
            // young shoots: pointed, sheathed cones round the grove
            var shoot = ShapeMeshes.Lathe(new List<Vector2> { new Vector2(0.001f, 0f), new Vector2(0.09f, 0f), new Vector2(0.085f, 0.15f), new Vector2(0.06f, 0.4f), new Vector2(0.03f, 0.6f), new Vector2(0.001f, 0.75f) }, sides, false, null, "Shoot");
            var shootMat = Overgrowth.ColourMat(Overgrowth.H("7D8A3A"));
            for (int s = 0; s < 3; s++)
            {
                float a = (float)rnd.NextDouble() * 6.28f, d = 1.05f + (float)rnd.NextDouble() * 0.35f, sc = 0.5f + (float)rnd.NextDouble() * 0.6f;
                pm.Add(shoot, shootMat, Snap(pos + new Vector3(Mathf.Cos(a) * d, -0.03f, Mathf.Sin(a) * d)), Quaternion.Euler(((float)rnd.NextDouble() - 0.5f) * 14f, 0f, ((float)rnd.NextDouble() - 0.5f) * 14f), Vector3.one * sc);
            }
            // fallen leaves on the moss
            var dry = Overgrowth.ColourMat(Overgrowth.H("C7B676")); var fl = LeafMesh.Build(0.4f, 0.07f, 0.01f, 0.01f, 6);
            for (int k = 0; k < 10; k++) { float a = (float)rnd.NextDouble() * 6.28f, d = 0.3f + (float)rnd.NextDouble() * 1.1f; Blade(pm, fl, k % 3 == 0 ? dry : LeafGreen(1), Snap(pos + new Vector3(Mathf.Cos(a) * d, 0.09f - d * 0.04f, Mathf.Sin(a) * d)), new Vector3(Mathf.Cos(a * 3f), 0f, Mathf.Sin(a * 3f)), 0.4f); }
            if (fruitMesh != null)
                for (int f = 0; f < 6; f++)
                {
                    float a = (float)rnd.NextDouble() * 6.28f, d = 0.7f + (float)rnd.NextDouble() * 0.5f, y = 2.4f + (float)rnd.NextDouble() * 1.4f;
                    Fruit(parent, "Fruit" + f, pos + new Vector3(Mathf.Cos(a) * d, y, Mathf.Sin(a) * d), 0.55f, fruitMesh, fruit,
                        Quaternion.Euler(0, (float)rnd.NextDouble() * 360f, 70f + (float)rnd.NextDouble() * 20f));   // short pieces hanging almost upright
                }
            // two flowers on the culms like the ones on the vine bridges (white with mist-blue inner petals, yellow), facing outwards
            var blue = _flowerBlue != null ? _flowerBlue : _flowerBlue = RuntimeMats.NewLit("M_FlowerBlue", new Color(0.75f, 0.85f, 0.95f));
            culms.Sort((x, y) => y.h.CompareTo(x.h));
            var petal = LeafMesh.Build(0.3f, 0.13f, 0.03f, 0.03f, 8); var inner = LeafMesh.Build(0.18f, 0.08f, 0.02f, 0.03f, 6);
            for (int fl2 = 0; fl2 < 2 && fl2 + 1 < culms.Count; fl2++)
            {
                var (foot, rot, ch) = culms[fl2 + 1];
                var on = foot + rot * Vector3.up * ch * (0.48f + 0.1f * fl2);
                var outward = new Vector3(on.x - pos.x, 0, on.z - pos.z); outward = outward.sqrMagnitude < 0.01f ? Vector3.right : outward.normalized;
                var axis = (outward + Vector3.up * 0.35f).normalized; var q = Quaternion.FromToRotation(Vector3.up, axis); var fc = on + axis * 0.16f;
                pm.Add(BarkTube(new[] { on, on + axis * 0.08f, fc }, t => 0.02f, 5), culmMat);
                for (int pt = 0; pt < 8; pt++) { float pa = pt * 0.785f; Blade(pm, petal, fl2 == 0 ? _white : _yellow, fc, q * new Vector3(Mathf.Cos(pa), 0.3f, Mathf.Sin(pa)), 0.3f); }
                for (int pt = 0; pt < 5; pt++) { float pa = pt * 1.257f + 0.4f; Blade(pm, inner, fl2 == 0 ? blue : _white, fc + axis * 0.03f, q * new Vector3(Mathf.Cos(pa), 0.8f, Mathf.Sin(pa)), 0.18f); }
                pm.Add(ShapeMeshes.Ellipsoid(0.06f, 0.05f, 10, 6), Kit.Mat("M_Crystal") ?? _white, fc + axis * 0.05f, q);
            }
            pm.Emit();
        }

        /// <summary>Vine-seed source, second look: three thick culms leaning apart from one clump, cut stumps of old culms round them (some holding
        /// rain water), a fallen culm on the moss and bamboo pieces lying by the stumps.</summary>
        static void BambooStand(Transform parent, Vector3 pos, Material fruit, Mesh fruitMesh, System.Random rnd)
        {
            var pm = new PatchMesh(parent, pos, "Stand"); var culmMat = BambooMat(fruit); int sides = Sides(8);
            PatchGround(pm, parent, pos, 1.8f, rnd, 5);
            float a0 = (float)rnd.NextDouble() * 6.28f;
            for (int i = 0; i < 3; i++)
            {
                float a = a0 + i * 2.094f + ((float)rnd.NextDouble() - 0.5f) * 0.5f, h = 4.6f + i * 0.6f + (float)rnd.NextDouble() * 0.6f, lean = 9f + 5f * (float)rnd.NextDouble();
                var foot = pos + new Vector3(Mathf.Cos(a) * 0.22f, -0.15f, Mathf.Sin(a) * 0.22f);
                var rot = Quaternion.AngleAxis(lean, Vector3.Cross(Vector3.up, new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a))));
                pm.Add(SeedMeshes.Culm(h, 0.16f + (float)rnd.NextDouble() * 0.03f, Mathf.Clamp(Mathf.RoundToInt(h * 1.2f), 4, 8), false), culmMat, foot, rot);
                for (int l = 0; l < 5; l++)
                {
                    float y = h * (0.5f + 0.47f * l / 4f), la = a + (l - 2) * 0.9f;
                    BambooSpray(pm, foot + rot * Vector3.up * y, new Vector3(Mathf.Cos(la), 0.45f, Mathf.Sin(la)), 0.7f + 0.25f * (float)rnd.NextDouble(), culmMat, rnd, sides);
                }
                if (fruitMesh != null)
                    for (int f = 0; f < 2; f++)
                    {
                        var at = foot + rot * Vector3.up * (h * (0.45f + 0.12f * f)) + new Vector3(Mathf.Cos(a + 1.2f * f), 0f, Mathf.Sin(a + 1.2f * f)) * 0.3f;
                        Fruit(parent, "Fruit" + (i * 2 + f), at, 0.55f, fruitMesh, fruit, Quaternion.Euler(0, (float)rnd.NextDouble() * 360f, 72f + (float)rnd.NextDouble() * 16f));
                    }
            }
            // cut stumps on an arc outside the drop ring, two with water in the hollow
            var water = Kit.Mat("M_Water"); var hollow = Overgrowth.ColourMat(Overgrowth.H("5E6B2E"));
            var lens = ShapeMeshes.Ellipsoid(1f, 1f, 12, 3);
            for (int s = 0; s < 5; s++)
            {
                float a = a0 + 1.0f + s * 0.95f + ((float)rnd.NextDouble() - 0.5f) * 0.3f, d = 1.75f + (float)rnd.NextDouble() * 0.3f;
                float h = 0.35f + (float)rnd.NextDouble() * 0.9f, r = 0.13f + (float)rnd.NextDouble() * 0.05f;
                var foot = Snap(pos + new Vector3(Mathf.Cos(a) * d, -0.08f, Mathf.Sin(a) * d));
                pm.Add(SeedMeshes.Culm(h, r, Mathf.Max(1, Mathf.RoundToInt(h * 1.6f)), false), culmMat, foot, Quaternion.Euler(((float)rnd.NextDouble() - 0.5f) * 6f, 0f, ((float)rnd.NextDouble() - 0.5f) * 6f));
                var top = foot + Vector3.up * (h + 0.003f);
                pm.Add(lens, s % 2 == 0 && water != null ? water : hollow, top, Quaternion.identity, new Vector3(r * 0.66f, 0.008f, r * 0.66f));
                if (s % 2 == 1) BambooSpray(pm, foot + Vector3.up * h * 0.7f, new Vector3(Mathf.Cos(a), 0.9f, Mathf.Sin(a)), 0.35f, culmMat, rnd, sides);   // a new twig from an old stump
            }
            // the fallen culm, lying across the moss on the far side of the stumps
            {
                float a = a0 + 3.6f; var c = pos + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 1.95f + Vector3.up * 0.1f;
                var m = SeedMeshes.Culm(2.6f, 0.11f, 3, false);
                var e0 = Snap(c - new Vector3(-Mathf.Sin(a), 0f, Mathf.Cos(a)) * 1.3f); var e1 = Snap(c + new Vector3(-Mathf.Sin(a), 0f, Mathf.Cos(a)) * 1.3f);
                pm.Add(m, culmMat, e0, Quaternion.FromToRotation(Vector3.up, (e1 - e0).normalized));
            }
            if (fruitMesh != null)
                for (int f = 0; f < 2; f++)
                {
                    float a = a0 + 1.5f + f * 1.9f; var at = Snap(pos + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 1.5f + Vector3.up * 0.12f);
                    Fruit(parent, "Fruit" + (6 + f), at, 0.55f, fruitMesh, fruit, Quaternion.Euler(0f, a * Mathf.Rad2Deg + 70f, 8f));   // pieces lying by the stumps
                }
            pm.Emit();
        }

        // ------------------------------------------------------------------ beanstalk seed: beans
        static Material StalkGreen() => Overgrowth.ColourMat(Overgrowth.H(Theme == LevelTheme.Autumn ? "7F8F3A" : "5FA046"));

        static void HangBeans(Transform parent, Vector3 at, int count, Mesh fruitMesh, Material fruit, System.Random rnd)
        {
            for (int b = 0; b < count; b++)
            {
                var pp = at + new Vector3(((float)rnd.NextDouble() - 0.5f) * 0.12f, -0.1f - b * 0.08f, ((float)rnd.NextDouble() - 0.5f) * 0.12f);
                if (fruitMesh != null) Fruit(parent, "Bean", pp, 0.9f, fruitMesh, fruit, Quaternion.Euler(0, (float)rnd.NextDouble() * 360f, 70f + (float)rnd.NextDouble() * 20f));   // beans dangling from the vine
                else Prim("Bean", PrimitiveType.Capsule, parent, pp, new Vector3(0.07f, 0.16f, 0.07f), fruit != null ? fruit : _bean, false);
            }
        }

        static void BeanFlower(PatchMesh pm, Vector3 at, Material mat)
        {
            var petal = LeafMesh.Build(0.1f, 0.07f, 0.01f, 0.02f, 6);
            for (int k = 0; k < 3; k++) { float a = k * 2.094f; Blade(pm, petal, mat, at, new Vector3(Mathf.Cos(a), -0.4f, Mathf.Sin(a)), 0.1f); }
        }

        /// <summary>Beanstalk-seed source, two looks: a bean teepee (four bark poles tied at the top, twining vines with three-part leaves,
        /// small flowers and hanging pods), or one wild young beanstalk curling up out of the moss (WildBean).</summary>
        public static void BeanPatch(Transform parent, Vector3 pos, Material fruit, Mesh fruitMesh, System.Random rnd)
        {
            EnsureMaterials();
            if (SecondLook(pos, 5104)) { WildBean(parent, pos, fruit, fruitMesh, rnd); return; }
            var pm = new PatchMesh(parent, pos, "Beans"); int sides = Sides(7); var bark = Bark(); var stalk = StalkGreen();
            PatchGround(pm, parent, pos, 1.55f, rnd, 4);
            float a0 = (float)rnd.NextDouble() * 6.28f; var apex = pos + new Vector3(0.05f, 2.9f + (float)rnd.NextDouble() * 0.3f, -0.04f);
            for (int i = 0; i < 4; i++)
            {
                float a = a0 + i * 1.571f + ((float)rnd.NextDouble() - 0.5f) * 0.3f;
                var foot = Snap(pos + new Vector3(Mathf.Cos(a) * 0.8f, -0.15f, Mathf.Sin(a) * 0.8f));
                var dir = (apex - foot).normalized; var top = apex + dir * (0.25f + 0.1f * (float)rnd.NextDouble());
                var pts = new List<Vector3>(); for (int k = 0; k <= 6; k++) pts.Add(Vector3.Lerp(foot, top, k / 6f) + Vector3.Cross(dir, Vector3.up).normalized * 0.03f * Mathf.Sin(k * 1.3f + i));
                pm.Add(BarkTube(pts, q => 0.05f - 0.015f * q, sides, 1.2f), bark);
                // the vine twines up the pole, three turns and a half
                var side = Vector3.Cross(dir, Vector3.up).normalized; var fwd = Vector3.Cross(side, dir); float len = (apex - foot).magnitude * 0.88f, ph = (float)rnd.NextDouble() * 6f;
                var vp = new List<Vector3>();
                for (int k = 0; k <= 40; k++) { float q = k / 40f, ang = q * 22f + ph; vp.Add(foot + dir * (0.1f + len * q) + (side * Mathf.Cos(ang) + fwd * Mathf.Sin(ang)) * 0.065f); }
                pm.Add(BarkTube(vp, q => 0.022f - 0.01f * q, Mathf.Min(sides, 5)), stalk);
                for (int k = 6; k <= 38; k += 5)
                {
                    var outv = (vp[k] - (foot + dir * (0.1f + len * k / 40f))).normalized;
                    Trifoliate(pm, vp[k], outv + Vector3.up * 0.4f, 0.75f + 0.25f * (float)rnd.NextDouble(), stalk, LeafGreen(k), sides);
                }
                Tendril(pm, vp[40], dir + side * 0.5f, 0.45f, stalk, sides);
                BeanFlower(pm, vp[22] + (vp[22] - vp[21]).normalized * 0.02f, i % 2 == 0 ? _purple : _white);
                for (int b = 0; b < 2; b++) { int k = 12 + b * 12 + i; HangBeans(parent, vp[k] + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.1f, 2 - b, fruitMesh, fruit, rnd); }
            }
            // twine round the tied top
            var ring = new List<Vector3>(); for (int k = 0; k <= 14; k++) { float q = k / 14f * 6.283f; ring.Add(apex + new Vector3(Mathf.Cos(q) * 0.08f, 0.03f * Mathf.Sin(q * 3f), Mathf.Sin(q) * 0.08f)); }
            pm.Add(BarkTube(ring, q => 0.022f, 5), Overgrowth.ColourMat(Overgrowth.H("C9A86A")));
            pm.Emit();
        }

        /// <summary>Beanstalk-seed source, second look: a young wild beanstalk, a thick fluted stalk curling up 3 m out of the moss on its roots,
        /// two side shoots arching out, three-part leaves, coiled tendrils and pods hanging from the shoots (a small cousin of the grown beanstalk).</summary>
        static void WildBean(Transform parent, Vector3 pos, Material fruit, Mesh fruitMesh, System.Random rnd)
        {
            var pm = new PatchMesh(parent, pos, "WildBean"); int sides = Sides(9); var stalk = StalkGreen();
            PatchGround(pm, parent, pos, 1.4f, rnd, 5);
            float ph = (float)rnd.NextDouble() * 6.28f; var main = new List<Vector3>();
            for (int k = 0; k <= 24; k++) { float q = k / 24f; main.Add(pos + new Vector3(0.3f * Mathf.Sin(q * 4.2f + ph) * q, -0.1f + q * 3.1f, 0.3f * Mathf.Cos(q * 3.3f + ph) * q)); }
            pm.Add(BarkTube(main, q => Mathf.Lerp(0.14f, 0.025f, Mathf.Pow(q, 0.8f)) * (1f + 0.08f * Mathf.Sin(q * 40f)), sides), stalk);
            Tendril(pm, main[24], main[24] - main[22], 0.6f, stalk, sides);
            for (int r = 0; r < 4; r++)   // roots spreading into the moss
            {
                float a = ph + r * 1.571f + (float)rnd.NextDouble() * 0.5f; var o = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                pm.Add(BarkTube(new[] { pos + Vector3.up * 0.25f + o * 0.05f, pos + Vector3.up * 0.12f + o * 0.3f, Snap(pos + o * 0.6f + Vector3.down * 0.04f), Snap(pos + o * 0.8f + Vector3.down * 0.15f) }, q => 0.07f * (1f - 0.7f * q), Mathf.Min(sides, 6)), stalk);
            }
            for (int s = 0; s < 2; s++)
            {
                int k0 = s == 0 ? 8 : 14; float a = ph + 1.3f + s * 2.8f; var o = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                var sp = new List<Vector3>(); for (int k = 0; k <= 12; k++) { float q = k / 12f; sp.Add(main[k0] + o * (1.5f * q) + Vector3.up * (0.6f * Mathf.Sin(q * 2.6f)) + Vector3.Cross(o, Vector3.up) * 0.15f * Mathf.Sin(q * 5f)); }
                pm.Add(BarkTube(sp, q => Mathf.Lerp(0.06f, 0.015f, q), Mathf.Min(sides, 6)), stalk);
                Tendril(pm, sp[12], sp[12] - sp[11], 0.5f, stalk, sides);
                for (int k = 3; k <= 11; k += 4) Trifoliate(pm, sp[k], o + Vector3.up * 0.6f + Vector3.Cross(Vector3.up, o) * (k % 8 == 3 ? 0.6f : -0.6f), 1.3f, stalk, LeafGreen(k), sides);
                HangBeans(parent, sp[6] + Vector3.down * 0.05f, 3, fruitMesh, fruit, rnd);
                HangBeans(parent, sp[10] + Vector3.down * 0.05f, 2, fruitMesh, fruit, rnd);
                BeanFlower(pm, sp[8] + Vector3.up * 0.04f, s == 0 ? _purple : _white);
            }
            for (int k = 4; k <= 22; k += 3)
            {
                float a = ph + k * 2.1f; var o = new Vector3(Mathf.Cos(a), 0.5f, Mathf.Sin(a));
                Trifoliate(pm, main[k], o, 1.5f - k * 0.025f, stalk, LeafGreen(k), sides);
            }
            HangBeans(parent, main[18] + new Vector3(0.12f, 0f, 0.05f), 2, fruitMesh, fruit, rnd);
            pm.Emit();
        }

        // ------------------------------------------------------------------ shelf seed: puffballs
        static void Puffballs(Transform parent, Vector3 pos, Mesh fruitMesh, Material fruit, float[] sizes, System.Func<int, Vector3> at, System.Random rnd)
        {
            for (int i = 0; i < sizes.Length; i++)
            {
                var p = Snap(at(i)) + Vector3.up * (0.27f * sizes[i] + 0.04f);
                if (fruitMesh != null) Fruit(parent, "Puffball" + i, p, sizes[i], fruitMesh, fruit != null ? fruit : _white, Quaternion.Euler((float)(rnd.NextDouble() - 0.5) * 14f, (float)rnd.NextDouble() * 360f, (float)(rnd.NextDouble() - 0.5) * 14f));
                else Prim("Puffball" + i, PrimitiveType.Sphere, parent, p, Vector3.one * 0.45f * sizes[i], fruit != null ? fruit : _white, false);
            }
        }

        /// <summary>Shelf-seed source, two looks: a mossy fallen log with shelf fungi along its side, puffballs and toadstools round it (this), or an
        /// old stump on its roots with tiers of shelf fungi and a fairy ring of puffballs (Stump).</summary>
        public static void ShelfPatch(Transform parent, Vector3 pos, Material fruit, Mesh fruitMesh, System.Random rnd)
        {
            EnsureMaterials();
            if (SecondLook(pos, 5105)) { Stump(parent, pos, fruit, fruitMesh, rnd); return; }
            var pm = new PatchMesh(parent, pos, "Log"); int sides = Sides(12); var bark = Bark();
            PatchGround(pm, parent, pos, 1.8f, rnd, 5);
            float yaw = (float)rnd.NextDouble() * 6.28f; var ax = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw)); var side = Vector3.Cross(Vector3.up, ax);
            const float L = 2.8f, R = 0.36f;
            float y0 = GroundY(pos - ax * L * 0.45f) - pos.y, y1 = GroundY(pos + ax * L * 0.45f) - pos.y;   // the log lies along the slope
            var pts = new List<Vector3>(); for (int k = 0; k <= 10; k++) { float q = k / 10f; pts.Add(pos + ax * (q - 0.5f) * L + side * 0.08f * Mathf.Sin(q * 3.1f) + Vector3.up * (R * 0.78f + 0.03f * Mathf.Sin(q * 6f) + Mathf.Lerp(y0, y1, q))); }
            pm.Add(BarkTube(pts, q => R * (1f - 0.12f * q) * (1f + 0.04f * Mathf.Sin(q * 23f)), sides, 0.9f), bark);
            EndGrain(pm, pts[0] - (pts[1] - pts[0]).normalized * 0.005f, pts[0] - pts[1], R * 0.97f);
            EndGrain(pm, pts[10] + (pts[10] - pts[9]).normalized * 0.005f, pts[10] - pts[9], R * 0.86f);
            // a broken branch stub, moss cushions draped over the top
            var stubAt = pts[6] + Vector3.up * R * 0.7f + side * R * 0.5f;
            var stubEnd = stubAt + (side * 0.5f + Vector3.up * 0.8f) * 0.45f;
            pm.Add(BarkTube(new[] { stubAt - (stubEnd - stubAt) * 0.3f, stubAt, stubEnd }, q => 0.1f - 0.03f * q, Mathf.Min(sides, 7)), bark);
            EndGrain(pm, stubEnd, stubEnd - stubAt, 0.07f);
            for (int m = 0; m < 4; m++)
            {
                var c = pts[1 + m * 2 + (m > 1 ? 1 : 0)] + Vector3.up * R * 0.82f + side * ((float)rnd.NextDouble() - 0.5f) * R * 0.5f;
                pm.Add(SoftRock(rnd.Next(8)), MossMat(m % 2 == 1), c, Quaternion.Euler(0f, yaw * Mathf.Rad2Deg + (float)rnd.NextDouble() * 40f, 0f), new Vector3(0.5f, 0.16f, 0.42f) * 0.62f * (0.8f + 0.5f * (float)rnd.NextDouble()));
            }
            // shelf fungi in two clusters on the side that faces away from the drop ring's middle, overlapping in tiers
            for (int b = 0; b < 6; b++)
            {
                int k = b < 3 ? 3 : 7; float s = b % 3 == 0 ? 1f : -1f;
                var outv = (side * s * 0.95f + Vector3.up * 0.3f).normalized;
                var at = pts[k] + ax * (b % 3) * 0.14f + outv * R * 0.92f + Vector3.up * (0.08f * (b % 3) - 0.08f);
                Bracket(pm, at, side * s, 0.13f + 0.04f * ((b + 1) % 3));
            }
            Puffballs(parent, pos, fruitMesh, fruit, new[] { 2.6f, 1.9f, 1.4f, 2.1f, 1.2f, 1.0f, 0.85f }, i =>
            {
                float a = yaw + (i < 4 ? 1.5f : -1.6f) + (i % 4) * 0.45f + (float)rnd.NextDouble() * 0.2f, d = 1.5f + 0.25f * (i % 3);
                return pos + new Vector3(Mathf.Cos(a) * d, 0f, Mathf.Sin(a) * d);
            }, rnd);
            float[] ts = { 0.75f, 0.5f, 0.38f, 0.3f };
            for (int i = 0; i < ts.Length; i++)
            {
                float a = yaw + 3.4f + i * 0.5f + (float)rnd.NextDouble() * 0.3f, d = 1.3f + 0.3f * i;
                Toadstool(pm, pos + new Vector3(Mathf.Cos(a) * d, -0.02f, Mathf.Sin(a) * d), ts[i], ((float)rnd.NextDouble() - 0.5f) * 14f, (float)rnd.NextDouble() * 360f);
            }
            pm.Emit();
        }

        /// <summary>Shelf-seed source, second look: a wide old stump with roots running into the moss, ringed end grain and moss on top, tiers of
        /// shelf fungi up one side, a fairy ring of puffballs round it with small toadstools between them.</summary>
        static void Stump(Transform parent, Vector3 pos, Material fruit, Mesh fruitMesh, System.Random rnd)
        {
            var pm = new PatchMesh(parent, pos, "Stump"); int sides = Sides(14); var bark = Bark();
            PatchGround(pm, parent, pos, 1.9f, rnd, 6);
            const float H = 1.0f, R = 0.46f; float ph = (float)rnd.NextDouble() * 6.28f;
            var pts = new List<Vector3>(); for (int k = 0; k <= 8; k++) { float q = k / 8f; pts.Add(pos + new Vector3(0.04f * Mathf.Sin(q * 3f + ph), -0.15f + q * (H + 0.15f), 0.04f * Mathf.Cos(q * 2f + ph))); }
            pm.Add(BarkTube(pts, q => R * (1f + 0.45f * Mathf.Pow(1f - q, 4f)) * (1f + 0.05f * Mathf.Sin(q * 17f)), sides, 0.9f), bark);
            var top = pts[8];
            EndGrain(pm, top, Vector3.up + new Vector3(0.08f, 0f, 0.05f), R * 0.98f);
            // jagged splinters round the rim where the tree broke, moss across half of the top
            for (int s = 0; s < 5; s++)
            {
                float a = ph + s * 0.7f; var o = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)); float h = 0.12f + 0.12f * (float)rnd.NextDouble();
                pm.Add(BarkTube(new[] { top + o * R * 0.88f - Vector3.up * 0.05f, top + o * R * 0.85f + Vector3.up * h * 0.6f, top + o * R * 0.8f + Vector3.up * h }, q => 0.07f * (1f - 0.95f * q), 4), bark);
            }
            pm.Add(SoftRock(rnd.Next(8)), MossMat(true), top + new Vector3(Mathf.Cos(ph + 3.4f), 0f, Mathf.Sin(ph + 3.4f)) * R * 0.35f + Vector3.up * 0.02f, Quaternion.Euler(0f, ph * 50f, 0f), new Vector3(0.55f, 0.12f, 0.4f) * 0.62f);
            // roots: five buttresses running out and down into the moss
            for (int r = 0; r < 5; r++)
            {
                float a = ph + r * 1.257f + ((float)rnd.NextDouble() - 0.5f) * 0.4f; var o = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)); float len = 0.9f + 0.4f * (float)rnd.NextDouble();
                pm.Add(BarkTube(new[] { pos + o * R * 0.6f + Vector3.up * 0.45f, pos + o * (R + 0.15f) + Vector3.up * 0.22f, Snap(pos + o * (R + len * 0.6f) + Vector3.up * 0.03f), Snap(pos + o * (R + len) + Vector3.down * 0.12f) }, q => 0.17f * (1f - 0.75f * q), Mathf.Min(sides, 7), 1.2f), bark);
            }
            // tiers of shelf fungi up one side
            float fa = ph + 1.8f;
            for (int b = 0; b < 5; b++)
            {
                float a = fa + (b % 2 == 0 ? 0f : 0.35f) + b * 0.12f, y = 0.2f + b * 0.17f; var o = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                float rr = R * (1f + 0.45f * Mathf.Pow(1f - (y + 0.15f) / (H + 0.15f), 4f));
                Bracket(pm, pos + o * rr * 0.98f + Vector3.up * y, o, 0.2f - b * 0.02f);
            }
            // fairy ring: puffballs and toadstools round the stump, open on the fungus side
            int n = 7;
            Puffballs(parent, pos, fruitMesh, fruit, new[] { 1.0f, 1.5f, 0.8f, 1.3f, 0.75f, 1.6f, 0.9f }, i =>
            {
                float a = fa + 0.7f + i * (4.9f / (n - 1)), d = 1.9f + 0.15f * Mathf.Sin(i * 2.3f);
                return pos + new Vector3(Mathf.Cos(a) * d, 0f, Mathf.Sin(a) * d);
            }, rnd);
            for (int i = 0; i < 5; i++)
            {
                float a = fa + 1.1f + i * 1.0f, d = 1.95f + 0.2f * (float)rnd.NextDouble();
                Toadstool(pm, pos + new Vector3(Mathf.Cos(a) * d, -0.02f, Mathf.Sin(a) * d), 0.28f + 0.14f * (float)rnd.NextDouble(), ((float)rnd.NextDouble() - 0.5f) * 16f, (float)rnd.NextDouble() * 360f);
            }
            Toadstool(pm, pos + new Vector3(Mathf.Cos(fa - 0.6f), 0f, Mathf.Sin(fa - 0.6f)) * (R + 0.35f), 0.55f, -8f, 30f);
            pm.Emit();
        }

        // ------------------------------------------------------------------ dew seed: succulents
        static void Rosettes(Transform parent, PatchMesh pm, Vector3[] at, float[] sc, Mesh fruitMesh, Material fruit, System.Random rnd)
        {
            var water = Kit.Mat("M_Water"); var lens = ShapeMeshes.Ellipsoid(1f, 1f, 14, 3);
            for (int i = 0; i < at.Length; i++)
            {
                var p = at[i] + Vector3.up * (0.12f + 0.14f * sc[i]);
                if (fruitMesh != null) Fruit(parent, "Rosette" + i, p, sc[i], fruitMesh, fruit, Quaternion.Euler(((float)rnd.NextDouble() - 0.5f) * 8f, (float)rnd.NextDouble() * 360f, ((float)rnd.NextDouble() - 0.5f) * 8f));
                else Prim("Rosette" + i, PrimitiveType.Sphere, parent, p, new Vector3(sc[i] * 0.5f, sc[i] * 0.25f, sc[i] * 0.5f), fruit, false);
                if (water == null || sc[i] < 1f) continue;
                // dew pooled in the middle of each big rosette: a small water lens with a bright dewdrop on it
                pm.Add(lens, water, p + Vector3.down * 0.005f * sc[i], Quaternion.identity, new Vector3(0.23f * sc[i], 0.008f, 0.23f * sc[i]));
                var dew = Prim("Dew" + i, PrimitiveType.Sphere, parent, p + new Vector3(0.06f * sc[i], 0.012f * sc[i], 0.03f * sc[i]), Vector3.one * 0.05f * sc[i], Kit.Mat("M_Crystal") ?? water, false);
                var glint = dew.AddComponent<GemSparkle>(); glint.baseLevel = 0.7f; glint.flare = 1.5f;   // the dewdrop catches the light now and then
            }
        }

        /// <summary>Dew-seed source, two looks: teal rosettes and their pups in a bed of grit ringed by half-buried stones (this), or a mossy
        /// boulder with rosettes in its crevices and round its foot by a little dew pool (DewBoulder).</summary>
        public static void SucculentPatch(Transform parent, Vector3 pos, Material fruit, Mesh fruitMesh, System.Random rnd)
        {
            EnsureMaterials();
            if (SecondLook(pos, 5106)) { DewBoulder(parent, pos, fruit, fruitMesh, rnd); return; }
            var pm = new PatchMesh(parent, pos, "Succulents");
            PatchGround(pm, parent, pos, 1.9f, rnd, 4);
            var grit = Overgrowth.ColourMat(Overgrowth.H(Theme == LevelTheme.Snow ? "D9D6CC" : "B4AA8C"));
            pm.Add(Drape(Mound(1.3f, 0.12f, rnd.Next(), 20), pos, Quaternion.identity), grit, pos, Quaternion.identity);
            var at = new List<Vector3>(); var sc = new List<float>();
            float[] big = { 3.0f, 2.1f, 1.7f, 1.3f };
            for (int i = 0; i < big.Length; i++) { float a = i * 2.2f + (float)rnd.NextDouble() * 0.6f, d = i == 0 ? 0f : 0.95f + (float)rnd.NextDouble() * 0.2f; at.Add(pos + new Vector3(Mathf.Cos(a) * d, 0f, Mathf.Sin(a) * d)); sc.Add(big[i]); }
            for (int i = 0; i < 6; i++) { float a = (float)rnd.NextDouble() * 6.28f, d = 0.6f + (float)rnd.NextDouble() * 0.8f; at.Add(pos + new Vector3(Mathf.Cos(a) * d, -0.04f, Mathf.Sin(a) * d)); sc.Add(0.45f + 0.35f * (float)rnd.NextDouble()); }   // pups
            for (int i = 0; i < at.Count; i++) at[i] = Snap(at[i]);
            Rosettes(parent, pm, at.ToArray(), sc.ToArray(), fruitMesh, fruit, rnd);
            for (int i = 0; i < 6; i++) { float a = i * 1.05f + (float)rnd.NextDouble() * 0.6f, d = 1.45f + (float)rnd.NextDouble() * 0.35f; Stone(pm, pos + new Vector3(Mathf.Cos(a) * d, -0.05f, Mathf.Sin(a) * d), 0.35f + 0.3f * (float)rnd.NextDouble(), 0.22f + 0.15f * (float)rnd.NextDouble(), rnd); }
            for (int i = 0; i < 14; i++) { float a = (float)rnd.NextDouble() * 6.28f, d = 0.3f + (float)rnd.NextDouble() * 1.1f; Stone(pm, pos + new Vector3(Mathf.Cos(a) * d, 0.06f, Mathf.Sin(a) * d), 0.06f + 0.06f * (float)rnd.NextDouble(), 0.04f, rnd); }   // grit pebbles
            pm.Emit();
        }

        /// <summary>Dew-seed source, second look: a mossy boulder (solid) to one side, two rosettes in the hollows on top, more at its foot round a
        /// small dew pool, loose stones; the seeds drop on the open side.</summary>
        static void DewBoulder(Transform parent, Vector3 pos, Material fruit, Mesh fruitMesh, System.Random rnd)
        {
            var pm = new PatchMesh(parent, pos, "DewBoulder");
            PatchGround(pm, parent, pos, 2.0f, rnd, 5);
            float a0 = (float)rnd.NextDouble() * 6.28f; var o = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)); var c = Snap(pos + o * 1.95f);
            // the boulder: its own object so it can carry the collider
            var rock = new GameObject("Boulder"); rock.transform.SetParent(parent, true); rock.transform.position = c + Vector3.up * 0.32f;
            rock.transform.rotation = Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f); rock.transform.localScale = new Vector3(1.7f, 1.15f, 1.4f) * 0.62f;
            rock.AddComponent<MeshFilter>().sharedMesh = SoftRock(rnd.Next(8)); rock.AddComponent<MeshRenderer>().sharedMaterial = OrganicProps.RockMat();
            var col = rock.AddComponent<SphereCollider>(); col.radius = 0.72f;
            int gl = LayerMask.NameToLayer(Layers.GroundName); if (gl >= 0) rock.layer = gl;
            float topY = 0.32f + 1.15f * 0.62f * 0.8f;
            pm.Add(SoftRock(rnd.Next(8)), MossMat(false), c + Vector3.up * (topY - 0.08f) + o * 0.1f, Quaternion.Euler(0f, a0 * 57f, 0f), new Vector3(0.9f, 0.18f, 0.7f) * 0.62f);
            pm.Add(SoftRock(rnd.Next(8)), MossMat(true), c + Vector3.up * 0.25f - o * 0.6f, Quaternion.Euler(0f, a0 * 57f + 90f, 15f), new Vector3(0.6f, 0.3f, 0.5f) * 0.62f);
            Stone(pm, c + new Vector3(Mathf.Cos(a0 + 1.4f), 0f, Mathf.Sin(a0 + 1.4f)) * 1.1f, 0.7f, 0.5f, rnd);
            Stone(pm, c + new Vector3(Mathf.Cos(a0 - 1.3f), 0f, Mathf.Sin(a0 - 1.3f)) * 1.0f, 0.45f, 0.32f, rnd);
            // the dew pool on the open side of the boulder
            var water = Kit.Mat("M_Water"); var pc = Snap(pos + new Vector3(Mathf.Cos(a0 + 0.9f), 0f, Mathf.Sin(a0 + 0.9f)) * 0.9f);
            if (water != null) pm.Add(Mound(0.45f, 0.03f, rnd.Next(), 16), water, pc + Vector3.up * 0.06f, Quaternion.identity);
            for (int i = 0; i < 6; i++) { float a = i * 1.05f; Stone(pm, pc + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.5f, 0.16f, 0.1f, rnd); }
            var at = new List<Vector3> { c + Vector3.up * (topY - 0.12f) - o * 0.15f + Vector3.Cross(o, Vector3.up) * 0.25f, c + Vector3.up * (topY - 0.2f) + Vector3.Cross(o, Vector3.up) * -0.3f };
            var sc = new List<float> { 1.5f, 1.0f };
            for (int i = 0; i < 5; i++) { float a = a0 + Mathf.PI + (i - 2) * 0.55f; float d = i % 2 == 0 ? 1.0f : 1.4f; at.Add(Snap(c + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * d)); sc.Add(i == 2 ? 2.4f : 1.2f + 0.4f * (i % 2)); }
            for (int i = 0; i < 4; i++) { float a = a0 + Mathf.PI + (float)rnd.NextDouble() * 2.4f - 1.2f, d = 0.75f + 0.8f * (float)rnd.NextDouble(); at.Add(Snap(c + new Vector3(Mathf.Cos(a), -0.04f, Mathf.Sin(a)) * d)); sc.Add(0.5f + 0.3f * (float)rnd.NextDouble()); }
            Rosettes(parent, pm, at.ToArray(), sc.ToArray(), fruitMesh, fruit, rnd);
            pm.Emit();
        }

        // ------------------------------------------------------------------ heart seed
        /// <summary>Heart-seed source (the round-trip goal island), two looks: a cup of pale strands braided into a short stem like a seedling of the
        /// Heart Tree, with blossoms, the hearts resting in it (this), or a ring of blossom shrubs with hearts hanging on short stems (HeartShrubs).</summary>
        public static void HeartPatch(Transform parent, Vector3 pos, Material fruit, Mesh fruitMesh, System.Random rnd)
        {
            EnsureMaterials();
            if (SecondLook(pos, 5107)) { HeartShrubs(parent, pos, fruit, fruitMesh, rnd); return; }
            var pm = new PatchMesh(parent, pos, "HeartCradle"); int sides = Sides(7);
            var pale = Overgrowth.ColourMat(Overgrowth.H("E9E2D2")); var sage = Overgrowth.ColourMat(Overgrowth.H("A9C29A"));
            PatchGround(pm, parent, pos, 1.7f, rnd, 4);
            float ph = (float)rnd.NextDouble() * 6.28f; const int N = 8;
            var petal = LeafMesh.Build(0.16f, 0.1f, 0.02f, 0.03f, 6); var leaf = LeafMesh.Build(0.22f, 0.1f, 0.03f, 0.03f, 6);
            for (int s = 0; s < N; s++)
            {
                // each strand runs in from a root out on the moss, braids with the others into a short stem and opens again into a cup
                // that holds the hearts (a wine glass of pale strands, like a seedling of the Heart Tree)
                float a = ph + s * 6.283f / N, turn = s % 2 == 0 ? 1f : -1f; var pts = new List<Vector3>();
                for (int k = 0; k <= 18; k++)
                {
                    float q = k / 18f, y = -0.05f + 1.05f * q;
                    float r = q < 0.45f ? Mathf.Lerp(1.05f, 0.1f, Mathf.Sqrt(q / 0.45f)) : q < 0.62f ? 0.1f : Mathf.Lerp(0.1f, 0.52f, Mathf.Pow((q - 0.62f) / 0.38f, 0.7f));
                    if (q < 0.3f) y = -0.05f + 0.25f * q;   // the roots lie on the ground first
                    else y = 0.025f + (q - 0.3f) / 0.7f * 1.0f;
                    float aa = a + turn * 2.4f * q;
                    var sp = pos + new Vector3(Mathf.Cos(aa) * r, y, Mathf.Sin(aa) * r); pts.Add(q < 0.3f ? Snap(sp) : sp);
                }
                pm.Add(BarkTube(pts, q => Mathf.Lerp(0.065f, 0.022f, q), sides), pale);
                for (int k = 13; k <= 17; k += 2) Blade(pm, leaf, sage, pts[k], new Vector3(pts[k].x - pos.x, 0.5f, pts[k].z - pos.z), 0.22f, 20f * turn);
                var tip = pts[18]; var dir = (tip - pts[17]).normalized;
                if (s % 2 == 0) for (int pt = 0; pt < 5; pt++) { float pa = pt * 1.257f; Blade(pm, petal, pt % 2 == 0 ? _white : _pink, tip, Quaternion.FromToRotation(Vector3.up, dir) * new Vector3(Mathf.Cos(pa), 0.5f, Mathf.Sin(pa)), 0.16f); }
            }
            // the hearts rest in the cup on a nest of moss
            pm.Add(ShapeMeshes.Ellipsoid(0.36f, 0.08f, 14, 5), MossMat(true), pos + Vector3.up * 0.86f, Quaternion.identity);
            for (int f = 0; f < 3; f++)
            {
                float a = ph + f * 2.094f; var p = pos + new Vector3(Mathf.Cos(a) * 0.16f, 1.02f + 0.04f * f, Mathf.Sin(a) * 0.16f);
                if (fruitMesh != null) Fruit(parent, "Fruit" + f, p, 0.9f, fruitMesh, fruit, Quaternion.Euler(((float)rnd.NextDouble() - 0.5f) * 20f, a * Mathf.Rad2Deg, 0f));
                else Prim("Fruit" + f, PrimitiveType.Sphere, parent, p, Vector3.one * 0.28f, fruit, false);
            }
            pm.Emit();
        }

        /// <summary>Heart-seed source, second look: four low shrubs in a ring (the imported trees' leaf cards) dotted with pink and white blossoms, each with two
        /// hearts on short arching stems, white petals fallen on the moss.</summary>
        static void HeartShrubs(Transform parent, Vector3 pos, Material fruit, Mesh fruitMesh, System.Random rnd)
        {
            var pm = new PatchMesh(parent, pos, "HeartShrubs"); int sides = Sides(6); var stem = Overgrowth.ColourMat(Overgrowth.H("7A9A5A"));
            PatchGround(pm, parent, pos, 2.0f, rnd, 4);
            float ph = (float)rnd.NextDouble() * 6.28f; int fi = 0; var bloom = LeafMesh.Build(0.13f, 0.09f, 0.015f, 0.02f, 6);
            for (int b = 0; b < 4; b++)
            {
                float a = ph + b * 1.571f + ((float)rnd.NextDouble() - 0.5f) * 0.4f; var o = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)); var c = Snap(pos + o * 1.85f);
                for (int t = 0; t < 4; t++)   // a few woody stems under the crown
                {
                    float ta = t * 1.571f + a; var tt = new Vector3(Mathf.Cos(ta), 0f, Mathf.Sin(ta));
                    pm.Add(BarkTube(new[] { c + Vector3.down * 0.05f, c + tt * 0.12f + Vector3.up * 0.35f, c + tt * 0.3f + Vector3.up * 0.65f }, q => 0.04f * (1f - 0.6f * q), sides), Bark());
                }
                var crown = LeafCrown(parent, c + Vector3.up * 0.8f, 0.75f, 0.75f, b % 2 == 0 ? Color.white : new Color(0.85f, 1f, 0.8f), rnd, QualityTier.Lite ? 18 : 30);
                if (crown == null) Prim("Crown" + b, PrimitiveType.Sphere, parent, c + Vector3.up * 0.8f, new Vector3(1.4f, 1.0f, 1.4f), Mat("M_Foliage"), false);
                for (int fl = 0; fl < 7; fl++)   // blossoms dotted over the crown
                {
                    var d = new Vector3((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() * 0.8f, (float)rnd.NextDouble() - 0.5f).normalized;
                    var fc = c + Vector3.up * 0.8f + Vector3.Scale(d, new Vector3(0.62f, 0.5f, 0.62f));
                    for (int pt = 0; pt < 5; pt++) { float pa = pt * 1.257f; Blade(pm, bloom, fl % 3 == 0 ? _white : _pink, fc, Quaternion.FromToRotation(Vector3.up, d) * new Vector3(Mathf.Cos(pa), 0.3f, Mathf.Sin(pa)), 0.13f); }
                    pm.Add(ShapeMeshes.Ellipsoid(0.03f, 0.025f, 6, 4), _yellow, fc + d * 0.02f, Quaternion.identity);
                }
                for (int h = 0; h < 2; h++)
                {
                    float ha = a + Mathf.PI + (h == 0 ? 0.5f : -0.5f); var hd = new Vector3(Mathf.Cos(ha), 0f, Mathf.Sin(ha));
                    var from = c + Vector3.up * 0.7f + hd * 0.4f; var to = from + hd * 0.4f + Vector3.down * 0.12f;
                    pm.Add(BarkTube(new[] { from, from + hd * 0.25f + Vector3.up * 0.1f, to }, q => 0.018f, 5), stem);
                    var p = to + Vector3.down * 0.16f;
                    if (fruitMesh != null) Fruit(parent, "Fruit" + fi++, p, 0.8f, fruitMesh, fruit, Quaternion.Euler(0f, ha * Mathf.Rad2Deg, 180f + ((float)rnd.NextDouble() - 0.5f) * 20f));
                    else Prim("Fruit" + fi++, PrimitiveType.Sphere, parent, p, Vector3.one * 0.26f, fruit, false);
                }
            }
            var petal = LeafMesh.Build(0.1f, 0.07f, 0.005f, 0.01f, 5);
            for (int k = 0; k < 18; k++) { float a = (float)rnd.NextDouble() * 6.28f, d = 0.4f + (float)rnd.NextDouble() * 1.9f; Blade(pm, petal, k % 3 == 0 ? _pink : _white, Snap(pos + new Vector3(Mathf.Cos(a) * d, 0.1f - d * 0.03f, Mathf.Sin(a) * d)), new Vector3(Mathf.Cos(a * 5f), 0f, Mathf.Sin(a * 5f)), 0.1f); }
            pm.Emit();
        }
    }
}
