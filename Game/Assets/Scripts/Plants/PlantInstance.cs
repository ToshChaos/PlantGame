using System.Collections.Generic;
using UnityEngine;
using PlantGame.Core;

namespace PlantGame.Plants
{
    /// <summary>
    /// A planted plant: shows a sprout, then grows by sweeping the shader's _Growth
    /// (M_PlantGrow, vertex colour R = growth_t) and enables the COL_* collision boxes base-to-tip as the growth passes them.
    /// The prefabs are built from the baked Blender variants by the Bridge / Ladder / Platform / Collector prefab builders.
    /// </summary>
    public class PlantInstance : MonoBehaviour
    {
        static readonly int GrowthId = Shader.PropertyToID("_Growth"), FlowerColorId = Shader.PropertyToID("_FlowerColor"), SquashId = Shader.PropertyToID("_Squash");

        public float sproutGrowth = 0.08f;
        public float growSeconds = 6f;
        public AnimationCurve curve = AnimationCurve.EaseInOut(0, 0, 1, 1);

        /// <summary>Static hooks for audio / VFX: a plant was sprouted, started growing, finished growing.</summary>
        public static event System.Action<PlantInstance> Sprouted, GrowthStarted, Grown;

        public PlantKind kind;
        public float Growth { get; private set; }
        public bool IsGrown { get; private set; }
        public bool IsGrowing { get; private set; }

        static readonly List<PlantInstance> _all = new List<PlantInstance>();
        /// <summary>All active plants (touch: grown bridges get a circle at each end).</summary>
        public static IReadOnlyList<PlantInstance> All => _all;
        void OnEnable() { _all.Add(this); GameEvents.PlayerLanded += OnPlayerLanded; }
        void OnDisable() { _all.Remove(this); GameEvents.PlayerLanded -= OnPlayerLanded; }

        /// <summary>The colour SetFlowerColor gave (alpha 0 until then); bridge pods glow in it.</summary>
        public Color FlowerColor { get; private set; }

        /// <summary>This plant's own flower colour (the shader's yellow-flower parts), kept in the property block next to the growth.</summary>
        public void SetFlowerColor(Color c)
        {
            FlowerColor = c;
            foreach (var r in _renderers) { if (r == null) continue; r.GetPropertyBlock(_mpb); _mpb.SetColor(FlowerColorId, c); r.SetPropertyBlock(_mpb); }
        }

        // a mushroom cap gives under the player's landing and springs back (the shader dips the cap round the point; colliders stay put)
        const float SquashDepth = 0.1f, SquashSeconds = 0.9f;
        Vector3 _squashAt; float _squashT = -1f;
        static readonly List<Vector3> _capTops = new List<Vector3>(); static readonly List<float> _capRadii = new List<float>();

        void OnPlayerLanded()
        {
            if (kind == PlantKind.Bridge && IsGrown) _sagKick = true;   // Sag() gives it a push if the landing was on this bridge
            if (kind != PlantKind.Platform || !IsGrown) return;
            var pc = PlantGame.Player.PlayerController.Instance; if (pc == null) return;
            Vector3 p = pc.transform.position;
            CapTops(_capTops, _capRadii);
            for (int i = 0; i < _capTops.Count; i++)
            {
                var d = p - _capTops[i];
                if (new Vector2(d.x, d.z).magnitude > _capRadii[i] + 0.4f || Mathf.Abs(d.y) > 0.8f) continue;
                _squashAt = transform.InverseTransformPoint(new Vector3(p.x, _capTops[i].y, p.z)); _squashT = 0f;
                return;
            }
        }

        void Squash()
        {
            _squashT += Time.deltaTime / SquashSeconds;
            float depth = _squashT >= 1f ? 0f : SquashDepth * 1.6f * Mathf.Exp(-4.5f * _squashT) * Mathf.Sin(_squashT * 11f);   // eases down (deepest after a tenth of a second), then a couple of rebounds
            if (_squashT >= 1f) _squashT = -1f;
            var v = new Vector4(_squashAt.x, _squashAt.y, _squashAt.z, depth);
            foreach (var r in _renderers) { if (r == null) continue; r.GetPropertyBlock(_mpb); _mpb.SetVector(SquashId, v); r.SetPropertyBlock(_mpb); }
            SinkPlayer(depth);
        }

