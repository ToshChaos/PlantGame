using UnityEngine;
using UnityEngine.Serialization;
using PlantGame.Inventory;
using PlantGame.Plants;

namespace PlantGame.Core
{
    /// <summary>
    /// A soil patch (planting spot): accepts a seed with E, shows a sprout,
    /// grows the baked plant when watered. A bridge is turned to point along `growDirection` and nudged so its two ends sit
    /// about level with the start floor.
    /// </summary>
    public class SoilPatch : MonoBehaviour, IUsableTarget, IWaterable
    {
        public bool planted, watered;
        public int useCount;
        public PlantKind kind = PlantKind.Bridge;
        [Tooltip("Only this item id plants here (empty = any seed).")]
        public string acceptedItemId;
        [Tooltip("Baked Plant_<Kind>_NN prefabs; one is picked per plant.")]
        [FormerlySerializedAs("bridgePrefabs")] public GameObject[] plantPrefabs;
        [Tooltip("-1 = cycle through the prefabs, else always this index.")]
        public int variantIndex = -1;
        [Tooltip("Bridge: direction it grows. Ladder: direction the climber's side (and the top pad) faces. Platform: direction of the last pad.")]
        public Vector3 growDirection = Vector3.right;
        [Tooltip("Where the bridge anchor is placed, relative to this object's pivot (floor level + a hair).")]
        public Vector3 spawnOffset = new Vector3(0f, -0.1f, 0f);

        [Tooltip("Bridge: stretch the plant along its length so the tip is this far from the anchor (0 = as baked).")]
        public float bridgeReach;
        [Tooltip("Bridge: height of the tip above the anchor (the bridge slopes up or down; far lower ends are a short drop).")]
        public float bridgeRise;

        [Tooltip("Motes in the wanted seed's colour over the empty bed (WorldGenerator.DressSoil). They stop once a seed is in, and while the bed is frozen.")]
        public ParticleSystem hint;

        // each vine bridge flowers in its own colour (picked from where its bed lies, so a level always shows the same ones)
        static readonly Color[] BridgeFlowers = { new Color(0.949f, 0.784f, 0.294f), new Color(0.96f, 0.56f, 0.72f), new Color(0.74f, 0.62f, 0.97f), new Color(0.55f, 0.82f, 0.98f), new Color(1f, 0.62f, 0.38f) };

        [Tooltip("Snow levels: frozen soil takes no seed until a Heat Seed (E) thaws it.")] public bool frozen;
        PlantInstance _plant; Material _thawedMat, _iceMat;

