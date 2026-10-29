using UnityEngine;

namespace DeathDebt.Environment
{
    /// <summary>
    /// Gate H soundscape, generated in code (original, no external audio): a looping industrial hum with ventilation air,
    /// one machinery clunk when the scene starts, and an occasional two-tone PA chime from a wall speaker.
    /// Never carries gameplay information; hazards stay readable with the sound off.
    /// </summary>
    public class EnvironmentAmbience : MonoBehaviour
    {
        [Range(0f, 1f)] public float ambienceVolume = 0.25f;
        [Range(0f, 1f)] public float paVolume = 0.35f;
        public Vector2 paIntervalSeconds = new Vector2(35f, 70f);
        [Range(0f, 1f)] public float startCueVolume = 0.4f;
        [Tooltip("PA chimes come from one of these, picked at random.")]
        public Transform[] paSpeakers;

        static AudioClip bedClip, chimeClip, clunkClip;
        AudioSource bed, cue, pa;
        float nextPa;

        void Start()
        {
            bed = gameObject.AddComponent<AudioSource>();
            bed.clip = Bed();
            bed.loop = true;
            bed.spatialBlend = 0f;
            bed.volume = ambienceVolume;
            bed.Play();

            cue = gameObject.AddComponent<AudioSource>();
            cue.spatialBlend = 0f;
            if (startCueVolume > 0f) cue.PlayOneShot(Clunk(), startCueVolume);

            var paGo = new GameObject("PA Source");
            paGo.transform.SetParent(transform, false);
            pa = paGo.AddComponent<AudioSource>();
            pa.spatialBlend = 0.6f;
            pa.minDistance = 8f;
            pa.maxDistance = 40f;
            nextPa = Time.time + Random.Range(8f, 15f);
        }

        void Update()
        {
            if (bed != null) bed.volume = ambienceVolume;
            if (paVolume <= 0f || Time.time < nextPa) return;
            nextPa = Time.time + Random.Range(paIntervalSeconds.x, Mathf.Max(paIntervalSeconds.x, paIntervalSeconds.y));
            if (paSpeakers != null && paSpeakers.Length > 0)
            {
                var speaker = paSpeakers[Random.Range(0, paSpeakers.Length)];
                if (speaker != null) pa.transform.position = speaker.position;
            }
            pa.PlayOneShot(Chime(), paVolume);
        }

        static int Rate => AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 44100;

        /// <summary>8 s seamless loop: 50 Hz mains hum with harmonics, slowly breathing, over low-passed ventilation noise.</summary>
        public static AudioClip Bed()
        {
            if (bedClip != null) return bedClip;
            int rate = Rate, n = rate * 8, fade = rate / 2;
            var noise = Brown(n + fade, rate, 7, 0.02f);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                float breathe = 1f + 0.2f * Mathf.Sin(2f * Mathf.PI * 0.25f * t);
                float hum = (0.10f * Mathf.Sin(2f * Mathf.PI * 50f * t) + 0.05f * Mathf.Sin(2f * Mathf.PI * 100f * t)
                             + 0.025f * Mathf.Sin(2f * Mathf.PI * 150f * t)) * breathe;
                float air = noise[i];
                if (i < fade) air = Mathf.Lerp(noise[n + i], noise[i], (float)i / fade); // loop seam
                float whoosh = 0.7f + 0.3f * Mathf.Sin(2f * Mathf.PI * 0.125f * t);
                data[i] = hum + 0.35f * air * whoosh;
            }
            Normalize(data, 0.6f);
            bedClip = AudioClip.Create("EnvironmentBed_Procedural", n, 1, rate, false);
            bedClip.SetData(data, 0);
            return bedClip;
        }

        /// <summary>Two-tone PA chime (E5 then C5) through a narrow "loudspeaker" band, with a little line hiss.</summary>
        public static AudioClip Chime()
        {
            if (chimeClip != null) return chimeClip;
            int rate = Rate, n = (int)(rate * 1.6f);
            var data = new float[n];
            var rng = new System.Random(11);
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                float s = Note(t, 0f, 659.25f) + Note(t, 0.45f, 523.25f);
                data[i] = s + 0.015f * (float)(rng.NextDouble() * 2.0 - 1.0) * (t < 1.4f ? 1f : 0f);
            }
            BandPass(data, rate, 300f, 3200f);
            Normalize(data, 0.7f);
            chimeClip = AudioClip.Create("EnvironmentPaChime_Procedural", n, 1, rate, false);
            chimeClip.SetData(data, 0);
            return chimeClip;
        }

        /// <summary>Heavy machinery clunk: a falling low thump, a short air burst and a decaying metallic ring.</summary>
        public static AudioClip Clunk()
        {
            if (clunkClip != null) return clunkClip;
            int rate = Rate, n = (int)(rate * 1.8f);
            var air = Brown(n, rate, 3, 0.05f);
            var data = new float[n];
            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                phase += 2f * Mathf.PI * Mathf.Lerp(70f, 38f, Mathf.Clamp01(t / 0.6f)) / rate;
                float thump = Mathf.Sin(phase) * Mathf.Exp(-t * 3.5f);
                float burst = air[i] * Mathf.Exp(-t * 9f);
                float ring = (Mathf.Sin(2f * Mathf.PI * 311f * t) + 0.6f * Mathf.Sin(2f * Mathf.PI * 523f * t)
                              + 0.4f * Mathf.Sin(2f * Mathf.PI * 891f * t)) * 0.12f * Mathf.Exp(-t * 6f);
                data[i] = thump + 0.8f * burst + ring;
            }
            Normalize(data, 0.8f);
            clunkClip = AudioClip.Create("EnvironmentClunk_Procedural", n, 1, rate, false);
            clunkClip.SetData(data, 0);
            return clunkClip;
        }

        static float Note(float t, float start, float freq)
        {
            float u = t - start;
            if (u < 0f) return 0f;
            float env = Mathf.Min(1f, u / 0.01f) * Mathf.Exp(-u * 3f);
            return env * (Mathf.Sin(2f * Mathf.PI * freq * u) + 0.3f * Mathf.Sin(4f * Mathf.PI * freq * u));
        }

        /// <summary>Deterministic brown-ish noise (leaky integrated white noise), roughly unit amplitude.</summary>
        static float[] Brown(int n, int rate, int seed, float step)
        {
            var rng = new System.Random(seed);
            var data = new float[n];
            float v = 0f, leak = 1f - 20f / rate;
            for (int i = 0; i < n; i++)
            {
                v = v * leak + step * (float)(rng.NextDouble() * 2.0 - 1.0);
                data[i] = v;
            }
            Normalize(data, 1f);
            return data;
        }

        static void BandPass(float[] data, int rate, float low, float high)
        {
            float hpA = 1f / (1f + 2f * Mathf.PI * low / rate), lpA = 2f * Mathf.PI * high / rate / (1f + 2f * Mathf.PI * high / rate);
            float prevIn = 0f, hp = 0f, lp = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                hp = hpA * (hp + data[i] - prevIn);
                prevIn = data[i];
                lp += lpA * (hp - lp);
                data[i] = lp;
            }
        }

        static void Normalize(float[] data, float peak)
        {
            float max = 0f;
            foreach (var s in data) max = Mathf.Max(max, Mathf.Abs(s));
            if (max <= 0f) return;
            float k = peak / max;
            for (int i = 0; i < data.Length; i++) data[i] *= k;
        }
    }
}
