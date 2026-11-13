using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeathDebt.Environment.Tests.QA
{
    /// <summary>Gate H Rev 3 independent QA: derived from the HCD review requests of 2026-10-30 (R1..R6a) and the standing environment rules. Staging scene opened read-only.</summary>
    public class QA_GateH_Rev3_EditTests
    {
        const string Staging = "Assets/DeathDebt/Scenes/Experimental Scenes/Environment_Staging.unity";
        static readonly Color OldCube = new Color(0.78f, 0.58f, 0.28f);
        static readonly Color HouseAmber = new Color(0.85f, 0.63f, 0.31f);

        static void WithScene(System.Action<Scene, Transform> body)
        {
            string before = SceneManager.GetActiveScene().path;
            try
            {
                var scene = EditorSceneManager.OpenScene(Staging, OpenSceneMode.Single);
                var env = scene.GetRootGameObjects().First(g => g.name == "Environment").transform;
                body(scene, env);
            }
            finally { if (!string.IsNullOrEmpty(before)) EditorSceneManager.OpenScene(before, OpenSceneMode.Single); }
        }

        static float Lum(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
        static float Hue(Color c) { Color.RGBToHSV(c, out float h, out _, out _); return h * 360f; }
        static float AngDiff(float a, float b) { float d = Mathf.Abs(a - b) % 360f; return d > 180f ? 360f - d : d; }
        static float Bearing(Vector3 p) => (Mathf.Atan2(p.x, p.z) * Mathf.Rad2Deg + 360f) % 360f;
        static Color MatColor(Material m) => m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.color;

        static Component[] ComponentsNamed(string typeName) =>
            Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(m => m != null && m.GetType().Name == typeName).Cast<Component>().ToArray();

        [Test]
        public void R1_EveryCamera_HasRedEmissiveSphereOnTurningHead_NoCollider_AlwaysOn()
        {
            WithScene((scene, env) =>
            {
                var cams = ComponentsNamed("SurveillanceCamera");
                Assert.GreaterOrEqual(cams.Length, 1, "no wall cameras");
                foreach (var cam in cams)
                {
                    var head = (Transform)cam.GetType().GetField("head").GetValue(cam);
                    var rend = (Renderer)cam.GetType().GetField("tally").GetValue(cam);
                    Assert.IsNotNull(head, cam.name + " head"); Assert.IsNotNull(rend, cam.name + " tally renderer");
                    Assert.IsTrue(rend.transform.IsChildOf(head), cam.name + ": light must be under the turning head");
                    Assert.IsTrue(rend.enabled && rend.gameObject.activeSelf, cam.name + ": light must be on");
                    var mf = rend.GetComponent<MeshFilter>();
                    Assert.IsNotNull(mf); StringAssert.Contains("Sphere", mf.sharedMesh.name, cam.name + " mesh");
                    Assert.AreEqual(0, rend.GetComponentsInChildren<Collider>(true).Length, cam.name + ": light has a collider");
                    var c = MatColor(rend.sharedMaterial);
                    Assert.Greater(c.r, 1f, cam.name + ": red channel should be HDR (>1) so it glows");
                    Assert.Greater(c.r, 4f * Mathf.Max(c.g, c.b), cam.name + ": must be clearly red, got " + c);
                    float d = Vector3.Distance(rend.transform.position, head.position);
                    Assert.Less(d, 0.6f, cam.name + ": light should be near the head/lens, dist " + d);
                    Assert.Greater(Vector3.Dot(rend.transform.position - head.position, head.forward), 0.2f, cam.name + ": light should be on the lens side");
                    Assert.Greater(rend.transform.lossyScale.x, 0.05f, "visible size");
                }
                TestContext.Out.WriteLine("cameras checked: " + cams.Length);
            });
        }

        [Test]
        public void R1_CameraScript_DoesNotSwitchTheLightOff()
        {
            var f = Directory.GetFiles("Assets/DeathDebt/Environment/Scripts", "SurveillanceCamera.cs", SearchOption.AllDirectories).Single();
            StringAssert.DoesNotContain("tally.enabled", File.ReadAllText(f));
        }

        [Test]
        public void R2_PaChime_Off_InSceneAndTuning()
        {
            WithScene((scene, env) =>
            {
                var amb = ComponentsNamed("EnvironmentAmbience");
                Assert.AreEqual(1, amb.Length);
                Assert.AreEqual(0f, (float)amb[0].GetType().GetField("paVolume").GetValue(amb[0]), 0f, "scene paVolume");
            });
            var tuning = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/DeathDebt/Environment/Settings/EnvironmentTuning.asset");
            Assert.IsNotNull(tuning);
            Assert.AreEqual(0f, new SerializedObject(tuning).FindProperty("paVolume").floatValue, 0f, "tuning paVolume");
        }

        [Test]
        public void R3_NoCannonObjects_InStagingScene_TurretFolderRemains()
        {
            WithScene((scene, env) =>
            {
                var all = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).Select(t => t.name).ToList();
                Assert.IsFalse(all.Any(n => n.StartsWith("Canon")), "cannon object present");
            });
            Assert.IsTrue(Directory.Exists("Assets/Sci-fi turrets"), "turret asset folder must remain");
        }

        [Test]
        public void R4_CubeHazard_BrighterThanOld_DistinctFromHouseAmber_AssetAndMaterialsAgree()
        {
            var def = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/DeathDebt/Settings/Hazards/CubeHazard.asset");
            Assert.IsNotNull(def);
            Color c = new SerializedObject(def).FindProperty("color").colorValue;
            Assert.Greater(Lum(c), Lum(OldCube) + 0.05f, "luminance not clearly brighter: " + c);
            Assert.Greater(Mathf.Max(c.r, c.g, c.b), Mathf.Max(OldCube.r, OldCube.g, OldCube.b), "max channel");
            Assert.Greater(Vector3.Distance(new Vector3(c.r, c.g, c.b), new Vector3(HouseAmber.r, HouseAmber.g, HouseAmber.b)), 0.25f, "RGB too close to House amber");
            Assert.GreaterOrEqual(AngDiff(Hue(c), Hue(HouseAmber)), 8f, "hue too close to House amber");
            foreach (var p in new[] { "Hazard_Cube", "Warning_Cube" })
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>($"Assets/DeathDebt/Materials/Hazards/{p}.mat");
                Assert.IsNotNull(m, p);
                var mc = MatColor(m);
                Assert.AreEqual(c.r, mc.r, 0.01f, p + " r"); Assert.AreEqual(c.g, mc.g, 0.01f, p + " g"); Assert.AreEqual(c.b, mc.b, 0.01f, p + " b");
                Assert.AreEqual(c.r, m.color.r, 0.01f, p + " _Color r");
            }
            TestContext.Out.WriteLine($"cube {c} lum {Lum(c):F3} (old {Lum(OldCube):F3}) hue {Hue(c):F1} amber hue {Hue(HouseAmber):F1}");
        }

        [Test]
        public void R5_SettlementCounter_HasLitOpenSign_OnEastWall()
        {
            WithScene((scene, env) =>
            {
                var sc = env.Find("SettlementCounter"); Assert.IsNotNull(sc);
                var open = sc.Find("OpenSign"); Assert.IsNotNull(open, "OpenSign missing");
                var label = sc.Find("Label"); Assert.IsNotNull(label);
                Assert.Less(AngDiff(Bearing(label.position), 90f), 20f, "counter should be on the east wall");
                Assert.Less(AngDiff(Bearing(open.position), Bearing(label.position)), 8f, "OpenSign should sit at the counter");
                var r = open.GetComponentsInChildren<Renderer>(true).FirstOrDefault(x => x.name != "Frame");
                Assert.IsNotNull(r); Assert.IsTrue(r.enabled);
                var c = MatColor(r.sharedMaterial);
                Assert.Greater(Mathf.Max(c.r, c.g, c.b), 1f, "OPEN sign should be emissive/HDR, got " + c);
                Assert.IsNotNull(r.sharedMaterial.mainTexture, "sign has no lettering mask");
                Assert.Greater(open.position.y, 1.2f);
            });
        }

        [Test]
        public void R5_TellerWindowTexture_HasNoShutterSlats()
        {
            var tex = new Texture2D(2, 2);
            Assert.IsTrue(ImageConversion.LoadImage(tex, File.ReadAllBytes("Assets/DeathDebt/Environment/Textures/Env_BoothWindow.png")));
            // Column x=6 is clear of any teller figure; a shutter would put regular dark bands there.
            int dark = 0, rows = 0;
            for (int y = 12; y < 60; y++) { rows++; if (Lum(tex.GetPixel(6, y)) < 0.5f * Lum(tex.GetPixel(6, 59))) dark++; }
            Assert.Less(dark, rows / 10, $"{dark}/{rows} dark rows in a clear column: looks shuttered");
            Assert.Greater(Lum(tex.GetPixel(6, 30)), 0.15f, "window should be lit");
        }

        [Test]
        // Revised 2026-10-30 on an HCD decision (the HCD moved the letters high on the walls, above the hazard zone, so players look up
        // for orientation). The check "eye height 1.2 to 3.0 m" is superseded by "above the 3 m low zone, below the ceiling". Disclosed in the Gate report.
        public void R6a_CompassLetters_OnFourWalls_AtRightBearings_HighOnWall()
        {
            WithScene((scene, env) =>
            {
                var comp = env.Find("Compass"); Assert.IsNotNull(comp);
                string[] n = { "N", "E", "S", "W" };
                for (int i = 0; i < 4; i++)
                {
                    var t = comp.Find(n[i]); Assert.IsNotNull(t, n[i]);
                    float b = Bearing(t.position);
                    Assert.Less(AngDiff(b, 90f * i), 25f, $"{n[i]} bearing {b:F1}");
                    Assert.Greater(t.position.y, 3.0f, n[i] + " must be above the low zone"); Assert.Less(t.position.y, 14f);
                    var r = t.GetComponentsInChildren<Renderer>(true).First(x => x.name != "Frame");
                    var mc = MatColor(r.sharedMaterial);
                    Assert.Greater(Mathf.Max(mc.r, mc.g, mc.b), 1f, n[i] + " lit");
                    Assert.IsNotNull(r.sharedMaterial.mainTexture);
                    Assert.AreEqual(0, t.GetComponentsInChildren<Collider>(true).Length);
                    Assert.Greater(Vector3.Dot(t.forward, new Vector3(-t.position.x, 0, -t.position.z).normalized), 0.95f, n[i] + " faces centre");
                }
            });
        }

        [Test]
        public void Standing_NoColliders_UnderEnvironment_And_ValidateClearanceZero()
        {
            WithScene((scene, env) =>
            {
                Assert.AreEqual(0, env.GetComponentsInChildren<Collider>(true).Length, "colliders under Environment");
                var type = System.AppDomain.CurrentDomain.GetAssemblies().SelectMany(a => { try { return a.GetTypes(); } catch { return new System.Type[0]; } })
                    .First(t => t.Name == "EnvironmentStagingBuilder");
                var problems = (System.Collections.Generic.List<string>)type.GetMethod("ValidateClearance", BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { env.gameObject });
                Assert.AreEqual(0, problems.Count, string.Join("\n", problems));
            });
        }
    }
}