        public void Freeze()
        {
            var r = GetComponent<Renderer>(); if (r == null) return;
            frozen = true; if (_iceMat == null || r.sharedMaterial != _iceMat) _thawedMat = r.sharedMaterial;
            if (_iceMat == null) _iceMat = new Material(_thawedMat) { hideFlags = HideFlags.DontSave };
            var c = new Color(0.82f, 0.92f, 1f); _iceMat.SetColor("_BaseColor", c); _iceMat.SetColor("_Color", c);
            r.sharedMaterial = _iceMat;
            if (hint != null) hint.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        void OnDestroy() { if (_iceMat != null) Destroy(_iceMat); }   // DontSave: a scene unload would not free it

        public bool CanUseItem(ItemDefinition item, GameObject actor)
        {
            if (planted || item == null) return false;
            if (frozen) return item.id == "heat_seed";
            return item.kind == ItemKind.Seed && (string.IsNullOrEmpty(acceptedItemId) || item.id == acceptedItemId);
        }

        public void UseItem(ItemDefinition item, GameObject actor)
        {
            if (frozen)
            {
                frozen = false; var tr = GetComponent<Renderer>(); if (tr != null && _thawedMat != null) tr.sharedMaterial = _thawedMat;
                if (_iceMat != null) { Destroy(_iceMat); _iceMat = null; }
                GameEvents.RaiseHint("The soil thaws: you can plant here now");
                if (hint != null) hint.Play();
                return;
            }
            planted = true; useCount++;
            if (hint != null) hint.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            StartCoroutine(Vanish());
            if (plantPrefabs != null && plantPrefabs.Length > 0)
                _plant = Spawn(plantPrefabs[(variantIndex >= 0 ? variantIndex : useCount - 1) % plantPrefabs.Length]);
            if (kind == PlantKind.Collector) { watered = true; if (_plant != null) _plant.StartGrowing(); DisableCollider(); }
            else if (kind == PlantKind.Platform && WeatherState.RainWaters) Water(actor);   // the rain waters mushrooms
        }

        void Update()
        {
            if (planted && !watered && kind == PlantKind.Platform && WeatherState.RainWaters) Water(null);   // rain starts after planting
        }

        /// <summary>Level-authored dew patch: the Water Collector stands grown at once and holds one charge it never refills.</summary>
        public void PlantSingleUse(bool refills = false)
        {
            if (planted || plantPrefabs == null || plantPrefabs.Length == 0) return;
            planted = true; watered = true; useCount++;
            if (hint != null) hint.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            _plant = Spawn(plantPrefabs[Mathf.Max(0, variantIndex) % plantPrefabs.Length]);
            DisableCollider();
            if (_plant == null) return;   // the soil patch stays as the plant's base, like the planter on the next island
            _plant.GrowInstantly();
            var wc = _plant.GetComponent<WaterCollector>(); if (wc != null) wc.MakeOneShot(refills);
        }

        public bool NeedsWater => planted && !watered && kind != PlantKind.Collector && !(kind == PlantKind.Platform && WeatherState.RainWaters);   // collectors grow without water

        public void Water(GameObject actor)
        {
            watered = true;
            if (_plant != null) _plant.StartGrowing();
            DisableCollider();
        }

        PlantInstance Spawn(GameObject prefab)
        {
            var go = Instantiate(prefab, transform.position + spawnOffset, Quaternion.identity);
            var anchor = Find(go.transform, "Anchor"); var tip = Find(go.transform, "Tip");
            if (kind == PlantKind.Bridge && bridgeReach > 0f && anchor != null && tip != null)
            {
                var along = tip.position - anchor.position; along.y = 0f;
                // longer / shorter, not wider; a tilted bridge is longer along its slope so its horizontal reach stays bridgeReach
                if (along.magnitude > 0.5f) go.transform.localScale = new Vector3(1f, 1f, Mathf.Sqrt(bridgeReach * bridgeReach + bridgeRise * bridgeRise) / along.magnitude);
            }
            if (kind == PlantKind.Collector)
            {
                go.transform.rotation = Quaternion.Euler(0, Random.Range(0f, 360f), 0);   // upright, any yaw: it does not point anywhere
                go.transform.localScale = Vector3.one * 0.75f;   // the Water Collector is a smaller plant than baked
            }
            else if (kind == PlantKind.Ladder)
            {
                Vector3 f = growDirection; f.y = 0f;
                go.transform.rotation = Quaternion.LookRotation(f.normalized, Vector3.up);   // prefab forward (+Z) = climber side
            }
            else if (kind == PlantKind.Platform && anchor != null && tip != null)
            {
                // yaw so the last pad (Tip) lies along growDirection; no tilt
                Vector3 d = tip.position - anchor.position; d.y = 0f;
                go.transform.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(d, growDirection.normalized, Vector3.up), Vector3.up);
            }
            else if (anchor != null && tip != null)
            {
                Vector3 d = tip.position - anchor.position; d.y = 0f;
                go.transform.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(d, growDirection.normalized, Vector3.up), Vector3.up);
                // tilt a few degrees around the anchor so the tip ends level with the start, then put the anchor back
                Vector3 full = tip.position - anchor.position, level = full; level.y = bridgeRise;   // 0 = tip level with the start
                Vector3 pivot = anchor.position;
                go.transform.rotation = Quaternion.FromToRotation(full, level) * go.transform.rotation;
                go.transform.position += pivot - anchor.position;
            }
            // the plant (sprout and grown) rides with the island it is planted on: islands bob up and down (FloatBob)
            var bob = GetComponentInParent<PlantGame.World.FloatBob>();
            var host = bob != null ? bob.transform : transform.parent;
            if (host != null) go.transform.SetParent(host, true);
            InteractionSensor.Forget();   // new colliders under the island: nothing remembered about this spot may be stale
            var p = go.GetComponent<PlantInstance>();
            if (p != null)
            {
                p.kind = kind; p.ShowSprout();
                if (kind == PlantKind.Bridge) p.SetFlowerColor(BridgeFlowers[Mathf.Abs(Mathf.RoundToInt(transform.position.x * 7.3f + transform.position.z * 13.1f)) % BridgeFlowers.Length]);
            }
            return p;
        }

        static Transform Find(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
            return null;
        }

        /// <summary>The grow zone sinks into the ground and is gone once a seed is planted; its collider stays until the sprout is watered so F / E still find it.</summary>
        System.Collections.IEnumerator Vanish()
        {
            Vector3 a = transform.position, b = a + Vector3.down * 0.3f;
            for (float t = 0f; t < 1f; t += Time.deltaTime / 0.4f)
            {
                transform.position = Vector3.Lerp(a, b, t * t);
                yield return null;
            }
            var r = GetComponent<Renderer>();
            if (r != null) r.enabled = false;
        }

        void DisableCollider()
        {
            foreach (var c in GetComponents<Collider>()) c.enabled = false;
        }
    }
}
