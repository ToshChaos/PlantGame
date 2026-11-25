using System.Collections.Generic;
using UnityEngine;
using PlantGame.Core;

namespace PlantGame.World
{
    /// <summary>
    /// Builds the five goal looks from procedural meshes (ShapeMeshes): a marble flag shrine with a waving pennant, a golden fruit in a leafy
    /// bush on a rune pedestal, an overgrown marble gate with sliding doors and a portal, a stone-ringed campfire with log seats, and the
    /// Heart Tree: an ancient pale tree woven from six strands round a hollow heart chamber, bare until the Heart wakes it.
    /// White marble, rune gold, glow cyan and green foliage, like the arch ruins and the plants.
    /// </summary>
    public static class GoalBuilder
    {
        static Material _portalMat, _emberMat;

        /// <summary>World radius of a goal's base (pedestal, plinth, arch steps, benches): WorldGenerator flattens the terrain under it.</summary>
        /// <summary>How far the Heart Tree's woken crown reaches from its trunk (measured 4.0-4.33 m over many builds): scenery trees keep their canopies outside it.</summary>
        public const float HeartCrownReach = 4.4f;
        public static float Footprint(GoalKind kind) => kind == GoalKind.Fruit ? 1.95f : kind == GoalKind.Gate ? 3.2f : kind == GoalKind.Fire ? 3.0f : kind == GoalKind.HeartTree ? 3.3f : 1.45f;

