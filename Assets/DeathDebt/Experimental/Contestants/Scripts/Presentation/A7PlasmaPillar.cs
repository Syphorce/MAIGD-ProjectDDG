using System.Collections;
using System.Collections.Generic;
using DeathDebt.Experimental.CourseKit;
using DeathDebt.Experimental.CourseKit.Hazards;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-FINAL-001 (HCD CAND1 feedback, A3): in Race 3's Cross Fire Atrium a floor tile that actually DAMAGES a contestant fires a violet-white
    /// plasma pillar straight up from THAT tile and blasts the victim away (extra upward/back ragdoll velocity, no extra damage; the same for the
    /// human and NPCs). Driven only by <see cref="ContestantCourseBridge.DamageApplied"/> (raised where HP was really applied), so it never fires
    /// for an empty tile, a warning, an ignored/duplicate hit, an i-frame-blocked hit or an immune contact. Staggered tile timing is untouched.
    /// Presentation only: a pooled ring of 8 Particle Systems; look and blast values are TEMP (not HCD-approved).
    /// <para>Installed by <c>TncA7Show.Start</c> (the A7 presentation installer) via <see cref="Ensure"/>; nothing else references it.</para>
    /// <para>Material (WebGL-safe): <see cref="ResourcePath"/> if present, else a runtime Particles/Unlit material (see MANIFEST for the exact Resources asset).</para>
    /// </summary>
    public class A7PlasmaPillar : MonoBehaviour
    {
        public const string ResourcePath = "TncA7/VFX/A7_PlasmaPillar";
        const int PoolSize = 8;

        /// <summary>Only hits from a PulseFloorPiece whose pieceId starts with this are used (the Atrium's is "R3M03-H10"). Empty = any pulse floor.</summary>
        public static string SourcePrefix = "R3M03-H10";
        /// <summary>TEMP blast: vertical and horizontal (away from the tile) velocity change added to the knocked-down body (m/s).</summary>
        public static float BlastUp = 7f, BlastAway = 3f;

        public static int Pillars { get; private set; }
        public static int Blasts { get; private set; }
        static A7PlasmaPillar instance;

        sealed class Root { public GameObject go; public ParticleSystem core, sparks, flash; }
        readonly Root[] pool = new Root[PoolSize];
        readonly Dictionary<int, PulseFloorPiece> pieces = new Dictionary<int, PulseFloorPiece>();
        float nextRefresh;
        int next;
        Material mat;
        static Texture2D softDot;
        static readonly Color Violet = new Color(0xB0 / 255f, 0x4C / 255f, 1f);

        public static void Ensure()
        {
            if (instance != null) return;
            instance = new GameObject("A7 Plasma Pillar FX").AddComponent<A7PlasmaPillar>();
        }

        void OnEnable()
        {
            ContestantCourseBridge.DamageApplied -= OnDamage;
            ContestantCourseBridge.DamageApplied += OnDamage;
        }

        void OnDisable()
        {
            ContestantCourseBridge.DamageApplied -= OnDamage;
            if (instance == this) instance = null;
        }

        void OnDamage(ContestantCourseBridge bridge, CourseImpact impact, int hpApplied, bool died)
        {
            if (hpApplied <= 0 || !impact.hitKey.IsValid) return;           // confirmed HP only; keyed hits only (PulseFloorPiece keys every hit)
            var piece = Resolve(impact.hitKey.source);
            if (piece == null) return;                                      // sweeper arm, cube, door ... : no plasma
            if (!string.IsNullOrEmpty(SourcePrefix) && !piece.SourceName.StartsWith(SourcePrefix, System.StringComparison.Ordinal)) return;
            float tile = piece.Grid != null ? (float)piece.Grid.TileSize : 2f;
            Vector3 at = impact.sourcePosition;                             // PulseFloorPiece.BuildImpact: the centre of the tile that was hot under the victim
            Spawn(at, tile);
            Debug.Log($"[A7] plasma t={Time.realtimeSinceStartup:0.00} tile@{at.x:0.0},{at.z:0.0} hp={hpApplied} victim={(bridge != null ? bridge.name : "?")}{(died ? " (lethal)" : "")}");
            if (bridge != null) StartCoroutine(Blast(bridge, at));
        }

        PulseFloorPiece Resolve(int sourceId)
        {
            PulseFloorPiece p;
            if (pieces.TryGetValue(sourceId, out p) && p != null) return p;
            if (Time.unscaledTime < nextRefresh) return null;               // at most one scene scan per 0.5 s (a sweeper hit is a miss every time)
            nextRefresh = Time.unscaledTime + 0.5f;
            pieces.Clear();
            foreach (var f in FindObjectsByType<PulseFloorPiece>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)) pieces[f.SourceId] = f;
            return pieces.TryGetValue(sourceId, out p) ? p : null;
        }

        /// <summary>The ragdoll only starts on the contestant's next FixedUpdate: wait (max 0.6 s) until the rig is physical, then add the blast once.</summary>
        IEnumerator Blast(ContestantCourseBridge b, Vector3 tile)
        {
            for (int i = 0; i < 30 && b != null; i++)
            {
                var rig = b.reaction != null ? b.reaction.Ragdoll : null;
                if (b.IsDown && rig != null && rig.IsPhysical)
                {
                    Vector3 away = b.BodyPosition - tile; away.y = 0f;
                    if (away.sqrMagnitude < 1e-4f) away = -b.transform.forward;
                    b.AddVelocity(away.normalized * BlastAway + Vector3.up * BlastUp);
                    Blasts++;
                    yield break;
                }
                yield return new WaitForFixedUpdate();
            }
        }

        // ---------------------------------------------------------------------------------------------------- particles

        static Texture2D SoftDot()
        {
            if (softDot != null) return softDot;
            const int n = 32;
            softDot = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "A7_SoftDot", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Vector2.Distance(new Vector2((x + 0.5f) / n, (y + 0.5f) / n), new Vector2(0.5f, 0.5f)) * 2f;
                    float a = Mathf.Clamp01(1f - d); a *= a;
                    softDot.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            softDot.Apply(false, true);
            return softDot;
        }

        Material Mat()
        {
            if (mat != null) return mat;
            var res = Resources.Load<Material>(ResourcePath);               // preferred: referencing the material from Resources ships its shader in every build (WebGL too)
            if (res != null) return mat = res;
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            if (sh == null) { Debug.LogWarning("[A7] plasma: no particle shader found in this build; create Resources/" + ResourcePath + " (see MANIFEST)."); return null; }
            mat = new Material(sh) { name = "A7_PlasmaPillar_runtime", hideFlags = HideFlags.DontSave };
            // Script-made URP materials default to Opaque: switch to transparent additive, no depth write.
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 2f);                       // Additive
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.One);
            if (mat.HasProperty("_SrcBlendAlpha")) mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            if (mat.HasProperty("_DstBlendAlpha")) mat.SetFloat("_DstBlendAlpha", (float)BlendMode.One);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)RenderQueue.Transparent;
            var hdr = new Color(1.8f, 1.5f, 2.4f, 1f);                                      // HDR tint (Unlit: _BaseColor is read as-is, so this glows under bloom)
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", hdr);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", hdr);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", SoftDot());
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", SoftDot());
            return mat;
        }

        void Spawn(Vector3 pos, float tileSize)
        {
            Pillars++;
            if (tileSize <= 0f) tileSize = 1f;
            int slot = next;
            next = (next + 1) % PoolSize;
            var r = pool[slot];
            if (r == null) { r = Build(); pool[slot] = r; }
            r.go.transform.position = pos;
            Halt(r.core); Halt(r.sparks); Halt(r.flash);                    // duration can only change while stopped
            Configure(r, tileSize);
            r.core.Play(true); r.sparks.Play(true); r.flash.Play(true);
        }

        static void Halt(ParticleSystem ps)
        {
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ps.Clear(true);
        }

        Root Build()
        {
            var r = new Root { go = new GameObject("Plasma Pillar") };
            r.go.transform.SetParent(transform, false);
            r.core = Make(r.go.transform, "Core", ParticleSystemRenderMode.Stretch);
            r.sparks = Make(r.go.transform, "Sparks", ParticleSystemRenderMode.Billboard);
            r.flash = Make(r.go.transform, "Flash", ParticleSystemRenderMode.HorizontalBillboard);
            r.flash.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            return r;
        }

        ParticleSystem Make(Transform parent, string n, ParticleSystemRenderMode mode)
        {
            var g = new GameObject(n);
            g.transform.SetParent(parent, false);
            var ps = g.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var rend = g.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = Mat();
            rend.shadowCastingMode = ShadowCastingMode.Off;
            rend.receiveShadows = false;
            rend.renderMode = mode;
            if (mode == ParticleSystemRenderMode.Stretch) { rend.velocityScale = 0.08f; rend.lengthScale = 2f; }
            return ps;
        }

        static Gradient Fade(Color a, Color b)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(a, 0f), new GradientColorKey(b, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.6f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        static void Configure(Root r, float tile)
        {
            Setup(r.core, 0.2f, 0.35f, 0.5f, 11f, 15f, 0.12f, 0.3f, 0f, Fade(Color.white, Violet), 60);
            var sh = r.core.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 2f; sh.radius = 0.18f * tile; sh.rotation = new Vector3(-90f, 0f, 0f);

            Setup(r.sparks, 0.2f, 0.4f, 0.8f, 4f, 9f, 0.04f, 0.1f, 0.6f, Fade(Color.white, Violet), 25);
            sh = r.sparks.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 12f; sh.radius = 0.1f * tile; sh.rotation = new Vector3(-90f, 0f, 0f);

            Setup(r.flash, 0.1f, 0.18f, 0.18f, 0f, 0f, tile * 0.9f, tile * 0.9f, 0f, Fade(Violet, Violet), 2);
            sh = r.flash.shape; sh.enabled = false;
        }

        static void Setup(ParticleSystem ps, float duration, float lifeMin, float lifeMax, float spdMin, float spdMax, float sizeMin, float sizeMax, float gravity, Gradient colour, int burst)
        {
            var main = ps.main;
            main.duration = duration; main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            main.startSpeed = new ParticleSystem.MinMaxCurve(spdMin, spdMax);
            main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            main.gravityModifier = gravity;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startColor = Color.white;
            main.maxParticles = 128;
            var em = ps.emission; em.enabled = true; em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)burst) });
            var col = ps.colorOverLifetime; col.enabled = true; col.color = new ParticleSystem.MinMaxGradient(colour);
        }
    }
}
