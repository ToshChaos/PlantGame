using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using PlantGame.Core;
using PlantGame.World;

namespace PlantGame.Editor
{
    /// <summary>
    /// PlantGame > Test > Heart Tree Clearance (in play mode). Loads Level 6, Level 10 and a run of random round-trip seeds into Main,
    /// one after another, and tests every scenery vertex near the Heart Tree against its trunk (r &lt; 0.85 m), root ring
    /// (r &lt; 2.6 m, 0.45-3.5 m up) and crown (r &lt; GoalBuilder.HeartCrownReach 4.4 m, 4-8.5 m up), and the island ground under its roots (within 0.1 m).
    /// One line per level in Logs/heart_clearance.txt (OK / FAIL, the nearest scenery and what lies inside).
    /// </summary>
    public static class HeartTreeClearance
    {
        const string ReportPath = "Logs/heart_clearance.txt";
        static readonly List<RunConfig> Queue = new List<RunConfig>();
        static int _next, _wait, _fails;

        [MenuItem("PlantGame/Test/Heart Tree Clearance (play mode)", false, 42)]
        static void Run()
        {
            if (!EditorApplication.isPlaying) { Debug.LogWarning("[HeartTreeClearance] Enter play mode first."); return; }
            Queue.Clear();
            foreach (var id in new[] { "level_6", "level_10" })
            {
                var d = AssetDatabase.LoadAssetAtPath<LevelDefinition>($"Assets/ScriptableObjects/World/{id}.asset");
                if (d != null) Queue.Add(d.ToConfig());
            }
            foreach (int s in RoundTripSeeds(50000, 40)) Queue.Add(Random(s));
            foreach (int s in new[] { 50111, 50296 }) Queue.Add(Random(s));
            File.WriteAllText(ReportPath, "");
            _next = 0; _fails = 0; _wait = -1;
            EditorApplication.update -= Tick; EditorApplication.update += Tick;
        }

        public static RunConfig Random(int seed) { var c = GameBootstrap.DefaultConfig(); c.seed = seed; c.levelId = null; return c; }

        public static IEnumerable<int> RoundTripSeeds(int from, int count)
        {
            for (int s = from; count > 0; s++) if (WorldTheme.ResolveRoundTrip(Random(s))) { count--; yield return s; }
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) { EditorApplication.update -= Tick; return; }
            Application.runInBackground = true;
            if (_wait > 0) { _wait--; return; }
            if (_wait == 0) { var line = Check(); if (line.StartsWith("FAIL")) _fails++; File.AppendAllText(ReportPath, line + "\n"); }
            if (_next >= Queue.Count)
            {
                File.AppendAllText(ReportPath, $"DONE {Queue.Count} levels, {_fails} FAIL\n");
                Debug.Log($"[HeartTreeClearance] {Queue.Count} levels, {_fails} FAIL: {ReportPath}");
                EditorApplication.update -= Tick; return;
            }
            GameBootstrap.PendingRun = Queue[_next++];
            PlantGame.UI.PlayerHud.SkipMenuOnce();
            SceneManager.LoadScene("Main");
            _wait = 30;   // editor updates: the world is generated on load
        }

        /// <summary>Tests the open level's Heart Tree; returns one report line.</summary>
        public static string Check()
        {
            var cfg = GameBootstrap.Current;
            string name = cfg.levelId ?? ("seed " + cfg.seed);
            GoalFlag g = null;
            foreach (var f in Object.FindObjectsByType<GoalFlag>(FindObjectsInactive.Exclude)) if (f.kind == GoalKind.HeartTree) g = f;
            if (g == null) return $"FAIL {name}: no Heart Tree";
            Vector3 o = g.transform.position;
            var inside = new Dictionary<string, string>();
            float nTrunk = 99f, nRoot = 99f, nCrown = 99f; string sTrunk = "-", sRoot = "-", sCrown = "-";
            foreach (var mf in Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Exclude))
            {
                if (mf.transform.IsChildOf(g.transform) || mf.sharedMesh == null || mf.GetComponent<IslandTerrain>() != null || mf.GetComponentInParent<GoldenButterflies>() != null) continue;   // the golden butterflies drift round the camera
                var mr = mf.GetComponent<MeshRenderer>(); if (mr == null || !mr.enabled) continue;
                var b = mr.bounds;
                if (b.max.y < o.y + 0.3f || b.min.y > o.y + 8.5f) continue;
                var cp = b.ClosestPoint(new Vector3(o.x, b.center.y, o.z));
                if (new Vector2(cp.x - o.x, cp.z - o.z).magnitude > 5f) continue;
                var vs = mf.sharedMesh.vertices; var m = mf.transform.localToWorldMatrix;
                string path = (mf.transform.parent != null ? mf.transform.parent.name + "/" : "") + mf.name;
                foreach (var v in vs)
                {
                    var w = m.MultiplyPoint3x4(v); float r = new Vector2(w.x - o.x, w.z - o.z).magnitude, h = w.y - o.y;
                    string hit = null;
                    if (h > 0.3f && h < 8.5f && r < 0.85f) hit = "trunk";
                    else if (h > 0.45f && h < 3.5f && r < 2.6f) hit = "roots";
                    else if (h > 4f && h < 8.5f && r < GoalBuilder.HeartCrownReach) hit = "crown";
                    if (hit != null && !inside.ContainsKey(path)) inside[path] = $"{hit} r={r:0.00} h={h:0.00}, pivot {new Vector2(mf.transform.position.x - o.x, mf.transform.position.z - o.z).magnitude:0.00} m out";
                    if (h > 0.3f && h < 8.5f && r < nTrunk) { nTrunk = r; sTrunk = path; }
                    if (h > 0.45f && h < 3.5f && r < nRoot) { nRoot = r; sRoot = path; }
                    if (h > 4f && h < 8.5f && r < nCrown) { nCrown = r; sCrown = path; }
                }
            }
            float dev = 0f, devR = 0f; int rays = 0;
            for (int a = 0; a < 16; a++)
                for (float r = 0.4f; r <= 2.75f; r += 0.47f)
                {
                    var p = o + Quaternion.Euler(0, a * 22.5f, 0) * Vector3.forward * r;
                    foreach (var hit in Physics.RaycastAll(p + Vector3.up * 6f, Vector3.down, 14f))
                        if (hit.collider.GetComponent<IslandTerrain>() != null) { rays++; float d = hit.point.y - o.y; if (Mathf.Abs(d) > Mathf.Abs(dev)) { dev = d; devR = r; } }
                }
            bool ok = inside.Count == 0 && Mathf.Abs(dev) <= 0.1f && rays > 0;
            var sb = new StringBuilder();
            sb.Append(ok ? "OK   " : "FAIL ").Append(name).Append($": ground {dev:+0.000;-0.000} m at r {devR:0.0} ({rays} rays); nearest trunk-band {nTrunk:0.00} m ({sTrunk}), root-band {nRoot:0.00} m ({sRoot}), crown-band {nCrown:0.00} m ({sCrown})");
            if (inside.Count > 0) { sb.Append("; INSIDE:"); foreach (var kv in inside) sb.Append(' ').Append(kv.Key).Append(" (").Append(kv.Value).Append(')'); }
            return sb.ToString();
        }
    }
}
