using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// TNC-ENV-02 evidence tool (not a functional test): renders the real scene in Play Mode (runtime beacons, built cannons,
    /// guidance) to PNG files in the evidence folder (EditorPrefs DeathDebt.TestReportDir/../captures). Explicit: it only
    /// runs when selected by name. The UI Toolkit HUD and the OnGUI banner are screen overlays and are not in camera renders.
    /// </summary>
    [Explicit("Evidence capture tool; run by name only")]
    [Category("Env02Capture")]
    public class Env02CaptureTests
    {
        string outDir;

        [UnityTest, Timeout(120000)]
        public IEnumerator CaptureMissionViews()
        {
#if UNITY_EDITOR
            LogAssert.ignoreFailingMessages = true;
            Time.captureDeltaTime = 1f / 30f;
            outDir = Path.GetFullPath(Path.Combine(EditorPrefs.GetString("DeathDebt.TestReportDir", Application.temporaryCachePath), "..", "captures"));
            Directory.CreateDirectory(outDir);
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(EnvStagingSmokeTests.ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null; yield return null; yield return null;
            var hub = Object.FindFirstObjectByType<MissionHub>();
            var run = hub.run;
            var health = GameObject.Find("TNC_SandboxObjectives").GetComponent<PlayerHealth>();
            health.Invulnerable = true;
            var playerCam = hub.player.GetComponentInChildren<Camera>();
            yield return Wait(0.5f);

            // Hub: player view of the stations, and an oblique diagram view.
            Shot(playerCam, "D1_hub_player_view.png", 1600, 900);
            Shot(Temp(new Vector3(1.8f, 8.5f, 5.5f), new Vector3(1.8f, 0f, 16.5f), 60f), "D2_hub_stations_oblique.png", 1600, 900);

            // Overhead: all three missions' guidance shown at once (capture only).
            foreach (var m in hub.missions) foreach (var g in m.showWhileActive) g.SetActive(true);
            yield return null;
            var top = Temp(new Vector3(15.5f, 90f, 10f), new Vector3(15.5f, 0f, 10.0001f), 0f);
            top.transform.rotation = Quaternion.Euler(90f, 0f, 0f); // straight down, +Z up in the image
            top.orthographic = true; top.orthographicSize = 23f;
            Shot(top, "A_overhead_raw.png", 1600, 1280);
            File.WriteAllText(Path.Combine(outDir, "A_overhead_raw.json"), "{\"cx\":15.5,\"cz\":10,\"halfHeight\":23,\"w\":1600,\"h\":1280}");
            foreach (var m in hub.missions) foreach (var g in m.showWhileActive) g.SetActive(false);

            var routeCams = new[]
            {
                (new Vector3(-12f, 13f, -16f), new Vector3(3f, 0f, -3.5f)),
                (new Vector3(16f, 24f, 2f), new Vector3(29f, 0f, 20f)),
                (new Vector3(-1f, 15f, 30f), new Vector3(12f, 3f, 13f)),
            };
            for (int i = 0; i < hub.missions.Length; i++)
            {
                hub.SelectMission(i);
                yield return Wait(0.3f);
                run.BeginTrial();
                float end = Time.realtimeSinceStartup + 20f;
                while (run.State != RunState.Wave && Time.realtimeSinceStartup < end) yield return null;
                yield return Wait(2.0f); // first warnings / cannons deploying, beacons up
                hub.player.Teleport(hub.missions[i].start.position, hub.missions[i].start.eulerAngles.y);
                yield return Wait(0.4f);
                Shot(playerCam, $"B_M{i + 1}_player_view.png", 1600, 900);
                Shot(Temp(routeCams[i].Item1, routeCams[i].Item2, 55f), $"C_M{i + 1}_routes_oblique.png", 1600, 900);
            }
            hub.GoToHub();
            yield return null;
            Time.captureDeltaTime = 0f;
            TestContext.WriteLine("captures written to " + outDir);
#else
            Assert.Ignore("Editor only");
            yield break;
#endif
        }

        static IEnumerator Wait(float gameSeconds)
        {
            float t = 0f;
            while (t < gameSeconds) { t += Time.deltaTime; yield return null; }
        }

        Camera Temp(Vector3 pos, Vector3 lookAt, float fov)
        {
            var go = new GameObject("CaptureCam (temp)");
            var c = go.AddComponent<Camera>();
            c.transform.position = pos;
            c.transform.LookAt(lookAt);
            if (fov > 0f) c.fieldOfView = fov;
            c.nearClipPlane = 0.1f; c.farClipPlane = 400f;
            c.enabled = false;
            return c;
        }

        void Shot(Camera c, string file, int w, int h)
        {
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            var prev = c.targetTexture;
            c.targetTexture = rt;
            c.Render();
            c.targetTexture = prev;
            var old = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = old;
            File.WriteAllBytes(Path.Combine(outDir, file), tex.EncodeToPNG());
            Object.Destroy(tex);
            rt.Release();
            Object.Destroy(rt);
            if (c.gameObject.name == "CaptureCam (temp)") Object.Destroy(c.gameObject);
        }
    }
}