        public static GoalFlag Build(Transform parent, Vector3 pos, GoalKind kind)
        {
            var stone = Kit.Mat("M_Stone"); var marble = Kit.Mat("M_Marble") ?? stone; var gold = Kit.Mat("M_RuneGold"); var crystal = Kit.Mat("M_Crystal");
            var bark = Kit.Mat("M_Bark"); var leaf = Scenery.Mat("M_FoliageLight"); var leaf2 = Scenery.Mat("M_Foliage");
            var root = new GameObject("Goal_" + kind); root.transform.SetParent(parent, true); root.transform.position = pos;
            var rnd = new System.Random((int)(pos.x * 13f + pos.z * 7f) + (int)kind * 101);

            GameObject Obj(string n, Mesh m, Material mat, Vector3 lp, Vector3 euler, Vector3 sc, Transform under = null)
            {
                var g = ShapeMeshes.Obj(n, m, mat, under != null ? under : root.transform, lp, euler, sc);
                g.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                return g;
            }
            void Col(PrimitiveType t, string n, Vector3 lp, Vector3 sc)   // invisible collider on the Ground layer
            {
                var g = GameObject.CreatePrimitive(t); g.name = n; g.transform.SetParent(root.transform, false);
                g.transform.localPosition = lp; g.transform.localScale = sc; Object.DestroyImmediate(g.GetComponent<MeshRenderer>());
                Object.DestroyImmediate(g.GetComponent<MeshFilter>());
                int gl = LayerMask.NameToLayer(Layers.GroundName); if (gl >= 0) g.layer = gl;
            }
            // a leaf blade starting at `from`, pointing along `dir`
            void Blade(Transform under, Vector3 from, Vector3 dir, float len, Material mat)
            {
                dir = dir.normalized;
                var g = ShapeMeshes.Obj("Blade", LeafMesh.Build(len, len * 0.3f, len * 0.1f, 0.03f, 8), mat, under, from + dir * len * 0.5f, Vector3.zero, Vector3.one);
                g.transform.localRotation = Quaternion.FromToRotation(Vector3.right, dir);
            }
            // a ring of grass blades and a few blossoms round `centre`
            void Tuft(Vector3 centre, int count, float radius, float len)
            {
                for (int i = 0; i < count; i++)
                {
                    float a = (float)rnd.NextDouble() * 6.283f, d = radius * (0.6f + 0.4f * (float)rnd.NextDouble());
                    var p = centre + new Vector3(Mathf.Cos(a) * d, 0f, Mathf.Sin(a) * d);
                    Blade(root.transform, p, new Vector3(Mathf.Cos(a) * 0.35f, 1f, Mathf.Sin(a) * 0.35f), len * (0.7f + 0.6f * (float)rnd.NextDouble()), i % 2 == 0 ? leaf : leaf2);
                }
            }
            Mesh petalMesh = null, eyeMesh = null;   // shared by every blossom (built on first use)
            void Blossom(Vector3 p, Material petals, Transform under = null)
            {
                petalMesh ??= ShapeMeshes.Ellipsoid(0.07f, 0.02f, 8, 5); eyeMesh ??= ShapeMeshes.Ellipsoid(0.04f, 0.035f, 8, 6);
                for (int i = 0; i < 6; i++)
                {
                    float a = i * 1.047f;
                    Obj("Petal", petalMesh, petals, p + new Vector3(Mathf.Cos(a) * 0.09f, 0f, Mathf.Sin(a) * 0.09f), new Vector3(0, -a * Mathf.Rad2Deg, 0), new Vector3(1.4f, 1f, 0.7f), under);
                }
                Obj("BlossomEye", eyeMesh, gold, p + Vector3.up * 0.01f, Vector3.zero, Vector3.one, under);
            }
            var steppedBase = new List<Vector2>();
            void Tier(float r, float y) => steppedBase.Add(new Vector2(r, y));

            var trigger = root.AddComponent<SphereCollider>();
            trigger.isTrigger = true; trigger.center = new Vector3(0, 1.2f, 0); trigger.radius = 1.8f;
            int il = LayerMask.NameToLayer(Layers.InteractableName);
            if (il >= 0) root.layer = il;
            var goal = root.AddComponent<GoalFlag>(); goal.kind = kind;
            var white = Kit.Mat("M_FlowerWhite") ?? marble; var yellow = Kit.Mat("M_FlowerYellow") ?? gold;

            switch (kind)
            {
                case GoalKind.Fruit:
                {
                    // rune pedestal: stepped marble disc, a gold rim and rune studs
                    const float pb = 0.8f;   // pedestal size (the bush on top sinks into it, so it needs no shift)
                    foreach (var pt in new[] { (0.001f, 0f), (2.4f, 0f), (2.4f, 0.14f), (2.2f, 0.18f), (2.2f, 0.34f), (1.95f, 0.38f), (1.95f, 0.55f), (1.7f, 0.6f), (0.001f, 0.6f) }) Tier(pt.Item1 * pb, pt.Item2 * pb);
                    Obj("Pedestal", ShapeMeshes.Lathe(steppedBase, 40, true, null, "Pedestal"), marble, Vector3.zero, Vector3.zero, Vector3.one);
                    Col(PrimitiveType.Cylinder, "PedestalCol", new Vector3(0, 0.3f * pb, 0), new Vector3(4.8f * pb, 0.3f * pb, 4.8f * pb));
                    Obj("PedestalRim", ShapeMeshes.Torus(2.22f, 0.05f, 48, 8), gold, new Vector3(0, 0.36f * pb, 0), Vector3.zero, Vector3.one * pb);
                    var studMesh = ShapeMeshes.Ellipsoid(0.11f, 0.06f, 10, 6);
                    for (int i = 0; i < 12; i++)
                    {
                        float a = i * Mathf.PI * 2f / 12f;
                        Obj("RuneStud", studMesh, gold, new Vector3(Mathf.Cos(a) * 2.08f, 0.4f, Mathf.Sin(a) * 2.08f) * pb, Vector3.zero, Vector3.one * pb);
                    }
                    // the bush: heaped foliage blobs, leaf blades sticking out, blossoms and berries
                    Obj("Bush", ShapeMeshes.Ellipsoid(1.35f, 0.85f, 18, 12), leaf2, new Vector3(0, 1.0f, 0), Vector3.zero, Vector3.one);
                    var lobeMesh = ShapeMeshes.Ellipsoid(0.85f, 0.6f, 14, 9);
                    for (int i = 0; i < 6; i++)
                    {
                        float a = i * 1.047f + 0.3f;
                        Obj("BushLobe" + i, lobeMesh, i % 2 == 0 ? leaf : leaf2, new Vector3(Mathf.Cos(a) * 1.15f, 0.85f + 0.1f * (i % 3), Mathf.Sin(a) * 1.15f), Vector3.zero, Vector3.one);
                    }
                    var topMesh = ShapeMeshes.Ellipsoid(0.7f, 0.5f, 14, 9);
                    for (int i = 0; i < 4; i++)
                    {
                        float a = i * 1.57f + 0.8f;
                        Obj("BushTop" + i, topMesh, i % 2 == 0 ? leaf2 : leaf, new Vector3(Mathf.Cos(a) * 0.65f, 1.4f, Mathf.Sin(a) * 0.65f), Vector3.zero, Vector3.one);
                    }
                    for (int i = 0; i < 26; i++)
                    {
                        float a = (float)rnd.NextDouble() * 6.283f, h = 0.7f + 0.9f * (float)rnd.NextDouble(), rr = 1.0f + 0.5f * (1.4f - h) / 1.4f;
                        Blade(root.transform, new Vector3(Mathf.Cos(a) * rr * 0.8f, h, Mathf.Sin(a) * rr * 0.8f), new Vector3(Mathf.Cos(a), 0.45f - 0.6f * (h - 0.7f), Mathf.Sin(a)), 0.55f + 0.3f * (float)rnd.NextDouble(), i % 2 == 0 ? leaf : leaf2);
                    }
                    var berryMesh = ShapeMeshes.Ellipsoid(0.085f, 0.085f, 10, 7);
                    for (int i = 0; i < 7; i++)
                    {
                        float a = i * 0.9f + 0.2f, rr = 1.55f - 0.1f * (i % 3);
                        if (i % 2 == 0) Blossom(new Vector3(Mathf.Cos(a) * rr, 0.95f + 0.1f * (i % 3), Mathf.Sin(a) * rr), i % 4 == 0 ? yellow : white);
                        else Obj("Berry", berryMesh, gold, new Vector3(Mathf.Cos(a) * rr, 0.95f, Mathf.Sin(a) * rr), Vector3.zero, Vector3.one);
                    }
                    Tuft(Vector3.zero, 16, 2.1f, 0.5f);
                    // the golden fruit with stem, calyx leaves and a ring of motes
                    var fruit = Obj("GoldenFruit", FruitMesh(), Kit.Mat("M_GoldFruit") ?? gold, new Vector3(0, 2.1f, 0), Vector3.zero, Vector3.one);
                    var stem = new List<Vector3>(); for (int i = 0; i <= 6; i++) { float s = i / 6f; stem.Add(new Vector3(0.1f * s * s, 0.36f + 0.3f * s, 0f)); }
                    Obj("Stem", ShapeMeshes.Tube(stem, s => 0.035f - 0.015f * s, 6), bark, Vector3.zero, Vector3.zero, Vector3.one, fruit.transform);
                    Blade(fruit.transform, new Vector3(0.06f, 0.5f, 0f), new Vector3(1f, 0.3f, 0.2f), 0.4f, leaf);
                    for (int i = 0; i < 5; i++) { float a = i * 1.257f; Blade(fruit.transform, new Vector3(Mathf.Cos(a) * 0.05f, 0.37f, Mathf.Sin(a) * 0.05f), new Vector3(Mathf.Cos(a), 0.15f, Mathf.Sin(a)), 0.2f, leaf2); }
                    var moteMesh = ShapeMeshes.Ellipsoid(0.04f, 0.04f, 8, 5);
                    for (int i = 0; i < 8; i++)
                    {
                        float a = i * 0.785f;
                        Obj("Mote", moteMesh, crystal, new Vector3(Mathf.Cos(a) * 0.85f, 2.1f + 0.18f * Mathf.Sin(a * 3f), Mathf.Sin(a) * 0.85f), Vector3.zero, Vector3.one);
                    }
                    goal.cloth = fruit.transform; goal.raiseHeight = 1.2f; goal.raiseSeconds = 2.2f;
                    var lg = new GameObject("FruitGlow"); lg.transform.SetParent(fruit.transform, false);
                    var l = lg.AddComponent<Light>(); l.type = LightType.Point; l.color = new Color(1f, 0.8f, 0.35f); l.range = 7f; l.intensity = 1.6f;
                    break;
                }
                case GoalKind.Gate:
                {
                    // the temple arch of the islands (marble pillars, stone ring, steps, gold ring), closed by two round doors that
                    // slide apart on use and reveal a blue translucent portal
                    Scenery.Arch(root.transform, pos, Quaternion.identity, true);
                    const float hw = 1.45f;   // half width of the straight part of the clear opening (see ShapeMeshes.OpeningHalf)
                    var doors = new GameObject[2];
                    var doorStud = ShapeMeshes.Ellipsoid(0.07f, 0.04f, 10, 6); var sealRing = ShapeMeshes.Torus(0.28f, 0.04f, 32, 8); var sealGem = ShapeMeshes.Ellipsoid(0.17f, 0.17f, 14, 9);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        bool left = s < 0;
                        var door = new GameObject(left ? "DoorLeft" : "DoorRight"); door.transform.SetParent(root.transform, false); door.transform.localPosition = new Vector3(hw * s, -Scenery.ArchSink, 0.12f);   // hinge at the outer edge, in front of the portal
                        var hinge = new GameObject("Leaf"); hinge.transform.SetParent(door.transform, false); hinge.transform.localPosition = new Vector3(-hw * s, 0, 0);
                        Obj("Slab", ShapeMeshes.OpeningSlab(left, 0.16f), stone, Vector3.zero, Vector3.zero, Vector3.one, hinge.transform);
                        Obj("Rim", ShapeMeshes.Tube(ShapeMeshes.OpeningTrim(-0.06f, 0.09f, true, left), q => 0.03f, 6), gold, Vector3.zero, Vector3.zero, Vector3.one, hinge.transform);
                        Obj("Seam", ShapeMeshes.Tube(new List<Vector3> { new Vector3(0, 0.1f, 0.09f), new Vector3(0, 2.3f, 0.09f), new Vector3(0, 4.1f, 0.09f) }, q => 0.04f, 6), gold, Vector3.zero, Vector3.zero, Vector3.one, hinge.transform);
                        for (int r = 0; r < 3; r++)   // gold bands across the leaf
                            Obj("Band", ShapeMeshes.Tube(new List<Vector3> { new Vector3(0, 0.9f + r * 1.0f, 0.09f), new Vector3(0.7f * s, 0.9f + r * 1.0f, 0.09f), new Vector3(1.38f * s, 0.9f + r * 1.0f, 0.09f) }, q => 0.025f, 6), gold, Vector3.zero, Vector3.zero, Vector3.one, hinge.transform);
                        for (int r = 0; r < 4; r++)
                            Obj("Stud", doorStud, gold, new Vector3(0.7f * s, 0.9f + (r < 3 ? r * 1.0f : 3.0f) + (r == 3 ? 0.0f : 0f), 0.1f), new Vector3(90, 0, 0), Vector3.one, hinge.transform);
                        Obj("SealRing", sealRing, gold, new Vector3(0.5f * s, 2.0f, 0.11f), new Vector3(90, 0, 0), Vector3.one, hinge.transform);
                        Obj("SealGem", sealGem, crystal, new Vector3(0.5f * s, 2.0f, 0.12f), new Vector3(90, 0, 0), new Vector3(1f, 0.5f, 1f), hinge.transform);
                        {   // the back of the leaf carries the same gold seam, bands, studs and seal (it was bare grey stone)
                            Obj("SeamBack", ShapeMeshes.Tube(new List<Vector3> { new Vector3(0, 0.1f, -0.09f), new Vector3(0, 2.3f, -0.09f), new Vector3(0, 4.1f, -0.09f) }, q => 0.04f, 6), gold, Vector3.zero, Vector3.zero, Vector3.one, hinge.transform);
                            for (int r = 0; r < 3; r++)
                                Obj("BandBack", ShapeMeshes.Tube(new List<Vector3> { new Vector3(0, 0.9f + r * 1.0f, -0.09f), new Vector3(0.7f * s, 0.9f + r * 1.0f, -0.09f), new Vector3(1.38f * s, 0.9f + r * 1.0f, -0.09f) }, q => 0.025f, 6), gold, Vector3.zero, Vector3.zero, Vector3.one, hinge.transform);
                            for (int r = 0; r < 4; r++)
                                Obj("StudBack", doorStud, gold, new Vector3(0.7f * s, 0.9f + (r < 3 ? r * 1.0f : 3.0f), -0.1f), new Vector3(90, 0, 0), Vector3.one, hinge.transform);
                            Obj("SealRingBack", sealRing, gold, new Vector3(0.5f * s, 2.0f, -0.11f), new Vector3(90, 0, 0), Vector3.one, hinge.transform);
                            Obj("SealGemBack", sealGem, crystal, new Vector3(0.5f * s, 2.0f, -0.12f), new Vector3(90, 0, 0), new Vector3(1f, 0.5f, 1f), hinge.transform);
                            Obj("RimBack", ShapeMeshes.Tube(ShapeMeshes.OpeningTrim(-0.06f, -0.09f, true, left), q => 0.03f, 6), gold, Vector3.zero, Vector3.zero, Vector3.one, hinge.transform);
                        }
                        doors[left ? 0 : 1] = door;
                    }
                    var portal = Obj("Portal", ShapeMeshes.OpeningPanel(), PortalMat(), new Vector3(0, -Scenery.ArchSink, 0.0f), Vector3.zero, Vector3.one);
                    portal.SetActive(false);
                    for (int s = -1; s <= 1; s += 2)   // glowing crystals and moss at the foot of the pillars
                    {
                        for (int i = 0; i < 3; i++)
                            Obj("Crystal", DebrisMeshes.Crystal(i + (s > 0 ? 3 : 0)), crystal, new Vector3(s * (3.3f + 0.3f * i), 0f, 0.4f + 0.5f * i), new Vector3(0, i * 70f, (i - 1) * 8f), Vector3.one * (0.55f - 0.1f * i));
                        Tuft(new Vector3(s * 2.8f, 0.05f, 0.9f), 10, 0.9f, 0.45f);
                    }
                    goal.doorLeft = doors[0].transform; goal.doorRight = doors[1].transform; goal.doorSwingDegrees = 95f; goal.enableOnUse = portal; goal.raiseSeconds = 2.4f;
                    trigger.radius = 2.6f;
                    break;
                }
                case GoalKind.HeartTree:
                {
                    BuildHeartTree(root.transform, goal, rnd, Obj, Col, Blade, Blossom, Tuft, marble, gold, crystal, leaf, leaf2, white);
                    trigger.center = new Vector3(0, 1.2f, 0); trigger.radius = 3.4f;
                    break;
                }
                case GoalKind.Fire:
                {
                    // ring of stones, a second loose ring, moss and grass
                    for (int i = 0; i < 14; i++)
                    {
                        float a = i * Mathf.PI * 2f / 14f + 0.1f * (float)rnd.NextDouble(), s = 0.34f + 0.12f * (float)rnd.NextDouble();
                        Obj("Stone" + i, DebrisMeshes.Rock(rnd.Next(8)), stone, new Vector3(Mathf.Cos(a) * 1.2f, 0.12f, Mathf.Sin(a) * 1.2f), new Vector3(0, (float)rnd.NextDouble() * 360f, 0), new Vector3(s * 1.1f, s * 0.8f, s));
                    }
                    for (int i = 0; i < 7; i++)
                    {
                        float a = i * 0.9f + 0.4f, d = 1.75f + 0.25f * (float)rnd.NextDouble(), s = 0.2f + 0.1f * (float)rnd.NextDouble();
                        Obj("OuterStone" + i, DebrisMeshes.Rock(rnd.Next(8)), stone, new Vector3(Mathf.Cos(a) * d, 0.06f, Mathf.Sin(a) * d), new Vector3(0, (float)rnd.NextDouble() * 360f, 0), Vector3.one * s);
                    }
                    Tuft(Vector3.zero, 14, 2.4f, 0.4f);
                    var ash = new List<Vector2> { new Vector2(0.001f, 0.02f), new Vector2(1.0f, 0.03f), new Vector2(1.05f, 0.08f), new Vector2(0.8f, 0.1f), new Vector2(0.5f, 0.07f), new Vector2(0.001f, 0.06f) };
                    Obj("Ash", ShapeMeshes.Lathe(ash, 28, false, (ang, p) => 1f + 0.06f * Mathf.Sin(ang * 5f), "Ash"), Kit.Mat("M_PlayerDark"), Vector3.zero, Vector3.zero, Vector3.one);
                    Col(PrimitiveType.Cylinder, "AshCol", new Vector3(0, 0.03f, 0), new Vector3(2.0f, 0.03f, 2.0f));
                    GameObject LogAt(string n, Vector3 from, Vector3 to, float r, float len)
                    {
                        var prof = new List<Vector2> { new Vector2(0.001f, -len / 2), new Vector2(r * 0.8f, -len / 2), new Vector2(r, -len / 2 + 0.04f), new Vector2(r * 1.05f, -len * 0.25f), new Vector2(r, len * 0.25f), new Vector2(r * 0.95f, len / 2 - 0.04f), new Vector2(r * 0.78f, len / 2), new Vector2(0.001f, len / 2) };
                        var g = Obj(n, ShapeMeshes.Lathe(prof, 14, false, (ang, p) => 1f + 0.07f * Mathf.Cos(ang * 7f), "Log"), bark, (from + to) * 0.5f, Vector3.zero, Vector3.one);
                        g.transform.localRotation = Quaternion.FromToRotation(Vector3.up, (to - from).normalized);
                        return g;
                    }
                    for (int i = 0; i < 6; i++)   // a teepee of logs
                    {
                        float a = i * 1.047f + 0.2f;
                        LogAt("Log" + i, new Vector3(Mathf.Cos(a) * 0.8f, 0.12f, Mathf.Sin(a) * 0.8f), new Vector3(Mathf.Cos(a) * 0.12f, 1.25f, Mathf.Sin(a) * 0.12f), 0.1f, 1.45f);
                    }
                    for (int i = 0; i < 3; i++)   // laid logs
                    {
                        float a = i * 2.1f + 0.7f; var dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                        LogAt("LaidLog" + i, dir * -0.7f + Vector3.up * 0.14f, dir * 0.7f + Vector3.up * 0.14f, 0.12f, 1.4f);
                    }
                    for (int i = 0; i < 3; i++)   // log benches round the fire
                    {
                        float a = i * 2.1f + 1.4f, d = 2.7f; var c = new Vector3(Mathf.Cos(a) * d, 0.26f, Mathf.Sin(a) * d); var tan = new Vector3(-Mathf.Sin(a), 0, Mathf.Cos(a));
                        LogAt("Bench" + i, c - tan * 0.9f, c + tan * 0.9f, 0.26f, 1.8f);
                        Blade(root.transform, c + Vector3.up * 0.2f + tan * 0.3f, tan * 0.2f + Vector3.up, 0.25f, leaf);
                    }
                    var fire = new GameObject("Flames"); fire.transform.SetParent(root.transform, false); fire.transform.localPosition = new Vector3(0, 0.35f, 0);
                    var l = fire.AddComponent<Light>(); l.type = LightType.Point; l.color = new Color(1f, 0.55f, 0.2f); l.range = 12f; l.intensity = 2.5f;
                    for (int i = 0; i < 9; i++)   // glowing embers once lit
                    {
                        float a = i * 0.7f, d = 0.15f + 0.65f * (float)rnd.NextDouble();
                        Obj("Ember" + i, DebrisMeshes.Rock(rnd.Next(8)), EmberMat(), new Vector3(Mathf.Cos(a) * d, -0.2f, Mathf.Sin(a) * d), new Vector3(0, i * 40f, 0), Vector3.one * (0.12f + 0.06f * (float)rnd.NextDouble()), fire.transform);
                    }
                    BuildFlames(fire);
                    fire.SetActive(false);
                    goal.enableOnUse = fire;
                    break;
                }
                default:
                {
                    // tall shrine flag: stepped marble base, brown wooden pole with gold fittings, crystal in a gold cage, big light purple pennant
                    const float pb = 0.7f;   // the marble base is smaller than the rest of the shrine
                    foreach (var pt in new[] { (0.001f, 0f), (2.9f, 0f), (2.9f, 0.18f), (2.6f, 0.23f), (2.6f, 0.4f), (2.15f, 0.45f), (2.15f, 0.6f), (1.75f, 0.7f), (0.6f, 0.85f), (0.001f, 0.88f) }) Tier(pt.Item1 * pb, pt.Item2 * pb);
                    Obj("Base", ShapeMeshes.Lathe(steppedBase, 44, true, null, "FlagBase"), marble, Vector3.zero, Vector3.zero, Vector3.one);
                    Col(PrimitiveType.Cylinder, "BaseCol", new Vector3(0, 0.4f * pb, 0), new Vector3(5.8f * pb, 0.4f * pb, 5.8f * pb));
                    Obj("BaseRim", ShapeMeshes.Torus(2.68f, 0.05f, 56, 8), gold, new Vector3(0, 0.38f * pb, 0), Vector3.zero, Vector3.one * pb);
                    var flagStud = ShapeMeshes.Ellipsoid(0.12f, 0.065f, 10, 6);
                    for (int i = 0; i < 12; i++)
                    {
                        float a = i * Mathf.PI * 2f / 12f;
                        Obj("RuneStud", flagStud, gold, new Vector3(Mathf.Cos(a) * 2.4f, 0.5f, Mathf.Sin(a) * 2.4f) * pb, Vector3.zero, Vector3.one * pb);
                    }
                    const float foot = 0.85f * pb;   // the pole stands on the base top
                    const float top = 8.4f;
                    var pole = new List<Vector2> { new Vector2(0.001f, foot), new Vector2(0.3f, foot), new Vector2(0.26f, foot + 0.25f), new Vector2(0.2f, foot + 0.4f), new Vector2(0.19f, 3f), new Vector2(0.15f, top), new Vector2(0.001f, top) };
                    Obj("Pole", ShapeMeshes.Lathe(pole, 18, false, (ang, p) => 1f + 0.04f * Mathf.Cos(ang * 5f), "Pole"), bark, Vector3.zero, Vector3.zero, Vector3.one);
                    Obj("Collar", ShapeMeshes.Lathe(new List<Vector2> { new Vector2(0.16f, foot + 0.05f), new Vector2(0.3f, foot + 0.07f), new Vector2(0.24f, foot + 0.4f), new Vector2(0.16f, foot + 0.45f) }, 18, true), gold, Vector3.zero, Vector3.zero, Vector3.one);
                    var bead = ShapeMeshes.Torus(0.14f, 0.04f, 20, 6);
                    foreach (float by in new[] { 2.2f, 4.4f, 6.4f, 8.1f }) Obj("Bead", bead, gold, new Vector3(0, by, 0), Vector3.zero, Vector3.one);
                    Obj("OrbCrystal", ShapeMeshes.Lathe(ShapeMeshes.Blob(0.34f, 0.42f, 14), 20, false, null, "Orb"), crystal, new Vector3(0, top + 0.4f, 0), Vector3.zero, Vector3.one);
                    var cage = ShapeMeshes.Torus(0.42f, 0.026f, 24, 6);
                    for (int i = 0; i < 3; i++) Obj("OrbCage" + i, cage, gold, new Vector3(0, top + 0.4f, 0), new Vector3(90, i * 60f, 90), Vector3.one);
                    Obj("OrbCap", ShapeMeshes.Lathe(new List<Vector2> { new Vector2(0.001f, 0f), new Vector2(0.11f, 0.03f), new Vector2(0.04f, 0.25f), new Vector2(0.001f, 0.38f) }, 12), gold, new Vector3(0, top + 0.82f, 0), Vector3.zero, Vector3.one);
                    for (int i = 0; i < 12; i++)   // ivy spiralling up the pole
                    {
                        float a = i * 1.1f, h = 1.5f + i * 0.3f; var o = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                        Blade(root.transform, o * 0.13f + Vector3.up * h, o + Vector3.down * 0.3f, 0.36f + 0.12f * (i % 3), i % 2 == 0 ? leaf : leaf2);
                    }
                    // the pennant (85 %) starts low, rises to the top on use and waves once raised (FlagWave)
                    var purple = FlagMat();
                    var cloth = new GameObject("Cloth"); cloth.transform.SetParent(root.transform, false); cloth.transform.localPosition = new Vector3(0.12f, 1.7f, 0); cloth.transform.localScale = Vector3.one * 0.85f;
                    Obj("Pennant", ShapeMeshes.Banner(3.4f, 2.0f, 18, 10, 0.2f), purple, Vector3.zero, Vector3.zero, Vector3.one, cloth.transform);
                    Obj("Hem", ShapeMeshes.Tube(new List<Vector3> { new Vector3(0.02f, 2.0f, 0), new Vector3(1.7f, 2.0f, 0.1f), new Vector3(3.4f, 2.0f, 0.2f) }, q => 0.03f, 6), gold, Vector3.zero, Vector3.zero, Vector3.one, cloth.transform);
                    Obj("Hem2", ShapeMeshes.Tube(new List<Vector3> { new Vector3(0.02f, 0f, 0), new Vector3(1.7f, 0f, 0.1f), new Vector3(3.4f, 0f, 0.2f) }, q => 0.03f, 6), gold, Vector3.zero, Vector3.zero, Vector3.one, cloth.transform);
                    for (int side = -1; side <= 1; side += 2)
                        ShapeMeshes.Obj("Emblem", LeafMesh.Build(1.2f, 0.5f, 0.02f, 0.01f, 10), white, cloth.transform, new Vector3(1.3f, 1.0f, 0.06f * side), new Vector3(0, 0, 22f), Vector3.one);
                    var tassel = ShapeMeshes.Ellipsoid(0.07f, 0.14f, 8, 6);
                    for (int i = 0; i < 4; i++) Obj("Tassel", tassel, gold, new Vector3(1.8f + 0.45f * i, -0.1f + 0.03f * i, 0.1f), Vector3.zero, Vector3.one, cloth.transform);
                    goal.cloth = cloth.transform; goal.raiseHeight = 4.8f; goal.raiseSeconds = 2.6f;
                    Tuft(Vector3.zero, 18, 2.8f * pb, 0.55f);
                    for (int i = 0; i < 6; i++) { float a = i * 1.1f + 0.5f; Blossom(new Vector3(Mathf.Cos(a) * 3.05f * pb, 0.08f, Mathf.Sin(a) * 3.05f * pb), i % 2 == 0 ? white : yellow); }
                    // the whole shrine at 70 %, its base edge just under the ground (WorldGenerator flattens a pad for it); the trigger keeps its world size
                    const float flagScale = 0.7f;
                    root.transform.localScale = Vector3.one * flagScale; root.transform.position += Vector3.down * 0.05f;
                    trigger.center = new Vector3(0, 2.1f, 0); trigger.radius = 2.4f / flagScale;
                    break;
                }
            }
            return goal;
        }

