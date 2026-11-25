using UnityEngine;

namespace PlantGame.Core
{
    /// <summary>
    /// The Heart Tree's heart once it wakes: a double beat (lub-dub) about once a second, a small swell of the heart and a flare of its
    /// light with each beat. Unscaled time, so it keeps beating behind the results screen.
    /// </summary>
    public class HeartBeat : MonoBehaviour
    {
        public Vector3 baseScale = Vector3.one;
        public Light glow;
        public float period = 1.05f;
        float _t, _glowBase = -1f;

        void Update()
        {
            _t += Time.unscaledDeltaTime;
            float ph = Mathf.Repeat(_t, period);
            float pulse = Mathf.Exp(-Mathf.Pow((ph - 0.08f) / 0.05f, 2f)) + 0.6f * Mathf.Exp(-Mathf.Pow((ph - 0.3f) / 0.05f, 2f));
            float appear = Mathf.Clamp01(_t / 0.5f);   // a returned Heart grows into the cradle first
            transform.localScale = baseScale * (appear * (1f + 0.12f * pulse));
            if (glow != null)
            {
                if (_glowBase < 0f) _glowBase = glow.intensity;
                glow.intensity = _glowBase * (0.75f + 0.6f * pulse) * appear;
            }
        }
    }
}
