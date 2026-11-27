using System.Collections.Generic;
using UnityEngine;

namespace PlantGame.Core
{
    /// <summary>
    /// Marks a group of renderers outside the islands' Scenery roots that turns see-through whenever any of it covers the view: the held glide leaf,
    /// and the seed patches (parachute leaf plant, vine grove, beanstalk poles), which fade as one piece. Player.CameraOcclusionFade tests the group
    /// against its view rays every check. Being a non-Still component, it also keeps WorldOptimizer from merging the group into an island mesh.
    /// Pickups (WorldItem), particles and lines under it are left alone.
    /// </summary>
    public class FadeWhenBlocking : MonoBehaviour
    {
        public float alpha = 0.25f;               // alpha while it blocks the view
        public static readonly HashSet<FadeWhenBlocking> All = new HashSet<FadeWhenBlocking>();
        readonly List<Renderer> _renderers = new List<Renderer>();
        float _collectedAt = -1f;

        void OnEnable() { All.Add(this); }
        void OnDisable() { All.Remove(this); }

        /// <summary>The group's mesh renderers (collected again every few seconds: a seed patch grows a bud now and then).</summary>
        public List<Renderer> Renderers
        {
            get
            {
                if (_collectedAt < 0f || Time.time - _collectedAt > 3f)
                {
                    _collectedAt = Time.time; _renderers.Clear();
                    foreach (var r in GetComponentsInChildren<MeshRenderer>())
                        if (r.GetComponentInParent<Inventory.WorldItem>() == null) _renderers.Add(r);
                }
                return _renderers;
            }
        }
    }
}
