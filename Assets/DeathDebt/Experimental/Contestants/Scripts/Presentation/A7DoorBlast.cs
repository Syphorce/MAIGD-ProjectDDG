using System.Collections.Generic;
using DeathDebt.Experimental.CourseKit;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-A7 (slide 6): family-friendly "explosion" on a FALSE door — a confetti + puff burst at the door when its (Medium) bump is
    /// accepted. Presentation only; the damage (10) and ragdoll come from the shared course impact rule through the actor's bridge.
    /// One listener per scene (it subscribes to <see cref="CourseBumperDoor.FakeBumped"/>).
    /// </summary>
    public class A7DoorBlast : MonoBehaviour
    {
        public static int Blasts { get; private set; }
        static A7DoorBlast instance;
        Material confettiMat, puffMat;

        public static void Ensure()
        {
            if (instance != null) return;
            instance = new GameObject("A7 Door Blast FX").AddComponent<A7DoorBlast>();
        }

        void OnEnable() { CourseBumperDoor.FakeBumped += OnFake; }
        void OnDisable() { CourseBumperDoor.FakeBumped -= OnFake; if (instance == this) instance = null; }

        void OnFake(CourseBumperDoor door, CourseActor actor, ImpactDecision d)
        {
            if (door == null || door.fakeImpactTier == CourseImpactTier.Light) return; // only the A7 exploding doors
            Blasts++;
            Burst(door.transform.position + Vector3.up * 1.4f);
            TncCompetitionAudio.Play(TncCompetitionAudio.Cue.CrowdCheer);
        }

        Material Mat(ref Material m, Color c)
        {
            if (m != null) return m;
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            m = new Material(sh); m.SetColor("_BaseColor", c);
            return m;
        }

        public void Burst(Vector3 at)
        {
            var go = new GameObject("Door blast");
            go.transform.position = at;
            Emit(go.transform, Mat(ref confettiMat, Color.white), 90, 9f, 0.09f, 1.6f, true);
            Emit(go.transform, Mat(ref puffMat, new Color(1f, 1f, 1f, 0.85f)), 18, 3f, 0.7f, 0.9f, false);
            Destroy(go, 3f);
        }

        static void Emit(Transform parent, Material m, int count, float speed, float size, float life, bool colourful)
        {
            var g = new GameObject(colourful ? "Confetti" : "Puff");
            g.transform.SetParent(parent, false);
            var ps = g.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main; main.duration = 0.2f; main.loop = false; main.startLifetime = life; main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.4f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.6f, size * 1.4f); main.gravityModifier = colourful ? 0.9f : -0.05f;
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f); main.simulationSpace = ParticleSystemSimulationSpace.World;
            if (colourful)
            {
                var grad = new ParticleSystem.MinMaxGradient(new Color(1f, 0.82f, 0.23f), new Color(0.88f, 0.2f, 0.55f)) { mode = ParticleSystemGradientMode.TwoColors };
                main.startColor = new ParticleSystem.MinMaxGradient(new Gradient
                {
                    colorKeys = new[] { new GradientColorKey(new Color(1f, 0.82f, 0.23f), 0f), new GradientColorKey(new Color(0.9f, 0.2f, 0.55f), 0.33f), new GradientColorKey(new Color(0f, 0.84f, 0.96f), 0.66f), new GradientColorKey(new Color(0.45f, 0.95f, 0.4f), 1f) },
                    alphaKeys = new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) }
                }) { mode = ParticleSystemGradientMode.RandomColor };
            }
            else main.startColor = new Color(1f, 1f, 1f, 0.8f);
            var em = ps.emission; em.rateOverTime = 0f; em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.6f;
            var col = ps.colorOverLifetime; col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(new Gradient { colorKeys = new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) }, alphaKeys = new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) } });
            var r = g.GetComponent<ParticleSystemRenderer>(); r.sharedMaterial = m; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play();
        }
    }
}
