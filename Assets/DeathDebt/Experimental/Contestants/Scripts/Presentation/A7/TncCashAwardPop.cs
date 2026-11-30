using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-A7 world-space cash award pop: a gold sparkle burst (runtime ParticleSystem, URP Particles/Unlit material, procedural
    /// round-sprite texture) plus a floating "+$12,500" TextMesh that billboards to Camera.main, rises 1.5 m and fades over
    /// 1.6 s with a scale pop. <c>big</c> (jackpot, about $25,000 or more) gives larger text, more particles and a ring flash.
    /// Destroys itself; uses unscaled time (also runs while the shop holds Time.timeScale at 0).
    /// API: <c>static Spawn(worldPos, amount, big)</c>. Counts / sizes / lifetimes are TEMP.
    /// </summary>
    public class TncCashAwardPop : MonoBehaviour
    {
        const float Life = 1.6f, Rise = 1.5f;

        static Material sparkMat, ringMat;
        static Texture2D dotTex, ringTex;

        TextMesh text, shadow;
        Transform textRoot;
        Color textColor = new Color(1f, 0.82f, 0.23f, 1f);
        float born, baseScale = 1f;
        Vector3 start;

        /// <summary>Create a pop at worldPos. big = jackpot-level (about $25,000 or more).</summary>
        public static void Spawn(Vector3 worldPos, long amount, bool big)
        {
            var go = new GameObject("TNC Cash Award Pop (A7)");
            go.transform.position = worldPos;
            var pop = go.AddComponent<TncCashAwardPop>();
            pop.Init(amount, big);
        }

        static Texture2D MakeTex(bool ring)
        {
            const int n = 64;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
            t.wrapMode = TextureWrapMode.Clamp;
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n * 0.5f, n * 0.5f)) / (n * 0.5f);
                    float a = ring ? Mathf.Clamp01(1f - Mathf.Abs(d - 0.82f) / 0.14f) : Mathf.Clamp01(1f - d);
                    if (!ring) a *= a;
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
                }
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        static Material MakeParticleMat(Texture2D tex)
        {
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            var m = new Material(sh);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
            // transparent + additive (URP Particles/Unlit keywords / blend state)
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 2f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)BlendMode.One);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
            return m;
        }

        static void EnsureAssets()
        {
            if (dotTex == null) dotTex = MakeTex(false);
            if (ringTex == null) ringTex = MakeTex(true);
            if (sparkMat == null) sparkMat = MakeParticleMat(dotTex);
            if (ringMat == null) ringMat = MakeParticleMat(ringTex);
        }

        void Init(long amount, bool big)
        {
            EnsureAssets();
            born = Time.unscaledTime;
            start = transform.position;
            baseScale = big ? 1.4f : 1f;

            MakeBurst(big ? 70 : 40, big ? 1.4f : 1f);
            if (big) MakeRing();

            var font = TncA7Ui.Font;
            textRoot = new GameObject("Text").transform;
            textRoot.SetParent(transform, false);
            shadow = MakeText("Shadow", font, "+" + TncA7Ui.Money(amount), new Color(0f, 0f, 0f, 0.75f), new Vector3(0.025f, -0.025f, 0.01f));
            text = MakeText("Label", font, "+" + TncA7Ui.Money(amount), textColor, Vector3.zero);
            textRoot.localScale = Vector3.zero;
            Destroy(gameObject, Life + 0.15f);
        }

        TextMesh MakeText(string n, Font font, string s, Color c, Vector3 localPos)
        {
            var go = new GameObject(n);
            go.transform.SetParent(textRoot, false);
            go.transform.localPosition = localPos;
            var tm = go.AddComponent<TextMesh>();
            tm.font = font;
            tm.text = s;
            tm.fontSize = 32; // TEMP: about 0.6 m tall line at characterSize 0.18 (integrator may tune)
            tm.characterSize = 0.18f;
            tm.fontStyle = FontStyle.Bold;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = c;
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = font.material;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            return tm;
        }

        void MakeBurst(int count, float speedScale)
        {
            var go = new GameObject("Sparkles");
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 1f;
            main.loop = false;
            main.playOnAwake = false;
            main.useUnscaledTime = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.0f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3f * speedScale, 6f * speedScale);
            main.startSize = new ParticleSystem.MinMaxCurve(0.1f, 0.24f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.82f, 0.23f, 1f), new Color(1f, 0.97f, 0.7f, 1f));
            main.gravityModifier = 1.2f;
            main.maxParticles = count + 10;
            var em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
            var sh = ps.shape;
            sh.enabled = true;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = 28f;
            sh.radius = 0.1f;
            sh.rotation = new Vector3(-90f, 0f, 0f);
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.75f, 0.2f), 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.6f), new GradientAlphaKey(0f, 1f) });
            col.color = new ParticleSystem.MinMaxGradient(g);
            var sz = ps.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.1f)));
            var psr = go.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = sparkMat;
            psr.renderMode = ParticleSystemRenderMode.Billboard;
            psr.shadowCastingMode = ShadowCastingMode.Off;
            psr.receiveShadows = false;
            ps.Play();
        }

        void MakeRing()
        {
            var go = new GameObject("RingFlash");
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 0.5f;
            main.loop = false;
            main.playOnAwake = false;
            main.useUnscaledTime = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = 0.45f;
            main.startSpeed = 0f;
            main.startSize = 3.2f;
            main.startColor = new Color(1f, 0.85f, 0.3f, 1f);
            main.maxParticles = 2;
            var em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)1) });
            var sh = ps.shape;
            sh.enabled = false;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = new ParticleSystem.MinMaxGradient(g);
            var sz = ps.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.15f), new Keyframe(1f, 1f)));
            var psr = go.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = ringMat;
            psr.renderMode = ParticleSystemRenderMode.Billboard;
            psr.shadowCastingMode = ShadowCastingMode.Off;
            psr.receiveShadows = false;
            ps.Play();
        }

        void LateUpdate()
        {
            if (textRoot == null) return;
            float age = Time.unscaledTime - born;
            float t = Mathf.Clamp01(age / Life);
            float rise = TncA7Ui.EaseOut(t) * Rise;
            textRoot.position = start + Vector3.up * (0.3f + rise);
            var cam = Camera.main;
            if (cam != null) textRoot.rotation = cam.transform.rotation;
            float pop = age < 0.25f ? TncA7Ui.EaseOutBack(age / 0.25f) : 1f;
            textRoot.localScale = Vector3.one * (baseScale * Mathf.Max(0f, pop));
            float a = t < 0.6f ? 1f : 1f - (t - 0.6f) / 0.4f;
            var c = textColor; c.a = a;
            text.color = c;
            shadow.color = new Color(0f, 0f, 0f, 0.75f * a);
        }
    }
}
