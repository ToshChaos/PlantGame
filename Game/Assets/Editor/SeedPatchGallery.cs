using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using PlantGame.Core;
using PlantGame.Inventory;
using PlantGame.World;

namespace PlantGame.Editor
{
    /// <summary>
    /// PlantGame > Test > Seed Patch Gallery (from edit mode it enters play mode and loads Level 1 first). Builds every seed source in both looks
    /// (Scenery.ForceLook) on a grass plate 400 m above the level, a row of imported Quaternius trees and bushes behind them for
    /// scale and style, and renders each patch from player height plus an overview into docs/shots/patch_*.png.
    /// </summary>
    [InitializeOnLoad]
    public static class SeedPatchGallery
    {
        const string Pending = "PlantGame.SeedPatchGallery.Pending";
        static int _wait;

        static SeedPatchGallery()
        {
            EditorApplication.playModeStateChanged += s =>
            {
                if (s != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Pending, false)) return;
                SessionState.SetBool(Pending, false);
                Application.runInBackground = true;
                GameBootstrap.PendingRun = GameBootstrap.DefaultConfig();
                PlantGame.UI.PlayerHud.SkipMenuOnce();
                UnityEngine.SceneManagement.SceneManager.LoadScene("Main");
                _wait = 60; EditorApplication.update -= Tick; EditorApplication.update += Tick;
            };
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) { EditorApplication.update -= Tick; return; }
            if (--_wait > 0) return;
            EditorApplication.update -= Tick;
            Build(); Capture();
        }

        static readonly string[] Items = { "vine_seed", "beanstalk_seed", "shelf_seed", "dew_seed", "heat_seed", "parachute_leaf", "heart_seed" };
        static readonly string[] Props = { "CommonTree_1", "TwistedTree_2", "Pine_3", "Bush_Common", "Fern_1", "Bush_Common_Flowers", "CommonTree_4", "Mushroom_Common" };
        const float Spacing = 8f;
        static readonly Vector3 Origin = new Vector3(0f, 400f, 0f);

        [MenuItem("PlantGame/Test/Seed Patch Gallery", false, 44)]
        public static void Run()
        {
            if (!EditorApplication.isPlaying) { SessionState.SetBool(Pending, true); EditorApplication.EnterPlaymode(); return; }   // play mode, Level 1, then the gallery
            Build(); Capture();
        }

        public static GameObject Build()
        {
            var old = GameObject.Find("SeedPatchGallery"); if (old != null) Object.DestroyImmediate(old);
            var root = new GameObject("SeedPatchGallery");
            var plate = GameObject.CreatePrimitive(PrimitiveType.Cube); plate.name = "Plate"; plate.transform.SetParent(root.transform);
            plate.transform.position = Origin + new Vector3(Items.Length * Spacing * 0.5f - Spacing * 0.5f, -0.5f, 4f);
            plate.transform.localScale = new Vector3(Items.Length * Spacing + 10f, 1f, 30f);
            plate.GetComponent<Renderer>().sharedMaterial = Ground.Top(GroundKind.Grass);
            var src = typeof(WorldGenerator).GetMethod("SeedSource", BindingFlags.NonPublic | BindingFlags.Static);
            var model = typeof(Scenery).GetMethod("Model", BindingFlags.NonPublic | BindingFlags.Static);
            for (int look = 0; look < 2; look++)
            {
                Scenery.ForceLook = look;
                try
                {
                    for (int i = 0; i < Items.Length; i++)
                    {
                        var item = Kit.Item(Items[i]); if (item == null) { Debug.LogWarning("[SeedPatchGallery] no item " + Items[i]); continue; }
                        var pos = Origin + new Vector3(i * Spacing, 0f, look * 9f);
                        var t = (Component)src.Invoke(null, new object[] { root.transform, pos, item, Items[i] == "vine_seed", 3 + i, 0, 0, false });
                        t.gameObject.name = $"{Items[i]}_{look}";
                    }
                }
                finally { Scenery.ForceLook = -1; }
            }
            for (int i = 0; i < Props.Length; i++)
                model.Invoke(null, new object[] { root.transform, Props[i], Origin + new Vector3(i * Spacing * Items.Length / Props.Length, 0f, 20f), i * 40f, 0f, false });
            return root;
        }

        public static void Capture(string prefix = "patch")
        {
            Directory.CreateDirectory("../docs/shots");
            var go = new GameObject("GalleryCam"); var cam = go.AddComponent<Camera>(); cam.fieldOfView = 55f; cam.nearClipPlane = 0.1f; cam.farClipPlane = 300f;
            var main = Camera.main; if (main != null) { cam.clearFlags = main.clearFlags; cam.backgroundColor = main.backgroundColor; }
            var rt = new RenderTexture(1280, 800, 24); cam.targetTexture = rt;
            void Shot(string name, Vector3 at, Vector3 look)
            {
                go.transform.position = at; go.transform.LookAt(look); cam.Render();
                RenderTexture.active = rt; var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply(); RenderTexture.active = null;
                File.WriteAllBytes($"../docs/shots/{prefix}_{name}.png", tex.EncodeToPNG()); Object.DestroyImmediate(tex);
            }
            for (int look = 0; look < 2; look++)
                for (int i = 0; i < Items.Length; i++)
                {
                    var p = Origin + new Vector3(i * Spacing, 0f, look * 9f);
                    Shot($"{Items[i]}_{look}", p + new Vector3(-3.2f, 2.6f, -5.2f), p + Vector3.up * 1.0f);
                }
            var mid = Origin + new Vector3(Items.Length * Spacing * 0.5f - Spacing * 0.5f, 0f, 8f);
            Shot("overview", mid + new Vector3(0f, 12f, -34f), mid + Vector3.up * 2f);
            Shot("overview_left", Origin + new Vector3(4f, 4f, -10f), Origin + new Vector3(14f, 1.5f, 14f));
            cam.targetTexture = null; Object.DestroyImmediate(rt); Object.DestroyImmediate(go);
            Debug.Log("[SeedPatchGallery] shots in docs/shots/" + prefix + "_*.png");
        }
    }
}