        // the player standing on the dipping cap goes down (and up) with it: the shader's own falloff, sampled under the player's feet
        void SinkPlayer(float depth)
        {
            var pc = PlantGame.Player.PlayerController.Instance;
            if (pc == null || depth == 0f || pc.IsClimbing) return;
            Vector3 p = transform.InverseTransformPoint(pc.transform.position);
            if (Mathf.Abs(p.y - _squashAt.y) > 0.3f) return;   // feet on the cap (not the grounded state: it drops while time is stopped, so a pause would pop the model up)
            float t = Mathf.Clamp01(1f - new Vector2(p.x - _squashAt.x, p.z - _squashAt.z).magnitude / 1.6f);   // smoothstep(1.6, 0, d) in PlantGrow.shader
            pc.SinkModel(depth * t * t * (3f - 2f * t) * transform.lossyScale.y);
        }

        // a grown beanstalk sways slowly from its base, more the higher up (the shader bends the mesh by _Bend). Its colliders, climb volume
        // and Land stay put, so the bend eases out while the player climbs this stalk and back in once they are off it.
        static readonly int BendId = Shader.PropertyToID("_Bend");
        const float BendTip = 0.3f, BendWindy = 1.6f, BendOut = 0.6f, BendIn = 2.5f;   // metres at the tip; seconds to straighten / to come back
        float _bendWeight, _bendHeight = -1f, _bendPhase;

        void Bend()
        {
            if (_bendHeight < 0f)
            {
                _bendHeight = 0f;
                if (_renderers.Length > 0 && _renderers[0] != null && TryGetEnds(out _, out var tip)) _bendHeight = _renderers[0].transform.InverseTransformPoint(tip).y;
                _bendPhase = PlantGame.World.Scenery.Hash01(Mathf.RoundToInt(transform.position.x * 3.7f + transform.position.z * 9.1f), 7) * 6.283f;
            }
            if (_bendHeight <= 0.5f) return;
            var pc = PlantGame.Player.PlayerController.Instance;
            bool climbing = false;
            if (pc != null && pc.IsClimbing) foreach (var cv in _climbVolumes) climbing |= cv != null && cv.Contains(pc.transform.position);
            float target = climbing ? 0f : 1f;
            _bendWeight = Mathf.MoveTowards(_bendWeight, target, Time.deltaTime / (target < _bendWeight ? BendOut : BendIn));
            // set every frame, seen or not (a level has one or two stalks): a stalk coming into view must not show last frame's bend

            float w = Mathf.SmoothStep(0f, 1f, _bendWeight) * BendTip * (GameBootstrap.Current.wind ? BendWindy : 1f), t = Time.time;
            float x = Mathf.Sin(t * 6.283f / 4.6f + _bendPhase) + 0.3f * Mathf.Sin(t * 6.283f / 2.3f + _bendPhase * 1.7f);   // a slow lean with a faster ripple
            float z = 0.6f * Mathf.Sin(t * 6.283f / 6.1f + _bendPhase * 0.6f);
            var v = new Vector4(x * w, z * w, _bendHeight, 0f);
            foreach (var r in _renderers) { if (r == null) continue; r.GetPropertyBlock(_mpb); _mpb.SetVector(BendId, v); r.SetPropertyBlock(_mpb); }
        }

        // a grown vine bridge gives under the player like a rope: the shader dips it round their feet (deepest mid-span, nothing at the
        // ends) on a damped spring, with a kick when they land on it, and it springs back when they step off. Colliders stay put.
        static readonly int SagId = Shader.PropertyToID("_Sag");
        const float SagMid = 0.2f, SagStiff = 90f, SagDamp = 9f, SagKick = 1.4f;   // metres mid-span; spring (1/s^2); damping (1/s); landing (m/s)
        float _sagDepth, _sagVel, _sagS = 0.5f; bool _sagKick, _sagShown; BridgePods _pods;
        Vector2[] _sagEnds;   // per renderer: Anchor z and Tip z in its object space

