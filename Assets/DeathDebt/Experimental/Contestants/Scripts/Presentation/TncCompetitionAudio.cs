using System;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-007 procedural competition audio (no imported clips). All values marked TEMP are provisional,
    /// not HCD-approved. Singleton scene object: TncCompetitionAudio.Ensure(); then TncCompetitionAudio.Play(cue, at).
    /// Clips are synthesized once (lazily) at 22.05 kHz mono and cached; ~2.5 MB of float PCM in total.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TncCompetitionAudio : MonoBehaviour
    {
        public enum Cue
        {
            CountdownBeep, GoHorn, CollapseWarning, CollapseTick, CollapseDrop, CannonTelegraph, CannonLaunch,
            Impact, QualifyFanfare, QualifyFanfareFirst, CashDing, DigStrike, BlockBreak, ChestDiscovered,
            ChestOpen, CrowdCheer, CrowdGasp
        }

        // ---- Public tuning (0-1) ----
        [Range(0f, 1f)] public float master = 1f;   // TEMP
        [Range(0f, 1f)] public float sfx = 1f;      // TEMP
        [Range(0f, 1f)] public float music = 0.16f; // TEMP default bed volume
        public bool muted;

        // ---- TEMP constants ----
        const int SR = 22050;               // TEMP sample rate for every clip
        const int PoolSize = 8;             // TEMP
        const float MinDist = 4f, MaxDist = 45f; // TEMP linear rolloff
        const float Bpm = 124f;             // TEMP
        const int MusicBars = 8;            // TEMP
        const float OtherContestantGain = 0.55f; // TEMP: AI qualify/claim cues are quieter than the human's

        // Per-cue base gain (TEMP) so cues sit together without per-call volume juggling.
        static readonly float[] CueGain =
        {
            0.55f, 0.70f, 0.55f, 0.35f, 0.85f, 0.50f, 0.70f,
            0.80f, 0.65f, 0.80f, 0.55f, 0.60f, 0.65f, 0.55f,
            0.60f, 0.75f, 0.60f
        };

        static TncCompetitionAudio inst;

        readonly System.Random rng = new System.Random(7007); // single RNG (generation + pitch variation)
        readonly AudioClip[] clips = new AudioClip[Enum.GetValues(typeof(Cue)).Length];
        AudioClip musicClip;
        AudioSource[] pool;
        float[] poolStart;
        AudioSource musicSrc;
        bool musicOn;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { inst = null; }

        // ------------------------------------------------------------------ lifecycle / API
        public static TncCompetitionAudio Ensure()
        {
            if (inst != null) return inst;
            var found = FindFirstObjectByType<TncCompetitionAudio>();
            if (found != null) { inst = found; found.BuildPool(); return found; }
            var go = new GameObject("TncCompetitionAudio");
            return go.AddComponent<TncCompetitionAudio>(); // Awake sets inst
        }

        /// <summary>No-op when Ensure() has not been called (never throws).</summary>
        public static void Play(Cue cue, Vector3? at = null, float volume = 1f)
        {
            if (inst == null) return;
            try { inst.PlayInternal(cue, at, volume); } catch (Exception e) { Debug.LogWarning("[TncAudio] " + e.Message); }
        }

        public static void SetMusic(bool on)
        {
            if (inst == null) return;
            try { inst.SetMusicInternal(on); } catch (Exception e) { Debug.LogWarning("[TncAudio] " + e.Message); }
        }

        /// <summary>Optional: generate every clip now (avoids a first-play hitch of a few ms).</summary>
        public void Prewarm()
        {
            foreach (Cue c in Enum.GetValues(typeof(Cue))) GetClip(c);
        }

        void Awake()
        {
            if (inst != null && inst != this) { Destroy(this); return; }
            inst = this;
            BuildPool();
        }

        void OnEnable()
        {
            TreasureDig.OnStrike += HandleStrike;
            TreasureDig.OnDiscovered += HandleDiscovered;
            TreasureDig.OnClaimed += HandleClaimed;
            Level02Controller.OnQualified += HandleQualified;
        }

        void OnDisable()
        {
            TreasureDig.OnStrike -= HandleStrike;
            TreasureDig.OnDiscovered -= HandleDiscovered;
            TreasureDig.OnClaimed -= HandleClaimed;
            Level02Controller.OnQualified -= HandleQualified;
        }

        void OnDestroy() { if (inst == this) inst = null; }

        void Update()
        {
            if (musicSrc == null) return;
            musicSrc.volume = muted ? 0f : Mathf.Clamp01(master * music);
        }

        void BuildPool()
        {
            if (pool != null) return;
            pool = new AudioSource[PoolSize];
            poolStart = new float[PoolSize];
            for (int i = 0; i < PoolSize; i++)
            {
                var g = new GameObject("sfx" + i);
                g.transform.SetParent(transform, false);
                var s = g.AddComponent<AudioSource>();
                s.playOnAwake = false; s.loop = false; s.spatialBlend = 0f;
                s.rolloffMode = AudioRolloffMode.Linear; s.minDistance = MinDist; s.maxDistance = MaxDist;
                s.dopplerLevel = 0f;
                pool[i] = s;
            }
            var m = new GameObject("music");
            m.transform.SetParent(transform, false);
            musicSrc = m.AddComponent<AudioSource>();
            musicSrc.playOnAwake = false; musicSrc.loop = true; musicSrc.spatialBlend = 0f; musicSrc.volume = 0f;
        }

        // ------------------------------------------------------------------ event handlers (2D unless a position exists)
        void HandleStrike(TreasureDig d, Vector3 pos, bool removal)
        {
            PlayInternal(Cue.DigStrike, pos, 1f);
            if (removal) PlayInternal(Cue.BlockBreak, pos, 1f);
        }

        void HandleDiscovered(TreasureDig d, TreasureDigRules.Chest c, string who)
        {
            float v = who == Level02Controller.HumanId ? 1f : OtherContestantGain;
            PlayInternal(Cue.ChestDiscovered, null, v);
            PlayInternal(Cue.CrowdGasp, null, v);
        }

        void HandleClaimed(TreasureDig d, TreasureDigRules.Chest c, string who)
        {
            float v = who == Level02Controller.HumanId ? 1f : OtherContestantGain;
            PlayInternal(Cue.ChestOpen, null, v);
            PlayInternal(Cue.CashDing, null, v);
            PlayInternal(Cue.CrowdCheer, null, v);
        }

        void HandleQualified(Level02Controller lv, string who, int position)
        {
            float v = who == Level02Controller.HumanId ? 1f : OtherContestantGain;
            PlayInternal(position == 1 ? Cue.QualifyFanfareFirst : Cue.QualifyFanfare, null, v);
            PlayInternal(Cue.CrowdCheer, null, v);
        }

        // ------------------------------------------------------------------ playback
        void PlayInternal(Cue cue, Vector3? at, float volume)
        {
            if (muted || pool == null) return;
            var clip = GetClip(cue);
            if (clip == null) return;

            int idx = -1; float oldest = float.MaxValue; int oldestIdx = 0;
            for (int i = 0; i < pool.Length; i++)
            {
                if (!pool[i].isPlaying) { idx = i; break; }
                if (poolStart[i] < oldest) { oldest = poolStart[i]; oldestIdx = i; }
            }
            if (idx < 0) idx = oldestIdx; // steal the oldest voice

            var s = pool[idx];
            s.Stop();
            s.clip = clip;
            s.pitch = PitchFor(cue);
            s.volume = Mathf.Clamp01(master * sfx * volume * CueGain[(int)cue]);
            if (at.HasValue) { s.transform.position = at.Value; s.spatialBlend = 1f; }
            else s.spatialBlend = 0f;
            poolStart[idx] = Time.realtimeSinceStartup;
            s.Play();
        }

        // TEMP pitch variation (uses the single System.Random field)
        float PitchFor(Cue cue)
        {
            switch (cue)
            {
                case Cue.DigStrike: return 0.85f + (float)rng.NextDouble() * 0.40f;
                case Cue.BlockBreak: return 0.92f + (float)rng.NextDouble() * 0.16f;
                case Cue.Impact: return 0.92f + (float)rng.NextDouble() * 0.16f;
                case Cue.CrowdCheer: return 0.96f + (float)rng.NextDouble() * 0.08f;
                default: return 1f;
            }
        }

        void SetMusicInternal(bool on)
        {
            musicOn = on;
            if (musicSrc == null) return;
            if (on)
            {
                if (musicClip == null) musicClip = BuildMusic();
                musicSrc.clip = musicClip;
                musicSrc.volume = muted ? 0f : Mathf.Clamp01(master * music);
                if (!musicSrc.isPlaying) musicSrc.Play();
            }
            else if (musicSrc.isPlaying) musicSrc.Stop();
        }

        // ------------------------------------------------------------------ clip cache
        AudioClip GetClip(Cue cue)
        {
            int i = (int)cue;
            if (clips[i] != null) return clips[i];
            float[] d = Synthesize(cue);
            if (d == null) return null;
            Normalize(d, 0.9f);
            clips[i] = Make("tnc_" + cue, d);
            return clips[i];
        }

        static AudioClip Make(string name, float[] data)
        {
            var c = AudioClip.Create(name, data.Length, 1, SR, false);
            c.SetData(data, 0);
            return c;
        }

        // ------------------------------------------------------------------ synthesis (TEMP timings/frequencies)
        const float Tau = 6.2831853f;
        enum Wave { Sine, Square, Saw }

        float[] Synthesize(Cue cue)
        {
            float[] b;
            switch (cue)
            {
                case Cue.CountdownBeep:
                    b = Buf(0.16f); Tone(b, 0, 0.16f, 880f, 880f, 0.9f, 14f, Wave.Sine); return b;
                case Cue.GoHorn:
                    b = Buf(0.75f);
                    Tone(b, 0, 0.75f, 392f, 392f, 0.5f, 1.2f, Wave.Saw);
                    Tone(b, 0, 0.75f, 494f, 494f, 0.4f, 1.2f, Wave.Saw);
                    Tone(b, 0, 0.75f, 587f, 587f, 0.4f, 1.2f, Wave.Saw); return b;
                case Cue.CollapseWarning: // 2-tone klaxon, 4 alternations
                    b = Buf(1.0f);
                    for (int i = 0; i < 4; i++)
                        Tone(b, i * 0.25f, 0.24f, i % 2 == 0 ? 740f : 554f, i % 2 == 0 ? 740f : 554f, 0.7f, 2f, Wave.Square);
                    return b;
                case Cue.CollapseTick:
                    b = Buf(0.06f); Noise(b, 0, 0.06f, 0.8f, 0.6f, 0.6f, 0.05f, u => Mathf.Exp(-u * 8f));
                    Tone(b, 0, 0.04f, 1800f, 1800f, 0.4f, 60f, Wave.Sine); return b;
                case Cue.CollapseDrop: // low rumble
                    b = Buf(1.4f);
                    Noise(b, 0, 1.4f, 0.9f, 0.06f, 0.02f, 0f, u => Mathf.Min(1f, u * 20f) * Mathf.Exp(-u * 2.6f));
                    Tone(b, 0, 1.4f, 52f, 34f, 0.7f, 2.2f, Wave.Sine); return b;
                case Cue.CannonTelegraph: // rising whine with tremolo
                    b = Buf(0.5f); Tone(b, 0, 0.5f, 220f, 660f, 0.6f, 0.5f, Wave.Saw, 18f); return b;
                case Cue.CannonLaunch:
                    b = Buf(0.6f);
                    Noise(b, 0, 0.6f, 0.9f, 0.5f, 0.08f, 0.01f, u => Mathf.Exp(-u * 6f));
                    Tone(b, 0, 0.5f, 140f, 40f, 0.9f, 6f, Wave.Sine); return b;
                case Cue.Impact: // thud
                    b = Buf(0.28f);
                    Tone(b, 0, 0.28f, 120f, 48f, 1f, 14f, Wave.Sine);
                    Noise(b, 0, 0.1f, 0.5f, 0.2f, 0.02f, 0f, u => Mathf.Exp(-u * 8f)); return b;
                case Cue.QualifyFanfare:
                    b = Buf(0.9f);
                    Arp(b, new[] { 523.25f, 659.25f, 783.99f, 1046.5f }, 0.08f, 0.5f, 0.6f);
                    Chord(b, 0.32f, 0.55f, new[] { 523.25f, 659.25f, 783.99f, 1046.5f }, 0.3f, 5f); return b;
                case Cue.QualifyFanfareFirst:
                    b = Buf(1.7f);
                    Arp(b, new[] { 523.25f, 659.25f, 783.99f, 1046.5f, 1318.5f, 1568f }, 0.075f, 0.6f, 0.6f);
                    Chord(b, 0.48f, 1.2f, new[] { 523.25f, 659.25f, 783.99f, 1046.5f, 1568f }, 0.28f, 2.6f);
                    Chord(b, 0.48f, 1.2f, new[] { 262f, 330f, 392f }, 0.25f, 2.2f); // octave-below weight
                    Tone(b, 0.55f, 1.0f, 2093f, 2093f, 0.15f, 3f, Wave.Sine, 9f); return b; // shimmer
                case Cue.CashDing:
                    b = Buf(0.55f);
                    Tone(b, 0, 0.55f, 1568f, 1568f, 0.6f, 7f, Wave.Sine);
                    Tone(b, 0.07f, 0.48f, 2093f, 2093f, 0.5f, 8f, Wave.Sine); return b;
                case Cue.DigStrike: // short noisy thunk
                    b = Buf(0.13f);
                    Noise(b, 0, 0.13f, 0.8f, 0.3f, 0.04f, 0f, u => Mathf.Exp(-u * 9f));
                    Tone(b, 0, 0.12f, 190f, 90f, 0.7f, 25f, Wave.Sine); return b;
                case Cue.BlockBreak: // crackle + crumble
                    b = Buf(0.4f);
                    Noise(b, 0, 0.4f, 0.8f, 0.45f, 0.05f, 0f, u => Mathf.Exp(-u * 5f) * (0.55f + 0.45f * Mathf.Sin(u * 90f)));
                    Tone(b, 0, 0.18f, 150f, 60f, 0.6f, 14f, Wave.Sine); return b;
                case Cue.ChestDiscovered: // rising sting
                    b = Buf(0.7f);
                    Arp(b, new[] { 523.25f, 659.25f, 783.99f, 1046.5f }, 0.09f, 0.45f, 0.4f);
                    Tone(b, 0.3f, 0.4f, 1046.5f, 1568f, 0.35f, 5f, Wave.Sine); return b;
                case Cue.ChestOpen: // coin jingle
                    b = Buf(0.8f);
                    for (int i = 0; i < 7; i++)
                    {
                        float f = 1800f + (float)rng.NextDouble() * 1500f;
                        Tone(b, i * 0.055f + (float)rng.NextDouble() * 0.02f, 0.3f, f, f, 0.35f, 12f, Wave.Sine);
                    }
                    return b;
                case Cue.CrowdCheer: // band-filtered noise swell ~1.5 s
                    b = Buf(1.5f);
                    Noise(b, 0, 1.5f, 0.9f, 0.40f, 0.10f, 0f, u => Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Pow(u, 0.6f)), 1.5f) * (0.8f + 0.2f * Mathf.Sin(u * 120f)));
                    return b;
                case Cue.CrowdGasp:
                    b = Buf(0.7f);
                    Noise(b, 0, 0.7f, 0.9f, 0.18f, 0.25f, 0f, u => Mathf.Min(1f, u * 10f) * Mathf.Exp(-u * 3.5f)); // 0.18->0.30 sweep via Noise ramp
                    return b;
            }
            return null;
        }

        // Procedural music bed: 8 bars @124 BPM (about 15.5 s), mono 22.05 kHz, Am-F-C-G x2 bars each.
        AudioClip BuildMusic()
        {
            float spb = SR * 60f / Bpm;                      // samples per beat
            int total = Mathf.RoundToInt(spb * 4f * MusicBars);
            var b = new float[total];
            float[] roots = { 110f, 87.31f, 130.81f, 98f };
            float[][] chords =
            {
                new[] { 220f, 261.63f, 329.63f },
                new[] { 174.61f, 220f, 261.63f },
                new[] { 261.63f, 329.63f, 392f },
                new[] { 196f, 246.94f, 293.66f }
            };
            int[] octPat = { 1, 1, 2, 1, 1, 2, 1, 2 };
            float eighth = spb / 2f;
            for (int bar = 0; bar < MusicBars; bar++)
            {
                int ci = (bar / 2) % 4;
                for (int e = 0; e < 8; e++)
                {
                    int start = Mathf.RoundToInt((bar * 8 + e) * eighth);
                    // bass
                    AddAt(b, start, 0.2f, roots[ci] * octPat[e], 0.5f, 12f, Wave.Saw);
                    // hat: shaped noise, accented on offbeats
                    float hv = (e % 2 == 1) ? 0.22f : 0.10f;
                    AddHat(b, start, e == 7 ? 0.14f : 0.05f, hv, e == 7 ? 14f : 40f);
                    // chord stab on 8th-notes 3 and 6
                    if (e == 3 || e == 6)
                        for (int k = 0; k < 3; k++) AddAt(b, start, 0.16f, chords[ci][k], 0.14f, 14f, Wave.Square);
                }
            }
            Normalize(b, 0.8f);
            return Make("tnc_music_bed", b);
        }

        // ------------------------------------------------------------------ DSP helpers (generation time only; GC here is one-off)
        static float[] Buf(float sec) { return new float[Mathf.CeilToInt(sec * SR)]; }

        static void Normalize(float[] d, float peak)
        {
            float m = 0f;
            for (int i = 0; i < d.Length; i++) { float a = Mathf.Abs(d[i]); if (a > m) m = a; }
            if (m < 1e-5f) return;
            float g = peak / m;
            for (int i = 0; i < d.Length; i++) d[i] *= g;
        }

        static float WaveAt(Wave w, float ph)
        {
            switch (w)
            {
                case Wave.Square: return (Mathf.Sin(ph) + 0.333f * Mathf.Sin(3f * ph) + 0.2f * Mathf.Sin(5f * ph)) * 0.8f;
                case Wave.Saw: return (Mathf.Sin(ph) + 0.5f * Mathf.Sin(2f * ph) + 0.33f * Mathf.Sin(3f * ph) + 0.25f * Mathf.Sin(4f * ph)) * 0.55f;
                default: return Mathf.Sin(ph);
            }
        }

        // Adds a (possibly swept) tone with a 4 ms attack, exponential decay and a 10 ms release (no clicks).
        static void Tone(float[] b, float start, float dur, float f0, float f1, float amp, float decay, Wave w, float tremHz = 0f)
        {
            int s0 = Mathf.RoundToInt(start * SR), n = Mathf.RoundToInt(dur * SR);
            float ph = 0f;
            for (int i = 0; i < n && s0 + i < b.Length; i++)
            {
                float t = i / (float)SR, u = i / (float)n;
                float f = Mathf.Lerp(f0, f1, u);
                ph += Tau * f / SR;
                float env = Mathf.Min(1f, t / 0.004f) * Mathf.Exp(-t * decay) * Mathf.Min(1f, (dur - t) / 0.01f);
                float trem = tremHz > 0f ? 0.7f + 0.3f * Mathf.Sin(Tau * tremHz * t) : 1f;
                b[s0 + i] += WaveAt(w, ph) * amp * env * trem;
            }
        }

        static void AddAt(float[] b, int s0, float dur, float f, float amp, float decay, Wave w)
        {
            int n = Mathf.RoundToInt(dur * SR);
            float ph = 0f, dp = Tau * f / SR;
            for (int i = 0; i < n; i++)
            {
                int idx = s0 + i; if (idx >= b.Length) idx -= b.Length; // wrap so the loop seam stays seamless
                float t = i / (float)SR;
                float env = Mathf.Min(1f, t / 0.004f) * Mathf.Exp(-t * decay) * Mathf.Min(1f, (dur - t) / 0.01f);
                ph += dp;
                b[idx] += WaveAt(w, ph) * amp * env;
            }
        }

        void AddHat(float[] b, int s0, float dur, float amp, float decay)
        {
            int n = Mathf.RoundToInt(dur * SR);
            float prev = 0f;
            for (int i = 0; i < n; i++)
            {
                int idx = s0 + i; if (idx >= b.Length) idx -= b.Length;
                float x = (float)rng.NextDouble() * 2f - 1f;
                float hp = x - prev; prev = x; // crude high-pass (difference)
                float t = i / (float)SR;
                b[idx] += hp * amp * Mathf.Exp(-t * decay) * Mathf.Min(1f, (dur - t) / 0.004f);
            }
        }

        // Band-limited noise: one-pole low-pass (alpha a0->a1 linear across the clip) minus a slower low-pass (hp alpha).
        void Noise(float[] b, float start, float dur, float amp, float a0, float a1, float hp, Func<float, float> env)
        {
            int s0 = Mathf.RoundToInt(start * SR), n = Mathf.RoundToInt(dur * SR);
            float lp = 0f, lo = 0f;
            for (int i = 0; i < n && s0 + i < b.Length; i++)
            {
                float u = i / (float)n, t = i / (float)SR;
                float a = Mathf.Lerp(a0, a1, u);
                float x = (float)rng.NextDouble() * 2f - 1f;
                lp += a * (x - lp);
                float y = lp;
                if (hp > 0f) { lo += hp * (lp - lo); y = lp - lo; }
                b[s0 + i] += y * amp * env(u) * Mathf.Min(1f, (dur - t) / 0.01f) * Mathf.Min(1f, t / 0.002f) * 2.2f;
            }
        }

        static void Arp(float[] b, float[] notes, float step, float amp, float decayLen)
        {
            for (int i = 0; i < notes.Length; i++)
            {
                Tone(b, i * step, 0.25f, notes[i], notes[i], amp, 9f, Wave.Square);
                Tone(b, i * step, 0.25f, notes[i] * 2f, notes[i] * 2f, amp * 0.25f, 12f, Wave.Sine);
            }
        }

        static void Chord(float[] b, float start, float dur, float[] freqs, float amp, float decay)
        {
            foreach (var f in freqs)
            {
                Tone(b, start, dur, f, f, amp / freqs.Length * 2f, decay, Wave.Square);
                Tone(b, start, dur, f * 1.004f, f * 1.004f, amp / freqs.Length, decay, Wave.Saw); // detuned layer
            }
        }
    }
}