        delegate GameObject ObjFn(string n, Mesh m, Material mat, Vector3 lp, Vector3 euler, Vector3 sc, Transform under = null);
        delegate void BlossomFn(Vector3 p, Material petals, Transform under = null);

        /// <summary>
        /// The Heart Tree (about 7 m): six pale strands that spread over the ground as roots (no base: user request),
        /// twist up and bulge apart into a hollow chamber at chest height (the heart floats in a gold cradle there, seen through the gaps),
        /// close again at a waist and fan out into bare branches with a few pale leaves. `Bloom` holds what grows on waking (leaf clusters,
        /// blossoms, glowing hanging pods; GoalFlag scales each child up from nothing), `Awake` what switches on (glowing veins up the
        /// strands, the heart's light, rising motes). The heart starts hidden on round-trip levels (it is the Heart the player brings).
        /// </summary>
        static void BuildHeartTree(Transform root, GoalFlag goal, System.Random rnd, ObjFn Obj, System.Action<PrimitiveType, string, Vector3, Vector3> Col,
                                   System.Action<Transform, Vector3, Vector3, float, Material> Blade, BlossomFn Blossom, System.Action<Vector3, int, float, float> Tuft,
                                   Material marble, Material gold, Material crystal, Material leaf, Material leaf2, Material white)
        {
            var bark = HeartBarkMat();
            var bud = HeartBudMat(leaf);
            // the bark uses the plants' own shader: vertex colour R = height / 7 m (the glyph pulse runs root to crown), G = .34 (vine:
            // _BaseColor, glyph veins), B = 0 (no sway), A = 1 (not a flower)
            Mesh Tint(Mesh m)
            {
                var v = m.vertices; var c = new Color[v.Length];
                for (int i = 0; i < v.Length; i++) c[i] = new Color(Mathf.Clamp01(v[i].y / 7f), 0.34f, 0f, 1f);
                m.colors = c; return m;
            }
            var mist = Kit.Mat("M_FlowerPurple") ?? white;
            const float rootR = 2.7f, plinthH = 0f;   // user request: no base standing out, the roots spread straight over the ground

            const int strands = 6; const float chamberY = 1.95f, top = 4.5f;
            // trunk radius by height: a flare at the roots, a bulging chamber, a waist, then fanning out into the branches
            float Bump(float y, float c, float w) => Mathf.Exp(-(y - c) * (y - c) / (w * w));
            float TrunkR(float y) => 0.5f + 0.47f * Bump(y, chamberY, 0.62f) - 0.12f * Bump(y, 3.35f, 0.45f) + 0.45f * Mathf.Pow(Mathf.Clamp01((y - 3.5f) / (top - 3.5f)), 1.6f) + 0.1f * Bump(y, 0.4f, 0.4f);
            var awake = new GameObject("Awake"); awake.transform.SetParent(root, false);
            var bloom = new GameObject("Bloom"); bloom.transform.SetParent(root, false);
            var tips = new List<Vector3>();
            for (int j = 0; j < strands; j++)
            {
                float a0 = j * Mathf.PI * 2f / strands + 0.15f * (float)(rnd.NextDouble() - 0.5);
                var pts = new List<Vector3>();
                for (int i = 0; i <= 6; i++)   // root: from the ground, hugging it, in to the trunk
                {
                    float s = i / 6f, r = Mathf.Lerp(rootR, 0.66f, s * s * (3f - 2f * s));
                    float y = -0.06f + 0.43f * s * s;   // the tips dip into the flattened pad (Footprint 3.3 m) so none floats
                    float a = a0 - 0.25f * (1f - s);
                    pts.Add(new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r));
                }
                for (int i = 1; i <= 22; i++)   // trunk strand, twisting a third of a turn on the way up
                {
                    float y = Mathf.Lerp(0.5f, top, i / 22f), a = a0 + 0.32f * y, r = TrunkR(y);
                    pts.Add(new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r));
                }
                var tipA = a0 + 0.32f * top;
                var outDir = new Vector3(Mathf.Cos(tipA), 0f, Mathf.Sin(tipA));
                float reach = 1.8f + 0.5f * (float)rnd.NextDouble(), rise = 1.5f + 0.5f * (float)rnd.NextDouble();   // user request: a smaller crown (was 2.3-2.9 out, 1.7-2.3 up)
                var b0 = pts[pts.Count - 1];
                var branch = new List<Vector3>();
                for (int i = 1; i <= 8; i++)   // the strand goes on as a branch: out and up, the tip curling over
                {
                    float s = i / 8f;
                    branch.Add(b0 + outDir * (reach * s) + Vector3.up * (rise * Mathf.Sin(s * 1.9f)) + new Vector3(-outDir.z, 0, outDir.x) * (0.4f * s * s));
                }
                pts.AddRange(branch);
                int nTrunk = 7 + 22;
                // parallel-transported rings (Tube transport): the world-up frame flipped where the strands turn near vertical and drew seams
                Obj("Strand" + j, Tint(ShapeMeshes.Tube(Smooth(pts), q => { float d = q * (pts.Count - 1); return d < 7 ? Mathf.Lerp(0.1f, 0.24f, Mathf.SmoothStep(0f, 1f, d / 7f)) : d < nTrunk ? 0.24f - 0.06f * (d - 7) / 22f : Mathf.Lerp(0.18f, 0.035f, (d - nTrunk) / 8f); }, 9, true)), bark, Vector3.zero, Vector3.zero, Vector3.one);
                // a fork half-way along the branch (it starts thinner than the branch there, so its open first ring stays inside it)
                var f0 = branch[3]; var fDir = (outDir + new Vector3(-outDir.z, 0, outDir.x) * (j % 2 == 0 ? 1.1f : -1.1f)).normalized;
                var fork = new List<Vector3> { f0 };
                for (int i = 1; i <= 5; i++) { float s = i / 5f; fork.Add(f0 + fDir * (1.1f * s) + Vector3.up * (0.75f * Mathf.Sin(s * 1.7f))); }
                Obj("Fork" + j, Tint(ShapeMeshes.Tube(fork, q => Mathf.Lerp(0.07f, 0.03f, q), 6, true)), bark, Vector3.zero, Vector3.zero, Vector3.one);
                tips.Add(branch[branch.Count - 1]); tips.Add(fork[fork.Count - 1]); tips.Add(branch[5]);
                // dormant: two pale leaves at each branch tip (a pale sage copy of the foliage: the shared one read dark green against the bark)
                Blade(root, branch[branch.Count - 1], outDir + Vector3.up * 0.6f, 0.4f, bud);
                Blade(root, fork[fork.Count - 1], fDir + Vector3.up * 0.4f, 0.32f, bud);
            }
            // core: fills the gaps between the strands below and above the chamber; its top is the cradle's floor
            Obj("CoreLow", Tint(ShapeMeshes.Lathe(new List<Vector2> { new Vector2(0.001f, plinthH - 0.1f), new Vector2(0.55f, plinthH - 0.1f), new Vector2(0.46f, 1.15f), new Vector2(0.3f, 1.3f), new Vector2(0.001f, 1.32f) }, 20, false, null, "HeartCoreLow")), bark, Vector3.zero, Vector3.zero, Vector3.one);
            Obj("CoreHigh", Tint(ShapeMeshes.Lathe(new List<Vector2> { new Vector2(0.001f, 2.62f), new Vector2(0.3f, 2.64f), new Vector2(0.4f, 2.85f), new Vector2(0.28f, 3.6f), new Vector2(0.4f, 4.3f), new Vector2(0.001f, 4.4f) }, 20, false, null, "HeartCoreHigh")), bark, Vector3.zero, Vector3.zero, Vector3.one);
            Obj("Cradle", ShapeMeshes.Torus(0.26f, 0.04f, 32, 8), gold, new Vector3(0, 1.36f, 0), Vector3.zero, Vector3.one);
            for (int i = 0; i < 3; i++) Obj("CradleArm" + i, ShapeMeshes.Torus(0.3f, 0.022f, 28, 6), gold, new Vector3(0, chamberY, 0), new Vector3(90f, i * 60f, 0f), Vector3.one);
            Col(PrimitiveType.Capsule, "TrunkCol", new Vector3(0, 2.4f, 0), new Vector3(1.7f, 2.2f, 1.7f));
            // the heart in its cradle: dull while the tree sleeps, glowing and beating once it wakes (HeartBeat)
            var heart = Obj("Heart", ShapeMeshes.Heart(), HeartMat(false), new Vector3(0, chamberY - 0.3f, 0), Vector3.zero, Vector3.one * 1.6f);
            // what wakes: a warm light in the chamber, motes drifting up through the crown
            var lg = new GameObject("HeartLight"); lg.transform.SetParent(awake.transform, false); lg.transform.localPosition = new Vector3(0, chamberY, 0);
            var l = lg.AddComponent<Light>(); l.type = LightType.Point; l.color = new Color(1f, 0.55f, 0.6f); l.range = 9f; l.intensity = 2.2f;
            Motes.Ambient("CrownMotes", awake.transform, root.position + Vector3.up * 5f, new Vector3(4.5f, 2.2f, 4.5f), new Color(0.49f, 0.95f, 0.9f, 1f), new Color(1f, 1f, 1f, 1f), 0.09f, 4f, 0.25f, 9f, 40);
            awake.SetActive(false);
            // the crown that grows on waking: leaf clusters round every tip, blossoms on them, glowing pods hanging from the branches
            // crown clusters use the plants' shader as well: G = .67 (light leaf green) or 1 (white blossom), B = sway (the tops move most)
            var crown = HeartCrownMat();
            Mesh Cluster(float rx, float ry, float part)
            {
                var m = ShapeMeshes.Ellipsoid(rx, ry, 14, 9); var v = m.vertices; var c = new Color[v.Length];
                for (int i = 0; i < v.Length; i++) c[i] = new Color(1f, part, Mathf.Clamp01(0.4f + v[i].y / ry * 0.6f), 1f);
                m.colors = c; return m;
            }
            var leafLobe = Cluster(0.6f, 0.44f, 0.67f); var leafLobeS = Cluster(0.4f, 0.3f, 0.67f); var whiteLobe = Cluster(0.44f, 0.34f, 1f);
            var pod = ShapeMeshes.Ellipsoid(0.11f, 0.17f, 10, 7);
            for (int i = 0; i < tips.Count; i++)
            {
                var p = tips[i]; bool big = i % 3 != 1;
                float s = big ? 0.9f + 0.35f * (float)rnd.NextDouble() : 0.8f + 0.3f * (float)rnd.NextDouble();
                Obj("Leaves" + i, big ? leafLobe : leafLobeS, crown, p + Vector3.up * 0.15f, new Vector3(0, (float)rnd.NextDouble() * 360f, 0), Vector3.one * s, bloom.transform);
                for (int k = 0; k < 2; k++)   // smaller clusters round it, one of them white blossom
                {
                    float a = (float)rnd.NextDouble() * 6.283f, rr = 0.55f * s;
                    Obj("Cluster" + i + "_" + k, k == 0 ? whiteLobe : leafLobeS, crown, p + new Vector3(Mathf.Cos(a) * rr, 0.1f + 0.25f * (float)rnd.NextDouble(), Mathf.Sin(a) * rr), new Vector3(0, (float)rnd.NextDouble() * 360f, 0), Vector3.one * (0.75f + 0.3f * (float)rnd.NextDouble()), bloom.transform);
                }
                for (int k = 0; k < (big ? 3 : 2); k++)
                {
                    float a = (float)rnd.NextDouble() * 6.283f, rr = (big ? 0.75f : 0.48f) * s;
                    Blossom(p + new Vector3(Mathf.Cos(a) * rr, 0.35f * s + 0.15f * (float)rnd.NextDouble(), Mathf.Sin(a) * rr), k % 2 == 0 ? white : mist, bloom.transform);
                }
                if (i % 3 == 2)
                {
                    var hang = p + Vector3.down * (0.9f + 0.4f * (float)rnd.NextDouble());
                    var vine = Obj("PodVine" + i, ShapeMeshes.Tube(new List<Vector3> { p, Vector3.Lerp(p, hang, 0.5f) + new Vector3(0.06f, 0, 0.04f), hang }, q => 0.018f, 4), leaf2, Vector3.zero, Vector3.zero, Vector3.one, bloom.transform);
                    Obj("Pod" + i, pod, crystal, hang + Vector3.down * 0.12f, Vector3.zero, Vector3.one, bloom.transform);
                }
            }
            Tuft(Vector3.zero, 22, rootR + 0.2f, 0.5f);
            goal.bloom = bloom.transform; goal.heart = heart.transform; goal.heartAwake = HeartMat(true); goal.veins = bark; goal.enableOnUse = awake; goal.raiseSeconds = 3.2f;
        }

        /// <summary>Catmull-Rom resample (4 points per segment), so a strand bends smoothly instead of kinking at its control points.</summary>
        static List<Vector3> Smooth(List<Vector3> p)
        {
            var o = new List<Vector3>();
            for (int i = 0; i < p.Count - 1; i++)
            {
                Vector3 a = p[Mathf.Max(0, i - 1)], b = p[i], c = p[i + 1], d = p[Mathf.Min(p.Count - 1, i + 2)];
                for (int k = 0; k < 3; k++)
                {
                    float t = k / 3f, t2 = t * t, t3 = t2 * t;
                    o.Add(0.5f * (2f * b + (-a + c) * t + (2f * a - 5f * b + 4f * c - d) * t2 + (-a + 3f * b - 3f * c + d) * t3));
                }
            }
            o.Add(p[p.Count - 1]);
            return o;
        }

        static Material _heartBark;
        /// <summary>The Heart Tree's bark: a copy of the plants' M_PlantGrow (fully grown), pale silver-sage with the triplanar bark texture,
        /// the cyan rim and the glyph veins, dim while it sleeps (GoalFlag brightens `_GlyphGlow` when it wakes). Shared and reset per build.</summary>
        public static Material HeartBarkMat()
        {
            if (_heartBark == null)
            {
                var src = Kit.Mat("M_PlantGrow");
                _heartBark = src != null ? new Material(src) { name = "M_HeartBark", hideFlags = HideFlags.DontSave } : RuntimeMats.NewLit("M_HeartBark", new Color(0.86f, 0.89f, 0.84f));
            }
            var m = _heartBark;
            m.SetFloat("_Growth", 1f); m.SetFloat("_PartColors", 1f); m.EnableKeyword("_PARTCOLORS_ON");
            m.SetColor("_BaseColor", Palette.Hex("DCE3D6")); m.SetColor("_ShadeColor", Palette.Hex("8FA3B5"));
            m.SetFloat("_RimStrength", 0.45f); m.SetFloat("_GlyphGlow", 0.25f); m.SetFloat("_GlyphScale", 1.6f); m.SetFloat("_Sway", 0f);
            return m;
        }

        static Material _heartBud;
        /// <summary>The Heart Tree's dormant tip leaves: a copy of the light foliage (same shader, culling and texture) in pale sage, so the
        /// sleeping tree reads pale from root to tip. Shared and reset per build.</summary>
        static Material HeartBudMat(Material leaf)
        {
            if (_heartBud == null && leaf != null) _heartBud = new Material(leaf) { name = "M_HeartBud", hideFlags = HideFlags.DontSave };
            if (_heartBud == null) return leaf;
            var c = Palette.Hex("CFE5CC");   // the foliage texture multiplies the colour (it kept the leaves dark green): drop it, like the snow foliage
            if (_heartBud.HasProperty("_BaseMap")) _heartBud.SetTexture("_BaseMap", null);
            if (_heartBud.HasProperty("_BaseColor")) _heartBud.SetColor("_BaseColor", c);
            if (_heartBud.HasProperty("_Color")) _heartBud.SetColor("_Color", c);
            return _heartBud;
        }

        static Material _heartCrown;
        /// <summary>The Heart Tree's crown: another M_PlantGrow copy in the plants' leaf green and cloud white, swaying a little.</summary>
        static Material HeartCrownMat()
        {
            if (_heartCrown == null)
            {
                var src = Kit.Mat("M_PlantGrow");
                _heartCrown = src != null ? new Material(src) { name = "M_HeartCrown", hideFlags = HideFlags.DontSave } : RuntimeMats.NewLit("M_HeartCrown", Palette.Hex("8FCB98"));
            }
            var m = _heartCrown;
            m.SetFloat("_Growth", 1f); m.SetFloat("_PartColors", 1f); m.EnableKeyword("_PARTCOLORS_ON");
            m.SetColor("_BaseColor", Palette.Hex("5DB46B")); m.SetColor("_TipColor", Palette.Hex("F4F8F6")); m.SetColor("_ShadeColor", Palette.Hex("2F7D4F"));
            m.SetFloat("_RimStrength", 0.4f); m.SetFloat("_GlyphGlow", 0f); m.SetFloat("_Sway", 0.03f);
            return m;
        }

        static Material _heartDull, _heartGlow;
        /// <summary>The heart in the tree: a dull rose stone while it sleeps, the Heart Seed's red glowing once it wakes.</summary>
        public static Material HeartMat(bool glow)
        {
            if (!glow) return _heartDull != null ? _heartDull : _heartDull = RuntimeMats.NewLit("M_HeartDull", new Color(0.62f, 0.45f, 0.47f));
            if (_heartGlow != null) return _heartGlow;
            var m = RuntimeMats.NewLit("M_HeartGlow", new Color(0.9f, 0.14f, 0.2f));
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.6f);
            m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", new Color(1f, 0.12f, 0.18f) * 0.55f);
            return _heartGlow = m;
        }

        /// <summary>The golden fruit: a plump apple shape, shallow dimples at the stem and the base, five soft lobes.</summary>
        static Mesh FruitMesh()
        {
            var prof = new List<Vector2>();
            const int rings = 22;
            for (int i = 0; i <= rings; i++)
            {
                float phi = Mathf.PI * i / rings, s = Mathf.Sin(phi), c = Mathf.Cos(phi);
                float r = 0.43f * s * (1f + 0.07f * c), y = -0.39f * c;
                if (i == 0) { prof.Add(new Vector2(0.0005f, -0.33f)); continue; }                                  // base dimple
                if (i == rings) { prof.Add(new Vector2(0.0005f, 0.3f)); continue; }                               // stem dimple
                if (i == 1) y += 0.03f; if (i == rings - 1) y -= 0.05f;
                prof.Add(new Vector2(r, y));
            }
            return ShapeMeshes.Lathe(prof, 40, false, (ang, p) => 1f + 0.035f * Mathf.Cos(ang * 5f) * Mathf.Sin(Mathf.PI * p / rings), "GoldenFruit");
        }

        static Material PortalMat()
        {
            if (_portalMat != null) return _portalMat;
            return _portalMat = RuntimeMats.NewParticles("M_GatePortal", new Color(0.02f, 0.38f, 0.95f, 0.5f).linear);   // unlit, so it stays a clear blue at 50 % alpha under any light
        }

        static Material _flagMat;
        static Material FlagMat()
        {
            if (_flagMat != null) return _flagMat;
            var m = RuntimeMats.NewLit("M_FlagPurple", new Color(0.64f, 0.52f, 0.96f));
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.25f);
            m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", new Color(0.64f, 0.52f, 0.96f) * 0.1f);
            return _flagMat = m;
        }

        static Material EmberMat()
        {
            if (_emberMat != null) return _emberMat;
            var m = RuntimeMats.NewLit("M_Ember", new Color(0.9f, 0.3f, 0.08f));
            m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", new Color(1f, 0.4f, 0.1f) * 1.6f);
            return _emberMat = m;
        }

        static Material _flameMat, _sparkMat;   // shared like the other goal materials: DontSave, so a per-run copy would never be freed
        static Material FlameMat()
        {
            if (_flameMat != null) return _flameMat;
            var m = RuntimeMats.NewParticles("M_Flame", new Color(3f, 1.6f, 0.5f, 1f), additive: true);
            m.SetFloat("_Blend", 1f); m.EnableKeyword("_ALPHAPREMULTIPLY_ON");
            return _flameMat = m;
        }

        static void BuildFlames(GameObject fire)
        {
            var ps = fire.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true; main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.1f); main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 1.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.4f, 0.8f); main.maxParticles = 150;
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.55f, 0.1f, 0.9f), new Color(1f, 0.85f, 0.3f, 0.9f));
            main.gravityModifier = -0.15f;
            var em = ps.emission; em.rateOverTime = 45f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 12f; sh.radius = 0.4f;
            var size = ps.sizeOverLifetime; size.enabled = true; size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.1f));
            var r = fire.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = FlameMat();
            ps.Play();

            // sparks drifting up from the flames
            var sg = new GameObject("Sparks"); sg.transform.SetParent(fire.transform, false); sg.transform.localPosition = new Vector3(0, 0.3f, 0);
            var sp = sg.AddComponent<ParticleSystem>(); sp.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var sm = sp.main; sm.loop = true; sm.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.4f); sm.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 3f);
            sm.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.09f); sm.maxParticles = 60; sm.gravityModifier = -0.05f;
            sm.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.8f, 0.35f, 1f), new Color(1f, 0.5f, 0.15f, 1f));
            var se = sp.emission; se.rateOverTime = 14f;
            var ss = sp.shape; ss.shapeType = ParticleSystemShapeType.Cone; ss.angle = 28f; ss.radius = 0.35f;
            var sc = sp.colorOverLifetime; sc.enabled = true;
            var grad = new Gradient(); grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) }, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            sc.color = grad;
            var sr = sg.GetComponent<ParticleSystemRenderer>();
            sr.sharedMaterial = _sparkMat != null ? _sparkMat : _sparkMat = RuntimeMats.NewParticles("M_Spark", new Color(3f, 2f, 0.8f, 1f), additive: true);
            sp.Play();
        }
    }
}
