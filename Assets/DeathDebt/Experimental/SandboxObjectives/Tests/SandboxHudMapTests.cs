using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using DeathDebt.Core.Objectives;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// Engineering L1 probes for the sandbox HUD map (TacticalMapPresenter in scene-map mode + SceneMapDefinition) in the Synty
    /// staging scene. Category SandboxMap: bake, coordinate alignment, orientation, heading, marker lifecycle per objective,
    /// reset/retry, M toggle, HUD overlap. Category SandboxMap.Walk: an AGENT PRACTICE RUN — a scripted bot that walks with
    /// simulated keyboard (W + Left Shift) and mouse-delta steering through the scene's real InputRouter and motor physics,
    /// following an A* route on the baked map grid with perfect knowledge of the targets. It is NOT a new-player test and does
    /// not prove timer suitability; it measures a lower bound on route time with real movement, obstacles and turning.
    /// </summary>
    public class SandboxHudMapTests : InputTestFixture
    {
        const string ScenePath = SandboxObjectiveLifecycleTests.ScenePath;
        const string AssetDir = SandboxObjectiveLifecycleTests.AssetDir;
        public const string Category = "SandboxMap";
        public const string WalkCategory = "BotRoute"; // must not contain "SandboxMap" (category filter matches substrings)
        const string EvidenceDir = "D:/3 - MAIGD/MAIGD-ProjectDDG-logs/TNC-SANDBOX-TUNING_2026-11-13/captures/";

        Keyboard keyboard;
        Mouse mouse;
        RunStateMachine run;
        ObjectiveWorld world;
        HazardRegistry registry;
        FirstPersonPlayerMotor motor;
        TacticalMapPresenter map;
        SceneMapDefinition sceneMap;
        UIDocument hud;
        ComfortSettingsService comfort;
        Transform spawn;
        readonly List<string> unexpectedErrors = new List<string>();
        int maxLive;

        public override void Setup()
        {
            base.Setup();
            keyboard = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
            unexpectedErrors.Clear();
            maxLive = 0;
            Application.logMessageReceived += OnLog;
        }

        public override void TearDown()
        {
            Application.logMessageReceived -= OnLog;
            LogAssert.ignoreFailingMessages = false;
            Time.captureDeltaTime = 0f;
            base.TearDown();
        }

        void OnLog(string message, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            if (type == LogType.Error && message.Contains(SandboxObjectiveLifecycleTests.KnownValidatorMessage)) return;
            unexpectedErrors.Add($"{type}: {message}");
        }

        IEnumerator Load(string pathAsset, float dt)
        {
#if UNITY_EDITOR
            LogAssert.ignoreFailingMessages = true;
            Time.captureDeltaTime = dt;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            var root = GameObject.Find("TNC_SandboxObjectives");
            Assert.IsNotNull(root);
            run = root.GetComponentInChildren<RunStateMachine>();
            world = root.GetComponentInChildren<ObjectiveWorld>();
            registry = root.GetComponentInChildren<HazardRegistry>();
            hud = root.GetComponentInChildren<UIDocument>();
            map = root.GetComponentInChildren<TacticalMapPresenter>();
            sceneMap = root.GetComponentInChildren<SceneMapDefinition>();
            motor = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            comfort = UnityEngine.Object.FindFirstObjectByType<ComfortSettingsService>();
            spawn = UnityEngine.Object.FindFirstObjectByType<RestartController>().spawnPoint;
            Assert.IsNotNull(map, "TacticalMapPresenter on the sandbox HUD");
            Assert.IsNotNull(sceneMap, "SceneMapDefinition in the sandbox root");
            Assert.AreEqual(1, UnityEngine.Object.FindObjectsByType<TacticalMapPresenter>(FindObjectsSortMode.None).Length, "exactly one map presenter");
            Assert.AreEqual(1, UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None).Length, "no extra audio listener");
            int cams = 0; foreach (var c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) if (c.isActiveAndEnabled && c.CompareTag("MainCamera")) cams++;
            Assert.LessOrEqual(cams, 1, "no extra MainCamera");
            var path = AssetDatabase.LoadAssetAtPath<NormalPathDefinition>(AssetDir + pathAsset + ".asset");
            Assert.IsNotNull(path, pathAsset);
            run.path = path;
            run.ApplySource();
            yield return Step(4);
            Assert.AreEqual(RunState.Ready, run.State);
#else
            Assert.Ignore("Editor only");
            yield break;
#endif
        }

        IEnumerator Step(int frames)
        {
            for (int i = 0; i < frames; i++) { yield return null; maxLive = Mathf.Max(maxLive, registry.CountLive()); }
        }

        IEnumerator Until(Func<bool> cond, float maxRealSeconds, string what)
        {
            float end = Time.realtimeSinceStartup + maxRealSeconds;
            while (!cond())
            {
                if (Time.realtimeSinceStartup > end) Assert.Fail($"timed out waiting for {what} (state {run.State})");
                yield return Step(1);
            }
        }

        IEnumerator Tap(KeyControl key) { Press(key); yield return Step(1); Release(key); yield return Step(1); }

        IEnumerator BeginToIntro()
        {
            yield return Tap(keyboard.spaceKey);
            yield return Until(() => run.State == RunState.Intro, 5f, "Intro");
            yield return Step(2);
        }

        IEnumerator ToLive() { yield return Until(() => run.State == RunState.Wave, 30f, "Live"); yield return Step(2); }

        IEnumerator Teleport(Vector2 xz, float yaw = 0f) { motor.Teleport(new Vector3(xz.x, 0f, xz.y), yaw); yield return Step(3); }

        IEnumerator Retry()
        {
            yield return new WaitForSecondsRealtime(1f);
            yield return Tap(keyboard.rKey);
            yield return Until(() => run.State == RunState.Ready, 5f, "Ready after R");
            yield return Step(2);
        }

        /// <summary>Independent of the presenter: the expected map pixel (+y down) for a world point.</summary>
        Vector2 Expected(Vector3 w)
        {
            var b = sceneMap.worldBounds;
            var s = map.MapSize;
            return new Vector2((w.x - b.xMin) / b.width * s.x, (b.yMax - w.z) / b.height * s.y);
        }

        string Glyphs()
        {
            var sb = new StringBuilder();
            foreach (var g in map.ObjectiveGlyphs) sb.Append(g.isZone ? "Z:" : "I:").Append(g.id).Append(g.occupied ? "*" : "").Append(' ');
            return sb.ToString().Trim();
        }

        int Count(bool zones) { int n = 0; foreach (var g in map.ObjectiveGlyphs) if (g.isZone == zones) n++; return n; }

        void AssertNoDuplicates()
        {
            var seen = new HashSet<string>();
            foreach (var g in map.ObjectiveGlyphs) Assert.IsTrue(seen.Add((g.isZone ? "Z" : "I") + g.id), "duplicate marker " + g.id);
        }

        void AssertMarkersAligned(string tag)
        {
            Assert.AreEqual(0, map.OffMapMarkers, "no current marker outside the map");
            var views = new List<ObjectiveWorld.MarkerView>();
            world.GetMarkers(views);
            foreach (var g in map.ObjectiveGlyphs)
            {
                var v = views.Find(m => m.id == g.id && m.isZone == g.isZone);
                var e = Expected(new Vector3(v.position.x, 0f, v.position.y));
                Assert.Less((g.position - e).magnitude, 0.01f, $"[{tag}] {g.id} at {g.position} expected {e}");
                Assert.IsTrue(g.position.x >= 0 && g.position.y >= 0 && g.position.x <= map.MapSize.x && g.position.y <= map.MapSize.y);
            }
        }

        string Hud(string name)
        {
            var e = hud.rootVisualElement.Q<Label>(name);
            if (e == null) return $"{name}=<missing>";
            bool shown = true;
            for (VisualElement v = e; v != null; v = v.parent) if (v.resolvedStyle.display == DisplayStyle.None || !v.visible) { shown = false; break; }
            return $"{name}={(shown ? "SHOWN" : "hidden")}:'{e.text.Replace("\n", " / ")}'";
        }

        static string F(float v) => v.ToString("0.00", CultureInfo.InvariantCulture);

        /// <summary>
        /// Evidence capture at 1920×1080 without the Game view: the gameplay camera renders into one texture, the HUD panel
        /// (a runtime-only copy of its PanelSettings with a target texture) into another, and the two are alpha-composited.
        /// The UIDocument gets its original PanelSettings back afterwards; the shared asset is never modified.
        /// </summary>
        IEnumerator Capture(string name)
        {
            System.IO.Directory.CreateDirectory(EvidenceDir);
            if (sceneMap.Texture != null && !System.IO.File.Exists(EvidenceDir + "baked_map.png"))
                System.IO.File.WriteAllBytes(EvidenceDir + "baked_map.png", sceneMap.Texture.EncodeToPNG());
            const int W = 1920, H = 1080;
            var original = hud.panelSettings;
            var ps = UnityEngine.Object.Instantiate(original);
            var uiRT = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
            ps.targetTexture = uiRT;
            ps.clearColor = true;
            ps.colorClearValue = new Color(0, 0, 0, 0);
            hud.panelSettings = ps;
            yield return Step(3);
            // Every active screen camera in depth order (gameplay camera, then the review picture-in-picture if enabled).
            var cams = new List<Camera>();
            foreach (var c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))
                if (c.isActiveAndEnabled && c.targetTexture == null) cams.Add(c);
            cams.Sort((x, y) => x.depth.CompareTo(y.depth));
            var camRT = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
            var names = new List<string>();
            foreach (var cam in cams)
            {
                cam.targetTexture = camRT;
                cam.Render();
                cam.targetTexture = null;
                names.Add(cam.name);
            }
            var a = Read(camRT, W, H);
            var u = Read(uiRT, W, H);
            var px = a.GetPixels32();
            var up = u.GetPixels32();
            for (int i = 0; i < px.Length; i++)
            {
                float k = up[i].a / 255f;
                px[i] = new Color32((byte)(up[i].r * k + px[i].r * (1 - k)), (byte)(up[i].g * k + px[i].g * (1 - k)), (byte)(up[i].b * k + px[i].b * (1 - k)), 255);
            }
            a.SetPixels32(px);
            System.IO.File.WriteAllBytes(EvidenceDir + name + ".png", a.EncodeToPNG());
            TestContext.WriteLine($"CAPTURE {name}.png {W}x{H} cameras '{string.Join(", ", names)}'");
            UnityEngine.Object.Destroy(a); UnityEngine.Object.Destroy(u);
            hud.panelSettings = original;
            yield return Step(2);
            camRT.Release(); uiRT.Release();
            UnityEngine.Object.Destroy(camRT); UnityEngine.Object.Destroy(uiRT); UnityEngine.Object.Destroy(ps);
        }

        static Texture2D Read(RenderTexture rt, int w, int h)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            t.Apply();
            RenderTexture.active = prev;
            return t;
        }

        // ------------------------------------------------------------------ bake, alignment, orientation, heading

        [UnityTest, Category(Category), Timeout(120000)]
        public IEnumerator M1_Bake_Alignment_Orientation_Heading()
        {
            yield return Load("SB_Path_Collection", 0.05f);
            Assert.IsTrue(sceneMap.IsBaked, "map baked at scene start");
            Assert.AreEqual(1, sceneMap.BakeCount, "baked exactly once");
            TestContext.WriteLine($"METRIC bake {sceneMap.Width}x{sceneMap.Height} cells @ {F(sceneMap.cellSize)} m in {F(sceneMap.LastBakeMilliseconds)} ms; map {F(map.MapSize.x)}x{F(map.MapSize.y)} px; MinimapScale {F(comfort.MinimapScale)} opacity {F(comfort.MapOpacity)}");
            Assert.IsTrue(map.IsVisible, "map visible in Ready");
            Assert.IsTrue(map.PlayerIconIsTriangle, "facing shown");
            Assert.AreEqual(0, map.ObjectiveGlyphs.Count, "no markers before Begin");

            // Spawn + spread points incl. map edges (inside bounds by 0.5 m).
            var b = sceneMap.worldBounds;
            var pts = new[]
            {
                new Vector3(spawn.position.x, 0f, spawn.position.z),
                new Vector3(b.xMin + 0.5f, 0f, b.yMax - 0.5f), // NW corner
                new Vector3(b.xMax - 0.5f, 0f, b.yMin + 0.5f), // SE corner
                new Vector3(b.xMax - 0.5f, 0f, b.yMax - 0.5f), // NE corner
                new Vector3(-6f, 0f, 8f),                       // last token area (SW of spawn)
            };
            foreach (var w in pts)
            {
                motor.Teleport(w + Vector3.up * 0.05f, 0f);
                yield return Step(2);
                var e = Expected(motor.transform.position);
                TestContext.WriteLine($"METRIC align world ({F(motor.transform.position.x)},{F(motor.transform.position.z)}) -> icon ({F(map.PlayerIconPosition.x)},{F(map.PlayerIconPosition.y)}) expected ({F(e.x)},{F(e.y)})");
                Assert.Less((map.PlayerIconPosition - e).magnitude, 0.5f, "player icon aligned with world X/Z");
            }
            // Orientation: NW corner draws top-left, SE bottom-right.
            Assert.Less(Expected(pts[1]).y, Expected(pts[2]).y, "north (+Z) is up");
            Assert.Less(Expected(pts[1]).x, Expected(pts[2]).x, "east (+X) is right");

            // Texture orientation vs projection, with asymmetric landmarks: the highest raised cell in each quadrant must
            // sample a non-ground colour at the pixel the projector gives for its world position.
            int checkedLandmarks = 0;
            for (int q = 0; q < 4; q++)
            {
                int bx = -1, by = -1; float best = 1.0f;
                for (int y = 0; y < sceneMap.Height; y++)
                for (int x = 0; x < sceneMap.Width; x++)
                {
                    bool east = x >= sceneMap.Width / 2, north = y >= sceneMap.Height / 2;
                    if ((q & 1) != (east ? 1 : 0) || ((q >> 1) & 1) != (north ? 1 : 0)) continue;
                    if (sceneMap.KindAt(x, y) != SceneMapDefinition.CellKind.Raised) continue;
                    float h = sceneMap.HeightAt(x, y);
                    if (h > best) { best = h; bx = x; by = y; }
                }
                if (bx < 0) continue;
                var w = sceneMap.CellCenter(bx, by);
                var px = Expected(w);
                int tx = Mathf.Clamp(Mathf.FloorToInt(px.x / map.MapSize.x * sceneMap.Width), 0, sceneMap.Width - 1);
                int ty = Mathf.Clamp(Mathf.FloorToInt((1f - px.y / map.MapSize.y) * sceneMap.Height), 0, sceneMap.Height - 1);
                var col = sceneMap.Texture.GetPixel(tx, ty);
                var hit = Physics.Raycast(new Vector3(w.x, 40f, w.z), Vector3.down, out var rh, 60f) ? rh.collider.name : "-";
                TestContext.WriteLine($"METRIC landmark q{q} '{hit}' world ({F(w.x)},{F(w.y)},{F(w.z)}) -> map px ({F(px.x)},{F(px.y)}) tex ({tx},{ty}) colour {col}");
                var gc = SceneMapDefinition.GroundColor;
                float diff = Mathf.Abs(col.r - gc.r) + Mathf.Abs(col.g - gc.g) + Mathf.Abs(col.b - gc.b);
                Assert.Greater(diff, 0.05f, "a raised landmark samples a non-ground colour where the projector draws it");
                checkedLandmarks++;
            }
            Assert.GreaterOrEqual(checkedLandmarks, 2, "landmarks in at least two quadrants");

            // Heading: icon follows the view yaw (clockwise from north).
            foreach (var yaw in new[] { 0f, 90f, 180f, 270f })
            {
                motor.Teleport(new Vector3(spawn.position.x, 0f, spawn.position.z), yaw);
                yield return Step(3);
                float d = Mathf.DeltaAngle(map.PlayerIconHeading, yaw);
                TestContext.WriteLine($"METRIC heading yaw {yaw} -> icon {F(map.PlayerIconHeading)} (delta {F(d)})");
                Assert.Less(Mathf.Abs(d), 2f, "heading triangle matches facing");
            }
            yield return Teleport(new Vector2(spawn.position.x, spawn.position.z), 90f);
            yield return Capture("M1_ready_spawn");

            // M hides and shows.
            yield return Tap(keyboard.mKey);
            Assert.IsFalse(map.IsVisible, "M hides the map");
            yield return Tap(keyboard.mKey);
            Assert.IsTrue(map.IsVisible, "M shows it again");
            Assert.IsEmpty(unexpectedErrors, string.Join("\n", unexpectedErrors));
        }

        // ------------------------------------------------------------------ Collection lifecycle

        [UnityTest, Category(Category), Timeout(150000)]
        public IEnumerator M2_Collection_Markers_Collect_Fail_Retry()
        {
            yield return Load("SB_Path_Collection", 0.05f);
            yield return BeginToIntro();
            TestContext.WriteLine($"METRIC intro glyphs [{Glyphs()}] task {Hud("map-task")}");
            Assert.AreEqual(10, Count(false), "intro previews the 10 tokens");
            yield return ToLive();
            Assert.AreEqual(10, Count(false));
            Assert.AreEqual(0, Count(true));
            AssertNoDuplicates();
            AssertMarkersAligned("live");
            StringAssert.Contains("COLLECT 0 / 10", map.ActiveTaskText);
            var views = new List<ObjectiveWorld.MarkerView>();
            world.GetMarkers(views);
            var first = views[0];
            yield return Teleport(first.position);
            yield return Step(2);
            Assert.AreEqual(9, Count(false), "a collected token disappears from the map");
            foreach (var g in map.ObjectiveGlyphs) Assert.AreNotEqual(first.id, g.id);
            StringAssert.Contains("COLLECT 1 / 10", map.ActiveTaskText);
            TestContext.WriteLine($"METRIC after 1 collect: {Count(false)} tokens; {Hud("map-task")}; objective {Hud("objective-progress-text")} {Hud("objective-time")}");
            yield return Teleport(new Vector2(spawn.position.x, spawn.position.z), 90f);
            yield return Capture("M2_collection_live");

            // HUD overlap at the reference resolution: map + info must not cover the objective panel or the timer.
            var mapRect = hud.rootVisualElement.Q("map-root").worldBound;
            var obj = hud.rootVisualElement.Q("objective-panel").worldBound;
            var panel = hud.rootVisualElement.panel.visualTree.worldBound;
            TestContext.WriteLine($"METRIC layout panel {panel} map-root {mapRect} objective-panel {obj}");
            Assert.IsFalse(mapRect.Overlaps(obj), "map does not overlap the objective panel");
            Assert.LessOrEqual(mapRect.xMax, panel.xMax + 0.5f, "map inside the screen");

            // Time-limit failure: no markers after resolve; retry clears; replay rebuilds exactly 10.
            yield return Until(() => run.State != RunState.Wave, 60f, "time-out resolve");
            yield return Step(2);
            Assert.AreEqual(0, map.ObjectiveGlyphs.Count, "no markers once resolved");
            yield return Until(() => run.State == RunState.Victory || run.State == RunState.Defeat, 10f, "result");
            Assert.IsFalse(map.IsVisible, "map hidden on the result screen");
            yield return Retry();
            Assert.AreEqual(0, map.ObjectiveGlyphs.Count, "retry: no stale markers");
            Assert.IsTrue(map.IsVisible);
            yield return BeginToIntro();
            yield return ToLive();
            Assert.AreEqual(10, Count(false), "replay rebuilds all 10 tokens, none stale");
            AssertNoDuplicates();
            AssertMarkersAligned("replay");
            Assert.AreEqual(0, registry.InstantiatedCount, "no hazard instantiated");
            Assert.AreEqual(0, maxLive, "no hazard live");
            Assert.IsEmpty(unexpectedErrors, string.Join("\n", unexpectedErrors));
        }

        // ------------------------------------------------------------------ tuning pass 2026-11-13 (TEMP values)

        /// <summary>
        /// Tuning pass 2026-11-13: sandbox Collection limit 60 s (TEMP) and Token 9 moved to open floor. Checks the asset values,
        /// that the other nine tokens kept their positions, that Token 9's world post, pickup centre and map marker are the same
        /// point on clear floor, the pickup radius edge (Teleport probes, not walking), the time-out at the full limit, and retry.
        /// </summary>
        [UnityTest, Category(Category), Timeout(150000)]
        public IEnumerator T1_Tuning_Token9_Aligned_Timer60_Timeout_Retry()
        {
            const float Limit = 60f;
            var token9 = new Vector2(-6.5f, 13.2f);
            var unchanged = new[]
            {
                new Vector2(29f, 27f), new Vector2(41.5f, 26.5f), new Vector2(39f, 18.5f), new Vector2(14f, 21f), new Vector2(11.5f, 28.5f),
                new Vector2(7f, 22f), new Vector2(8.5f, 15f), new Vector2(1.5f, 26f), token9, new Vector2(-6f, 8f),
            };
            yield return Load("SB_Path_Collection", 0.05f);
            var level = run.CurrentMinigame;
            Assert.AreEqual(Limit, level.objective.timeLimitSeconds, 1e-4, "sandbox Collection limit (TEMP)");
            var items = level.MarkersFor(ObjectiveMarkerKind.CollectItem, null);
            Assert.AreEqual(10, items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                Assert.AreEqual($"Token {i + 1}", items[i].label);
                Assert.Less((items[i].position - unchanged[i]).magnitude, 1e-4f, $"{items[i].label} position");
                Assert.AreEqual(1.2f, items[i].radius, 1e-4, "pickup radius unchanged");
            }
            var m9 = items[8];

            yield return BeginToIntro();
            yield return ToLive();
            float liveStart = Time.time;
            double limitAtStart = run.Objective.Progress.TimeRemaining;
            Assert.Greater(limitAtStart, Limit - 1.0, "timer starts at the new limit");

            // Same point three ways: pickup centre (ObjectiveWorld), visible post (GameObject), map marker (presenter).
            var views = new List<ObjectiveWorld.MarkerView>();
            world.GetMarkers(views);
            var v9 = views.Find(m => m.id == m9.markerId && !m.isZone);
            Assert.Less((v9.position - token9).magnitude, 1e-4f, "pickup centre");
            var post = GameObject.Find("Item 'Token 9'");
            Assert.IsNotNull(post, "Token 9 post");
            Assert.Less((new Vector2(post.transform.position.x, post.transform.position.z) - token9).magnitude, 1e-3f, "visible post");
            var glyph = default(Vector2); bool found = false;
            foreach (var g in map.ObjectiveGlyphs) if (g.id == m9.markerId && !g.isZone) { glyph = g.position; found = true; }
            Assert.IsTrue(found, "Token 9 on the map");
            var e = Expected(new Vector3(token9.x, 0f, token9.y));
            Assert.Less((glyph - e).magnitude, 0.01f, "map marker");
            AssertMarkersAligned("tuning");

            // Clear floor: ground level under the token and no solid collider within 1 m at body height.
            Assert.IsTrue(Physics.Raycast(new Vector3(token9.x, 40f, token9.y), Vector3.down, out var gh, 60f, ~0, QueryTriggerInteraction.Ignore));
            Assert.Less(Mathf.Abs(gh.point.y), 0.1f, "token on the ground tier");
            bool blocked = Physics.CheckCapsule(new Vector3(token9.x, 1.4f, token9.y), new Vector3(token9.x, 1.7f, token9.y), 1.0f, ~0, QueryTriggerInteraction.Ignore);
            TestContext.WriteLine($"METRIC [tuning] token 9 at ({F(token9.x)},{F(token9.y)}) ground '{gh.collider.name}' y {F(gh.point.y)}; solid within 1.0 m: {blocked}; map px ({F(glyph.x)},{F(glyph.y)}) expected ({F(e.x)},{F(e.y)}); post ({F(post.transform.position.x)},{F(post.transform.position.z)})");
            Assert.IsFalse(blocked, "open floor around the token");

            // Pickup edge (Teleport probe): 1.3 m away does not collect, 1.1 m does.
            yield return Teleport(token9 + new Vector2(0f, -1.3f));
            Assert.AreEqual(10, Count(false), "outside the 1.2 m radius: not collected");
            yield return Teleport(token9 + new Vector2(0f, -1.1f));
            Assert.AreEqual(9, Count(false), "inside the radius: collected");
            foreach (var g in map.ObjectiveGlyphs) Assert.AreNotEqual(m9.markerId, g.id, "collected Token 9 leaves the map");
            Assert.IsFalse(post.activeSelf, "post hidden once collected");
            yield return Teleport(new Vector2(spawn.position.x, spawn.position.z), 90f);

            // Time-out at the full limit, exactly one failure.
            yield return Until(() => run.State != RunState.Wave, 90f, "time-out");
            float liveSeconds = Time.time - liveStart;
            TestContext.WriteLine($"METRIC [tuning] time-out after {F(liveSeconds)} s game time (limit at start {limitAtStart:0.00} s); status {run.Objective.Status} reason {run.Objective.FailReason}");
            Assert.AreEqual(ObjectiveStatus.Failed, run.Objective.Status);
            Assert.AreEqual(ObjectiveFailReason.TimeExpired, run.Objective.FailReason);
            Assert.AreEqual(limitAtStart, liveSeconds, 0.5, "fails at the limit, not earlier");
            yield return Until(() => run.State == RunState.Victory || run.State == RunState.Defeat, 10f, "result");
            yield return Step(3);
            TestContext.WriteLine($"METRIC [tuning] failure result (wording unchanged, open item): state {run.State}; {Hud("result-title")} {Hud("result-subtitle")}");

            // Retry: full reset with the new values.
            yield return Retry();
            Assert.AreEqual(0, map.ObjectiveGlyphs.Count, "retry: no stale markers");
            yield return BeginToIntro();
            yield return ToLive();
            Assert.AreEqual(10, Count(false), "all 10 tokens back, Token 9 included");
            Assert.Greater(run.Objective.Progress.TimeRemaining, Limit - 1.0, "timer reset to the new limit");
            views.Clear();
            world.GetMarkers(views);
            Assert.Less((views.Find(m => m.id == m9.markerId && !m.isZone).position - token9).magnitude, 1e-4f, "Token 9 rebuilt at the new position");
            Assert.AreEqual(0, registry.InstantiatedCount, "no hazard instantiated");
            Assert.IsEmpty(unexpectedErrors, string.Join("\n", unexpectedErrors));
        }

        // ------------------------------------------------------------------ Combination stages, Survival, Area

        [UnityTest, Category(Category), Timeout(150000)]
        public IEnumerator M3_Combination_OnlyActiveStage_Survival_Area()
        {
            yield return Load("SB_Path_Combination", 0.05f);
            yield return BeginToIntro();
            TestContext.WriteLine($"METRIC combo intro: world items {world.ItemCount} zones {world.ZoneCount}; map [{Glyphs()}]; {Hud("map-task")}");
            Assert.AreEqual(5, world.ItemCount, "chips exist in the world");
            Assert.AreEqual(0, map.ObjectiveGlyphs.Count, "Survival step first: later-stage chips/zone are not shown as goals");
            StringAssert.Contains("TASK 1 / 3", map.ActiveTaskText);
            StringAssert.Contains("NEXT: COLLECT 5", map.ActiveTaskText);
            yield return ToLive();
            Assert.AreEqual(0, map.ObjectiveGlyphs.Count, "still none during Survival");
            yield return Capture("M3_combo_survival_step");
            var c = (CombinationEvaluator)run.Objective;
            yield return Until(() => c.Children[1].Status == ObjectiveStatus.Running, 60f, "Collection step");
            yield return Step(1);
            TestContext.WriteLine($"METRIC combo step 2: map [{Glyphs()}]; {Hud("map-task")}");
            Assert.AreEqual(5, Count(false), "Collection step shows its 5 chips");
            Assert.AreEqual(0, Count(true), "zone not shown yet");
            StringAssert.Contains("TASK 2 / 3 NOW: COLLECT 0 / 5", map.ActiveTaskText);
            AssertMarkersAligned("combo-collect");
            yield return Teleport(new Vector2(spawn.position.x, spawn.position.z), 90f);
            yield return Capture("M3_combo_collect_step");
            var views = new List<ObjectiveWorld.MarkerView>();
            world.GetMarkers(views);
            foreach (var v in views) if (!v.isZone) yield return Teleport(v.position);
            yield return Until(() => c.Children[2].Status == ObjectiveStatus.Running, 10f, "Area step");
            yield return Step(1);
            TestContext.WriteLine($"METRIC combo step 3: map [{Glyphs()}]; {Hud("map-task")}");
            Assert.AreEqual(0, Count(false), "collected chips gone");
            Assert.AreEqual(1, Count(true), "Area step shows its zone");
            Assert.IsFalse(map.ObjectiveGlyphs[0].occupied);
            foreach (var v in views) if (v.isZone) yield return Teleport(v.position);
            yield return Step(2);
            Assert.IsTrue(map.ObjectiveGlyphs[0].occupied, "occupied zone is highlighted");
            yield return Capture("M3_combo_area_step");
            yield return Until(() => run.State != RunState.Wave, 30f, "success");
            yield return Step(2);
            Assert.AreEqual(0, map.ObjectiveGlyphs.Count);
            yield return Until(() => run.State == RunState.Victory, 10f, "result");
            yield return Retry();
            Assert.AreEqual(0, map.ObjectiveGlyphs.Count, "retry clears");

            // Survival: map + player, no markers, no misleading collection cue.
            run.path = AssetDatabase.LoadAssetAtPath<NormalPathDefinition>(AssetDir + "SB_Path_Survival.asset");
            run.ApplySource();
            yield return Step(2);
            yield return BeginToIntro();
            yield return ToLive();
            Assert.AreEqual(0, map.ObjectiveGlyphs.Count, "Survival: no markers");
            Assert.IsTrue(map.IsVisible);
            StringAssert.StartsWith("NOW: SURVIVE", map.ActiveTaskText);
            TestContext.WriteLine($"METRIC survival: map [{Glyphs()}]; {Hud("map-task")}");
            yield return Capture("M3_survival");
            yield return Until(() => run.State == RunState.Victory, 60f, "survival result");
            yield return Retry();

            // Area Control: both zones shown.
            run.path = AssetDatabase.LoadAssetAtPath<NormalPathDefinition>(AssetDir + "SB_Path_AreaControl.asset");
            run.ApplySource();
            yield return Step(2);
            yield return BeginToIntro();
            yield return ToLive();
            Assert.AreEqual(2, Count(true), "Area Control: both zones");
            Assert.AreEqual(0, Count(false));
            AssertMarkersAligned("area");
            TestContext.WriteLine($"METRIC area: map [{Glyphs()}]; {Hud("map-task")}");
            Assert.AreEqual(0, registry.InstantiatedCount);
            Assert.AreEqual(0, maxLive);
            Assert.IsEmpty(unexpectedErrors, string.Join("\n", unexpectedErrors));
        }

        // ------------------------------------------------------------------ agent practice run (walking)

        [UnityTest, Category(WalkCategory), Timeout(150000)]
        public IEnumerator W1_Collection_BotWalk_RealMovement()
        {
            yield return Load("SB_Path_Collection", 1f / 60f);
            yield return WalkObjective("Collection", stopAfterCollectStep: false);
        }

        [UnityTest, Category(WalkCategory), Timeout(150000)]
        public IEnumerator W2_Combination_CollectionStage_BotWalk()
        {
            yield return Load("SB_Path_Combination", 1f / 60f);
            yield return WalkObjective("Combination", stopAfterCollectStep: true);
        }

        /// <summary>
        /// Walks from spawn: Begin (Space), then for each current token picks the nearest by A* path length on the baked grid
        /// (no jumps; cells with ≥ 0.5 m clearance), steers with mouse delta and holds W + Left Shift. Logs route, timings,
        /// stuck events (no progress for 1.5 s → a jump press) and the remaining time at completion or time-out.
        /// </summary>
        IEnumerator WalkObjective(string tag, bool stopAfterCollectStep)
        {
            var grid = new BotGrid(sceneMap, 1);
            TestContext.WriteLine($"METRIC [{tag}] walk grid: {grid.WalkableCount} walkable cells (clearance 1 cell = 0.25 m); dt {F(Time.captureDeltaTime)}; mouse sens {F(comfort.MouseSensitivity)} smoothing {comfort.LookSmoothing}");
            yield return BeginToIntro();
            yield return ToLive();
            if (tag == "Combination")
            {
                var c = (CombinationEvaluator)run.Objective;
                yield return Until(() => c.Children[1].Status == ObjectiveStatus.Running, 90f, "Collection step");
                yield return Step(1);
            }
            float t0 = Time.time;
            double limit = run.Objective.Progress.TimeRemaining;
            if (tag == "Combination") limit = run.Objective.Progress.Children[1].TimeRemaining;
            var log = new StringBuilder();
            float pathTotal = 0f, walked = 0f;
            int stuckEvents = 0, legs = 0;
            Vector3 last = motor.transform.position;
            Press(keyboard.leftShiftKey);
            while (run.State == RunState.Wave && map.ObjectiveGlyphs.Count > 0 && Count(false) > 0)
            {
                // Choose the nearest current token by path length.
                var views = new List<ObjectiveWorld.MarkerView>();
                world.GetMarkers(views);
                List<Vector3> bestPath = null; string bestId = null; float bestLen = float.MaxValue;
                foreach (var g in map.ObjectiveGlyphs)
                {
                    if (g.isZone) continue;
                    var v = views.Find(m => m.id == g.id && !m.isZone);
                    var p = grid.FindPath(motor.transform.position, new Vector3(v.position.x, 0f, v.position.y));
                    if (p == null) { log.AppendLine($"  no path to {g.id}"); continue; }
                    float len = BotGrid.Length(p);
                    if (len < bestLen) { bestLen = len; bestPath = p; bestId = g.id; }
                }
                if (bestPath == null) { log.AppendLine("  NO REACHABLE TOKEN"); break; }
                legs++;
                pathTotal += bestLen;
                float legStart = Time.time;
                int before = Count(false);
                int wp = 0;
                float lastProgressT = Time.time; Vector3 lastProgressPos = motor.transform.position;
                Press(keyboard.wKey);
                while (run.State == RunState.Wave && Count(false) == before)
                {
                    var pos = motor.transform.position;
                    // Advance waypoints within 1.0 m; aim 1.5 m ahead along the path.
                    while (wp < bestPath.Count - 1 && Flat(bestPath[wp] - pos).magnitude < 1.0f) wp++;
                    var target = bestPath[Mathf.Min(wp + 1, bestPath.Count - 1)];
                    var to = Flat(target - pos);
                    float want = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                    float err = Mathf.DeltaAngle(motor.Yaw, want);
                    float sens = Mathf.Max(0.0001f, comfort.MouseSensitivity);
                    Set(mouse.delta, new Vector2(Mathf.Clamp(err, -25f, 25f) / sens, 0f));
                    yield return Step(1);
                    walked += Flat(motor.transform.position - last).magnitude;
                    last = motor.transform.position;
                    if (Flat(motor.transform.position - lastProgressPos).magnitude > 0.5f) { lastProgressPos = motor.transform.position; lastProgressT = Time.time; }
                    else if (Time.time - lastProgressT > 1.5f)
                    {
                        stuckEvents++;
                        log.AppendLine($"  stuck near ({F(pos.x)},{F(pos.z)}) heading to {bestId}; jump");
                        yield return Tap(keyboard.spaceKey);
                        lastProgressT = Time.time; lastProgressPos = motor.transform.position;
                    }
                    if (Time.time - legStart > 30f) { log.AppendLine($"  leg to {bestId} abandoned after 30 s"); break; }
                }
                Release(keyboard.wKey);
                var at = motor.transform.position;
                log.AppendLine($"  leg {legs}: {bestId} path {F(bestLen)} m, {F(Time.time - legStart)} s, arrived ({F(at.x)},{F(at.z)}), tokens left {Count(false)}, t+{F(Time.time - t0)} s");
                if (Time.time - legStart > 30f) break;
            }
            Release(keyboard.wKey);
            Release(keyboard.leftShiftKey);
            float used = Time.time - t0;
            var prog = run.Objective != null ? run.Objective.Progress : null;
            bool collectDone = tag == "Collection" ? (run.State != RunState.Wave || (prog != null && prog.Status == ObjectiveStatus.Succeeded)) : (prog != null && prog.Children.Count > 1 && prog.Children[1].Status == ObjectiveStatus.Succeeded);
            TestContext.WriteLine($"METRIC [{tag}] AGENT PRACTICE RUN (scripted bot, perfect target knowledge, simulated keyboard/mouse, real motor): legs {legs}, planned path {F(pathTotal)} m, walked {F(walked)} m, time {F(used)} s of {limit:0.0} s limit, remaining {(limit - used):0.0} s, stuck events {stuckEvents}, collection complete {collectDone}, run state {run.State}");
            TestContext.WriteLine(log.ToString());
            System.IO.Directory.CreateDirectory(EvidenceDir);
            System.IO.File.WriteAllText(EvidenceDir + "route_" + tag + ".txt", $"{tag} AGENT PRACTICE RUN legs {legs} path {F(pathTotal)} m walked {F(walked)} m time {F(used)} s limit {limit:0.0} s stuck {stuckEvents} complete {collectDone}" + System.Environment.NewLine + log);
            Assert.AreEqual(0, registry.InstantiatedCount);
            Assert.IsEmpty(unexpectedErrors, string.Join("\n", unexpectedErrors));
            // Measurement probe: completion is reported, not asserted (timer suitability is an HCD decision).
            if (stopAfterCollectStep) yield break;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        /// <summary>Walkability grid from the baked map: Ground/Raised cells, neighbours within a step, eroded by a clearance.</summary>
        sealed class BotGrid
        {
            readonly SceneMapDefinition m;
            readonly bool[] walk;
            public int WalkableCount;

            public BotGrid(SceneMapDefinition map, int clearanceCells)
            {
                m = map;
                int w = m.Width, h = m.Height;
                var basic = new bool[w * h];
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var k = m.KindAt(x, y);
                    basic[y * w + x] = k == SceneMapDefinition.CellKind.Ground || k == SceneMapDefinition.CellKind.Raised;
                }
                walk = new bool[w * h];
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (!basic[y * w + x]) continue;
                    bool ok = true;
                    float hc = m.HeightAt(x, y);
                    for (int dy = -clearanceCells; dy <= clearanceCells && ok; dy++)
                    for (int dx = -clearanceCells; dx <= clearanceCells && ok; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) { ok = false; break; }
                        if (!basic[ny * w + nx] || Mathf.Abs(m.HeightAt(nx, ny) - hc) > m.stepHeight) ok = false;
                    }
                    walk[y * w + x] = ok;
                    if (ok) WalkableCount++;
                }
            }

            public List<Vector3> FindPath(Vector3 from, Vector3 to)
            {
                if (!m.TryCell(from, out int sx, out int sy) || !m.TryCell(to, out int tx, out int ty)) return null;
                int w = m.Width, h = m.Height;
                int s = Nearest(sx, sy), t = Nearest(tx, ty);
                if (s < 0 || t < 0) return null;
                var g = new float[w * h];
                var came = new int[w * h];
                var closed = new bool[w * h];
                for (int i = 0; i < g.Length; i++) { g[i] = float.MaxValue; came[i] = -1; }
                var open = new SortedSet<(float f, int i)>();
                g[s] = 0; open.Add((Heur(s, t), s));
                while (open.Count > 0)
                {
                    var cur = open.Min; open.Remove(cur);
                    int c = cur.i;
                    if (closed[c]) continue;
                    closed[c] = true;
                    if (c == t) break;
                    int cx = c % w, cy = c / w;
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = cx + dx, ny = cy + dy;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int n = ny * w + nx;
                        if (!walk[n] || closed[n]) continue;
                        if (Mathf.Abs(m.HeightAt(nx, ny) - m.HeightAt(cx, cy)) > m.stepHeight) continue;
                        if (dx != 0 && dy != 0 && (!walk[cy * w + nx] || !walk[ny * w + cx])) continue;
                        float ng = g[c] + (dx != 0 && dy != 0 ? 1.4142f : 1f);
                        if (ng < g[n]) { g[n] = ng; came[n] = c; open.Add((ng + Heur(n, t), n)); }
                    }
                }
                if (came[t] < 0 && s != t) return null;
                var cells = new List<int>();
                for (int c = t; c >= 0; c = came[c]) { cells.Add(c); if (c == s) break; }
                cells.Reverse();
                var path = new List<Vector3>();
                for (int i = 0; i < cells.Count; i += 2) path.Add(m.CellCenter(cells[i] % w, cells[i] / w));
                path.Add(to);
                return path;
            }

            int Nearest(int x, int y)
            {
                int w = m.Width, h = m.Height;
                for (int r = 0; r <= 8; r++)
                for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    if (walk[ny * w + nx]) return ny * w + nx;
                }
                return -1;
            }

            float Heur(int a, int b)
            {
                int w = m.Width;
                float dx = Mathf.Abs(a % w - b % w), dy = Mathf.Abs(a / w - b / w);
                return Mathf.Max(dx, dy) + 0.4142f * Mathf.Min(dx, dy);
            }

            public static float Length(List<Vector3> p)
            {
                float l = 0f;
                for (int i = 1; i < p.Count; i++) l += Flat(p[i] - p[i - 1]).magnitude;
                return l;
            }
        }
    }
}
