using System.Collections.Generic;
using UnityEngine;
using PlantGame.Core;

namespace PlantGame.Player
{
    /// <summary>
    /// Scenery (trees, ruins, rocks, shrubs, props) standing between the camera and the player fades to see-through. Candidates are the renderers under
    /// the islands' "Scenery" roots (collected when a world appears); a bounds test against the camera-to-head segment runs ten times a second and each
    /// hit renderer swaps to a transparent clone of its materials, fading its alpha in and out smoothly. Materials without a URP surface switch stay solid.
    /// Groups marked with Core.FadeWhenBlocking (the held glide leaf, the seed patches) fade too, wherever they are, all their renderers together: each
    /// renderer's oriented local bounds are tested against the camera-to-head segment and a few rays through the middle and upper middle of the view,
    /// up to 2 m past the player.
    /// </summary>
    public class CameraOcclusionFade : MonoBehaviour
    {
        public Transform target;                  // the player's head / chest
        public float fadedAlpha = 0.22f, fadeSpeed = 6f, checkInterval = 0.1f, margin = 0.4f, maxBoundsSize = 22f;

        class State { public Material[] original; public Material[] clones; public float alpha = 1f, applied = -1f, faded; public bool wanted; }
        readonly Dictionary<Renderer, State> _active = new Dictionary<Renderer, State>();
        static readonly Dictionary<Material, Material> Clones = new Dictionary<Material, Material>();
        readonly List<Renderer> _candidates = new List<Renderer>();
        readonly List<Renderer> _drop = new List<Renderer>();
        float _next, _nextRefresh;
        Camera _cam;
        readonly List<(Ray, float)> _rays = new List<(Ray, float)>();
        static readonly Vector2[] ViewPoints = { new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.62f), new Vector2(0.5f, 0.76f), new Vector2(0.36f, 0.62f), new Vector2(0.64f, 0.62f) };
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor"), Color_ = Shader.PropertyToID("_Color"), Surface = Shader.PropertyToID("_Surface"), Cutoff = Shader.PropertyToID("_Cutoff");

        void OnEnable() { GameEvents.WorldGenerated += OnWorld; }
        void OnDisable() { GameEvents.WorldGenerated -= OnWorld; RestoreAll(); }
        void OnWorld(int seed) { _nextRefresh = Time.time + 0.5f; }   // the scenery objects exist a moment after the event