        void Sag()
        {
            if (_sagEnds == null)
            {
                _sagEnds = new Vector2[_renderers.Length];
                if (!TryGetEnds(out var a, out var t)) return;
                for (int i = 0; i < _renderers.Length; i++)
                    if (_renderers[i] != null) _sagEnds[i] = new Vector2(_renderers[i].transform.InverseTransformPoint(a).z, _renderers[i].transform.InverseTransformPoint(t).z);
            }
            var pc = PlantGame.Player.PlayerController.Instance;
            bool on = false;
            if (pc != null && pc.CurrentState == PlantGame.Player.PlayerController.State.Grounded && TryGetEnds(out var anc, out var tip))
            {
                var ab = tip - anc; ab.y = 0f; var rel = pc.transform.position - anc; rel.y = 0f;
                float s = Vector3.Dot(rel, ab) / Mathf.Max(0.01f, ab.sqrMagnitude);
                if (s > -0.05f && s < 1.05f && (rel - ab * s).sqrMagnitude < 4f   // near the span: then ask what the feet stand on
                    && Physics.Raycast(pc.transform.position + Vector3.up * 0.3f, Vector3.down, out var hit, 1.1f, Layers.WalkableMask, QueryTriggerInteraction.Ignore)
                    && _cols.Contains(hit.collider))
                {
                    on = true; _sagS = Mathf.Clamp01(s);
                    if (_sagKick) _sagVel += SagKick;
                }
            }
            _sagKick = false;
            if (!on && !_sagShown && _sagDepth == 0f) return;
            float target = on ? SagMid * 4f * _sagS * (1f - _sagS) : 0f;   // a rope gives most mid-span
            float dt = Mathf.Min(Time.deltaTime, 1f / 30f);
            _sagVel += (SagStiff * (target - _sagDepth) - SagDamp * _sagVel) * dt;
            _sagDepth += _sagVel * dt;
            if (!on && Mathf.Abs(_sagDepth) < 0.0005f && Mathf.Abs(_sagVel) < 0.005f) { _sagDepth = 0f; _sagVel = 0f; }
            for (int i = 0; i < _renderers.Length; i++)
            {
                var r = _renderers[i]; if (r == null) continue;
                var e = _sagEnds[i];
                float sy = Mathf.Max(1e-4f, r.transform.lossyScale.y);
                r.GetPropertyBlock(_mpb); _mpb.SetVector(SagId, new Vector4(Mathf.Lerp(e.x, e.y, _sagS), e.x, e.y, _sagDepth / sy)); r.SetPropertyBlock(_mpb);
            }
            _sagShown = _sagDepth != 0f;
            if (_pods == null) _pods = GetComponent<BridgePods>();
            if (_pods != null) _pods.SetSag(_sagS, _sagDepth);
            if (on && !pc.IsClimbing) pc.SinkModel(_sagDepth);   // the feet are where the dip is deepest
        }

        Transform _anchor, _tip;
        /// <summary>Bridge ends (world space) once looked up: Anchor at the planting island, Tip at the far one.</summary>
        public bool TryGetEnds(out Vector3 anchor, out Vector3 tip)
        {
            if (_anchor == null || _tip == null)
                foreach (var t in GetComponentsInChildren<Transform>(true)) { if (t.name == "Anchor") _anchor = t; else if (t.name == "Tip") _tip = t; }
            anchor = _anchor != null ? _anchor.position : default; tip = _tip != null ? _tip.position : default;
            return _anchor != null && _tip != null;
        }

        /// <summary>Platform plants: the standing point on top of each walkable cap, base to tip (world space), once fully grown.</summary>
        public int CapTops(List<Vector3> into, List<float> radii = null)
        {
            into.Clear(); radii?.Clear();
            if (kind != PlantKind.Platform || !IsGrown) return 0;
            foreach (var c in _cols)
            {
                var b = c.bounds;
                into.Add(new Vector3(b.center.x, b.max.y, b.center.z));
                radii?.Add(Mathf.Max(b.extents.x, b.extents.z));
            }
            return into.Count;
        }

