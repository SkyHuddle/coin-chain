using UnityEngine;

namespace CoinChain.Game
{
    /// <summary>
    /// Procedural sounds (AudioClip.Create, no assets), tuned for phone speakers: soft attacks (no clicks), mid-high
    /// fundamentals that small speakers reproduce, modest levels with headroom when several play at once.
    /// Browser audio unlock: the page template resumes every AudioContext on the first tap / click / key (see index.html).
    /// </summary>
    public sealed class Sfx : MonoBehaviour
    {
        const int Rate = 44100;
        AudioClip tick, clink, chime, buzz, cancel, pop;
        AudioSource[] pool;
        int next;
        public bool Muted;

        static float Env(float t, float attack, float decay) { return Mathf.Min(1f, t / attack) * Mathf.Exp(-t * decay); }
        static float Sin(float f, float t) { return Mathf.Sin(2f * Mathf.PI * f * t); }

        void Awake()
        {
            // chain tick: a short glassy "tock" (fundamental + octave), 3 ms attack so it never clicks
            tick = Make("tick", 0.09f, t => Env(t, 0.003f, 46f) * (0.55f * Sin(1046.5f, t) + 0.22f * Sin(2093f, t) + 0.08f * Sin(3140f, t)));
            // merge: two-coin clink, inharmonic partials with a soft body
            clink = Make("clink", 0.42f, t =>
                0.34f * Env(t, 0.002f, 10f) * Sin(1568f, t) + 0.2f * Env(t, 0.002f, 14f) * Sin(2350f, t + 0.0003f) +
                0.1f * Env(t, 0.002f, 20f) * Sin(3720f, t) + 0.22f * Env(t, 0.004f, 26f) * Sin(330f, t) +
                0.18f * Env(t - 0.045f, 0.002f, 13f) * (t > 0.045f ? Sin(1976f, t) : 0f));
            // bar: bell arpeggio C6 E6 G6 C7, 55 ms apart
            chime = Make("chime", 1.25f, t =>
            {
                float s = 0f;
                float[] f = { 1046.5f, 1318.5f, 1568f, 2093f };
                for (int k = 0; k < f.Length; k++)
                {
                    float tt = t - k * 0.055f;
                    if (tt < 0f) continue;
                    s += 0.19f * Env(tt, 0.004f, 3.4f) * (Sin(f[k], tt) + 0.3f * Sin(f[k] * 2.01f, tt) + 0.1f * Sin(f[k] * 3.02f, tt));
                }
                return s;
            });
            // cap reached: a soft low "bonk" (triangle-ish), not a harsh buzz
            buzz = Make("buzz", 0.16f, t => 0.32f * Env(t, 0.006f, 16f) * (Sin(196f, t) + 0.33f * Sin(588f, t)));
            cancel = Make("cancel", 0.12f, t => 0.22f * Env(t, 0.004f, 24f) * Sin(Mathf.Lerp(660f, 440f, t / 0.12f), t));
            pop = Make("pop", 0.1f, t => 0.2f * Env(t, 0.003f, 36f) * Sin(Mathf.Lerp(520f, 880f, t / 0.1f), t));
            pool = new AudioSource[8];
            for (int k = 0; k < pool.Length; k++)
            {
                pool[k] = gameObject.AddComponent<AudioSource>();
                pool[k].playOnAwake = false;
                pool[k].spatialBlend = 0f;
            }
            AudioListener.volume = 0.85f;
        }

        static AudioClip Make(string name, float seconds, System.Func<float, float> f)
        {
            int n = Mathf.CeilToInt(seconds * Rate);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float fade = i > n - 256 ? (n - i) / 256f : 1f;
                data[i] = Mathf.Clamp(f(t) * fade, -1f, 1f);
            }
            var clip = AudioClip.Create(name, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        void Play(AudioClip c, float pitch, float vol)
        {
            if (Muted || c == null) return;
            var src = pool[next];
            next = (next + 1) % pool.Length;
            src.pitch = pitch;
            src.PlayOneShot(c, vol);
        }

        /// <summary>Coin added to the chain; rises a whole tone per coin (capped an octave and a half up).</summary>
        public void Tick(int index) { Play(tick, Mathf.Pow(2f, Mathf.Min(index, 9) * 2f / 12f), 0.7f); }
        public void Clink(int value) { Play(clink, value >= 25 ? 0.9f : value >= 10 ? 1f : 1.08f, 0.8f); }
        /// <summary>Bar banked; the arpeggio climbs with the streak and gains an octave layer from streak 2.</summary>
        public void Chime(int streak)
        {
            int s = Mathf.Clamp(streak, 1, 6);
            Play(chime, Mathf.Pow(2f, (s - 1) * 2f / 12f), 0.7f);
            if (s >= 2) Play(chime, Mathf.Pow(2f, ((s - 1) * 2f + 12f) / 12f), 0.18f + 0.04f * s);
        }
        public void Buzz() { Play(buzz, 1f, 0.8f); }
        public void Cancel() { Play(cancel, 1f, 0.7f); }
        public void Pop() { Play(pop, 1f, 0.7f); }
    }
}