        /// <summary>Collects the fadeable renderers (also called by tests).</summary>
        public void Refresh()
        {
            RestoreAll(); _candidates.Clear();
            foreach (var r in FindObjectsByType<Renderer>())
            {
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer || !r.enabled) continue;
                if (r.GetComponentInParent<PlayerController>() != null) continue;
                bool scenery = false;
                for (var t = r.transform.parent; t != null; t = t.parent) if (t.name == "Scenery" || t.name == "SideDecor") { scenery = true; break; }
                if (!scenery) continue;
                var b = r.bounds; if (Mathf.Max(b.size.x, b.size.y, b.size.z) > maxBoundsSize) continue;
                _candidates.Add(r);
            }
        }

        void LateUpdate() { Tick(); }

        public void Tick()
        {
            if (target == null) return;
            if (_nextRefresh > 0f && Time.time >= _nextRefresh) { _nextRefresh = 0f; Refresh(); }
            if (_candidates.Count == 0 && _active.Count == 0 && _nextRefresh == 0f && Time.frameCount % 120 == 1) Refresh();   // late joiners, e.g. a world built before this component
            if (Time.time >= _next)
            {
                _next = Time.time + checkInterval;
                foreach (var kv in _active) kv.Value.wanted = false;
                var from = transform.position; var to = target.position; var dir = to - from; float len = dir.magnitude;
                if (len > 0.05f)
                {
                    var ray = new Ray(from, dir / len);
                    foreach (var r in _candidates)
                    {
                        if (r == null) continue;
                        var rb = r.bounds; var b = rb; b.Expand(margin);
                        // only things on the camera's side of the player: the ray must enter the bounds well before the player, and the middle of the object must lie nearer the camera than the player (anything beside or beyond the player stays solid)
                        float centreAlong = Vector3.Dot(b.center - from, ray.direction);
                        bool camInside = b.Contains(from);   // the camera sits inside the crown / ruin: always see-through, whatever side its middle is on
                        bool playerOutside = !rb.Contains(to);   // the segment then crosses the whole box (a thick trunk whose middle is level with the player still blocks the view)
                        if (!camInside && (!b.IntersectRay(ray, out float d) || d > len - 0.3f || (centreAlong > len - 0.2f && !playerOutside))) { if (_active.TryGetValue(r, out var st0)) st0.wanted = false; continue; }
                        if (!_active.TryGetValue(r, out var st)) { st = Begin(r); if (st == null) continue; _active[r] = st; }
                        st.wanted = true; st.faded = fadedAlpha;
                    }
                    if (FadeWhenBlocking.All.Count > 0)
                    {
                        if (_cam == null) _cam = GetComponent<Camera>();
                        _rays.Clear(); _rays.Add((ray, len));
                        if (_cam != null) foreach (var p in ViewPoints) _rays.Add((_cam.ViewportPointToRay(p), len + 2f));
                        foreach (var f in FadeWhenBlocking.All)
                        {
                            var group = f.Renderers; bool hit = false;
                            foreach (var r in group) if (r != null && r.enabled && BlocksView(r)) { hit = true; break; }
                            if (!hit) continue;
                            foreach (var r in group)
                            {
                                if (r == null || !r.enabled) continue;
                                if (!_active.TryGetValue(r, out var st)) { st = Begin(r); if (st == null) continue; _active[r] = st; }
                                st.wanted = true; st.faded = f.alpha;
                            }
                        }
                    }
                }
            }
            _drop.Clear();
            foreach (var kv in _active)
            {
                var st = kv.Value; var r = kv.Key;
                if (r == null) { Release(st); _drop.Add(r); continue; }
                st.alpha = Mathf.MoveTowards(st.alpha, st.wanted ? st.faded : 1f, fadeSpeed * Time.deltaTime);
                if (st.alpha != st.applied)   // a fully faded renderer keeps its alpha: nothing to write until it changes
                {
                    st.applied = st.alpha;
                    for (int i = 0; i < st.clones.Length; i++) if (st.clones[i] != null && st.clones[i] != st.original[i]) SetAlpha(st.clones[i], st.alpha);
                }
                if (!st.wanted && st.alpha >= 0.999f) { r.sharedMaterials = st.original; Release(st); _drop.Add(r); }
            }
            foreach (var r in _drop) _active.Remove(r);
        }

        /// <summary>The renderer covers the player or the view ahead (the middle and upper middle of the screen), no further than 2 m past the player.</summary>
        bool BlocksView(Renderer r)
        {
            foreach (var (ray, max) in _rays) if (HitsLocal(r, ray, max)) return true;
            return false;
        }

        /// <summary>Ray against the renderer's oriented local bounds (a tilted leaf blade is a thin slab, far tighter than its world box).</summary>
        static bool HitsLocal(Renderer r, Ray ray, float maxDist)
        {
            var m = r.transform.worldToLocalMatrix;
            var d = m.MultiplyVector(ray.direction); float s = d.magnitude;
            if (s < 1e-6f) return false;
            var b = r.localBounds; b.Expand(0.15f * s);
            var o = m.MultiplyPoint3x4(ray.origin);
            if (b.Contains(o)) return true;
            return b.IntersectRay(new Ray(o, d / s), out float t) && t / s <= maxDist;   // local distance back to metres
        }

        State Begin(Renderer r)
        {
            var orig = r.sharedMaterials; var cl = new Material[orig.Length];
            bool any = false;
            for (int i = 0; i < orig.Length; i++)
            {
                if (orig[i] == null || !orig[i].HasProperty(Surface)) { cl[i] = orig[i]; continue; }
                if (!Clones.TryGetValue(orig[i], out var c) || c == null) { c = MakeTransparent(orig[i]); Clones[orig[i]] = c; }
                cl[i] = new Material(c) { hideFlags = HideFlags.HideAndDontSave };   // own copy per renderer: alpha is set per instance
                any = true;
            }
            if (!any) return null;
            r.sharedMaterials = cl;
            return new State { original = orig, clones = cl };
        }

        static Material MakeTransparent(Material src)
        {
            var m = new Material(src) { name = src.name + "_Fade", hideFlags = HideFlags.HideAndDontSave };
            RuntimeMats.SetTransparent(m);   // build variants: MaterialBuilder's M_Keep_LitFade* materials
            // cutout cards (leaves, flowers) keep their clip: without it the dark, half-transparent texture fringe around each card blends in as black edges
            m.SetFloat("_AlphaToMask", 0f);   // leaf cards carry alpha-to-coverage: on Metal without MSAA it dithers into a noisy pattern under alpha blending
            m.SetShaderPassEnabled("ShadowCaster", true);
            return m;
        }

        static void SetAlpha(Material m, float a)
        {
            if (m.IsKeywordEnabled("_ALPHATEST_ON")) m.SetFloat(Cutoff, 0.5f * a);   // the clip tests alpha * fade: scaling the cutoff keeps the card's shape
            if (m.HasProperty(BaseColor)) { var c = m.GetColor(BaseColor); c.a = a; m.SetColor(BaseColor, c); }
            else if (m.HasProperty(Color_)) { var c = m.GetColor(Color_); c.a = a; m.SetColor(Color_, c); }
        }

        void RestoreAll()
        {
            foreach (var kv in _active) { if (kv.Key != null) kv.Key.sharedMaterials = kv.Value.original; Release(kv.Value); }
            _active.Clear();
        }

        /// <summary>Destroys a renderer's own fade copies once it is solid again (the shared transparent templates in Clones stay).</summary>
        static void Release(State st)
        {
            for (int i = 0; i < st.clones.Length; i++)
                if (st.clones[i] != null && st.clones[i] != st.original[i]) { if (Application.isPlaying) Destroy(st.clones[i]); else DestroyImmediate(st.clones[i]); }
        }
    }
}