        Renderer[] _renderers;
        readonly List<Collider> _cols = new List<Collider>();
        PlantGame.Player.ClimbableVolume[] _climbVolumes;   // ladders: only climbable once fully grown
        MaterialPropertyBlock _mpb;
        float _t;

        void Awake()
        {
            _renderers = GetComponentsInChildren<Renderer>();
            _mpb = new MaterialPropertyBlock();
            _climbVolumes = GetComponentsInChildren<PlantGame.Player.ClimbableVolume>(true);
            var named = new List<Collider>();
            foreach (var c in GetComponentsInChildren<Collider>(true)) if (c.name.StartsWith("COL_")) named.Add(c);
            named.Sort((a, b) => string.CompareOrdinal(a.name, b.name) == 0 ? 0 : IndexOf(a).CompareTo(IndexOf(b)));
            _cols.AddRange(named);
            SetGrowth(sproutGrowth);
        }

        static int IndexOf(Collider c) { var p = c.name.Split('_'); return p.Length > 2 && int.TryParse(p[2], out int i) ? i : 0; }

        public void ShowSprout() { IsGrowing = false; IsGrown = false; _t = 0; _sprout = true; _baseScale = transform.localScale; SetGrowth(sproutGrowth); Sprouted?.Invoke(this); }

        /// <summary>Skip the sprout and growth: the plant stands fully grown (level-authored plants).</summary>
        public void GrowInstantly() { EndSprout(); IsGrowing = false; IsGrown = true; _t = 1f; SetGrowth(1f); if (kind == PlantKind.Bridge) BridgePods.Hang(this, true); }

        public void StartGrowing() { if (!IsGrown && !IsGrowing) { EndSprout(); IsGrowing = true; GrowthStarted?.Invoke(this); if (kind == PlantKind.Bridge) BridgePods.Hang(this, false); } }

        // a sprout waiting for water bounces twice every few seconds, so it reads as alive and asking
        bool _sprout; Vector3 _baseScale; float _sproutPhase;
        const float SproutEvery = 2.8f, SproutBounce = 0.16f;

        void EndSprout() { if (_sprout) { _sprout = false; transform.localScale = _baseScale; } }

        void Update()
        {
            if (_sprout && !IsGrowing && !IsGrown)
            {
                if (_renderers.Length > 0 && _renderers[0] != null && !_renderers[0].isVisible) return;
                _sproutPhase = Mathf.Repeat(_sproutPhase + Time.deltaTime / SproutEvery, 1f);
                float q = _sproutPhase / 0.3f;   // the two bounces take the first 30 % of the cycle, then it stands still
                float bump = q < 1f ? Mathf.Abs(Mathf.Sin(q * Mathf.PI * 2f)) * (1f - q) : 0f;
                transform.localScale = _baseScale * (1f + SproutBounce * bump);
                return;
            }
            if (_squashT >= 0f) Squash();
            if (IsGrown && kind == PlantKind.Ladder) Bend();
            if (IsGrown && kind == PlantKind.Bridge) Sag();
            if (!IsGrowing) return;
            _t += Time.deltaTime / Mathf.Max(0.01f, growSeconds);
            float k = Mathf.Clamp01(_t);
            SetGrowth(Mathf.Lerp(sproutGrowth, 1f, curve.Evaluate(k)));
            if (k >= 1f) { IsGrowing = false; IsGrown = true; Grown?.Invoke(this); }
        }

        void SetGrowth(float g)
        {
            Growth = g;
            foreach (var r in _renderers)
            {
                r.GetPropertyBlock(_mpb);
                _mpb.SetFloat(GrowthId, g);
                r.SetPropertyBlock(_mpb);
            }
            for (int i = 0; i < _cols.Count; i++)
                _cols[i].enabled = g >= 0.999f || (i + 1f) / _cols.Count <= g - 0.02f;
            foreach (var cv in _climbVolumes) cv.enabled = g >= 0.999f;
            if (g <= sproutGrowth + 0.0001f) foreach (var c in _cols) c.enabled = false;
        }
    }
}
