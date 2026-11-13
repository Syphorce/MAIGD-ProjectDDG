using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// TNC-ENV-02 mission selector for the staging slice: one scene, a hub and three missions, one active at a time.
    /// <para>Each mission is an ordinary single-level <see cref="NormalPathDefinition"/> (its Level Definition is the one
    /// authoritative source for cannons, markers, objective and timing) plus a start Transform in the scene. Selecting a
    /// mission reuses the existing restart path: the shared restart point (<see cref="activeSpawn"/>) is moved to the
    /// mission's start, <see cref="RestartController.Restart"/> clears hazards, warnings, cannons, objective objects, cards
    /// and Health and returns the run to READY, and then the run's path is swapped (<see cref="RunStateMachine.ApplySource"/>,
    /// documented safe in READY), which rebuilds that level's cannons. The player presses Space to begin as usual; R on the
    /// result retries; Backspace returns to the hub; 1/2/3 switch mission; 4 plays all three in order (the path's normal
    /// intermissions in between).</para>
    /// <para>In the hub the run is switched off (<c>run.enabled = false</c>), so Space can't start a mission there and no
    /// cannon exists. Stations are floor pads: stand on one and press E (Interact).</para>
    /// <para>Objective detection in this project is horizontal only (ObjectiveWorld compares XZ). For an elevated objective
    /// the hub feeds ObjectiveWorld a detection proxy that follows the player only while the player is at or above the
    /// mission's <see cref="Mission.objectiveMinY"/>, so standing under a raised zone does not count. Shared code unchanged.</para>
    /// Scene-specific experimental code; values TEMP.
    /// </summary>
    [DefaultExecutionOrder(-50)] // before ObjectiveWorld reads the detection proxy and before the run reads input
    [AddComponentMenu("Death Debt/Experimental/Mission Hub (TNC-ENV-02)")]
    public class MissionHub : MonoBehaviour
    {
        [Serializable]
        public class Mission
        {
            public string missionName = "Mission";
            [Tooltip("One line shown on the station and before the start.")]
            public string summary = "";
            [Tooltip("Single-level path whose Level Definition holds this mission's cannons, markers, objective and timing.")]
            public NormalPathDefinition path;
            [Tooltip("Where the player starts and retries (blue arrow = facing).")]
            public Transform start;
            [Tooltip("Hub floor pad that selects this mission (stand on it, press E).")]
            public Transform stationPad;
            [Tooltip("Shown only while this mission is active (start ring, route paint, mission lights).")]
            public GameObject[] showWhileActive = new GameObject[0];
            [Tooltip("Falling below this world height resets the mission (traps such as the deep pool).")]
            public float fallResetBelowY = -10f;
            [Tooltip("Objective zones/items only count while the player's feet are at or above this height (elevated objectives).")]
            public float objectiveMinY = -1000f;
        }

        public const int Hub = -1;

        [Header("Scene systems")]
        public RunStateMachine run;
        public RestartController restart;
        public FirstPersonPlayerMotor player;
        public PauseController pause;
        public InputRouter input;
        public ObjectiveWorld objectiveWorld;
        [Tooltip("HUD document (its READY prompt is renamed per mission and hidden in the hub).")]
        public UIDocument hud;

        [Header("Places")]
        public Transform hubSpawn;
        [Tooltip("Runtime restart point: moved to the hub or the active mission's start. RestartController and the MovementLab station point here.")]
        public Transform activeSpawn;
        [Tooltip("ObjectiveWorld's 'player' points here (see Mission.objectiveMinY).")]
        public Transform detectionProxy;

        [Header("Missions")]
        public Mission[] missions = new Mission[0];
        [Tooltip("Optional: all missions in order as one path (key 4 / the 'All three' pad).")]
        public NormalPathDefinition allMissionsPath;
        public Transform allMissionsPad;
        [Tooltip("Shown only in the hub (station beacons and labels).")]
        public GameObject[] showInHub = new GameObject[0];

        [Header("Behaviour")]
        public bool startInHub = true;
        [Min(0)] public int startMission;
        [Min(0.3f)] public float stationRadius = 1.3f;
        [Tooltip("Optional: the HUD map. Re-shown whenever a mission starts, in case M hid it earlier (TNC-ENV-03).")]
        public TacticalMapPresenter map;

        [Header("On-screen help (UI Toolkit, inside the HUD document; sizes are in 1920x1080 reference pixels)")]
        public bool showOverlay = true;
        [Tooltip("Mission strip title size (hub / READY / intermission / results; hidden during Intro and live play, where the HUD's own objective panel shows the mission).")]
        [Range(10, 48)] public int overlayFontSize = 22;
        [Tooltip("Mission strip at the top of the screen (off = bottom, the TNC-ENV-03 default: the top centre belongs to the clock / objective panel).")]
        public bool overlayAtTop = false;
        [Min(0f)] public float overlayEdgePx = 112f;
        [Tooltip("Strip edge distance on the intermission / result screens (their panels reach lower than the first-run prompt).")]
        [Min(0f)] public float overlayModalEdgePx = 14f;
        [Tooltip("On result screens the strip is a narrow box to the right of the result panel.")]
        [Min(200f)] public float resultStripWidthPx = 380f;
        [Min(0f)] public float resultStripRightPx = 24f;
        [Range(0f, 1f)] public float overlayBackgroundAlpha = 0.68f;
        [Tooltip("Centre prompt (hub station prompts, falls) top position in % of screen height.")]
        [Range(30f, 90f)] public float centerPromptTopPercent = 68f;
        [Range(10, 48)] public int centerPromptFontSize = 26;

        [Header("Developer key legend (TNC-ENV-03)")]
        [Tooltip("Shown when the scene starts; the key below hides/shows it.")]
        public bool showLegendOnStart = true;
        public Key legendToggleKey = Key.L;
        [Range(10, 32)] public int legendFontSize = 15;
        [Min(0f)] public float legendLeftPx = 28f;
        [Range(10f, 90f)] public float legendTopPercent = 25f;

        [Header("Hit readability (scene override of the shared HUD's hit edge)")]
        [Tooltip("Border thickness of the red hit edge in reference pixels (shared USS default 26). 0 = leave the shared style.")]
        [Min(0f)] public float hitEdgeBorderPx = 64f;
        [Tooltip("Hit edge colour (shared USS default rgb 205,80,80). Opacity stays the Combat Hud View's (accessibility cap 0.3).")]
        public Color hitEdgeColor = new Color(1f, 0.1f, 0.08f, 1f);
        public bool overrideHitEdgeColor = true;

        [Header("Mission copy")]
        [Tooltip("Title of the final result screen of the main run (all missions in order).")]
        public string sliceCompleteTitle = "SLICE COMPLETE";

        static readonly Vector3 FarAway = new Vector3(0f, 0f, 100000f);

        /// <summary>-1 = hub, 0..n-1 = a mission, n = all missions in order.</summary>
        public int Current { get; private set; } = Hub;
        public bool InHub => Current == Hub;
        public bool AllMissionsActive => missions != null && Current == missions.Length;
        /// <summary>Index of the station pad the player stands on in the hub (n = the all-missions pad), or -1.</summary>
        public int StationUnderPlayer { get; private set; } = -1;
        public int MissionsEntered { get; private set; }
        public int FallResets { get; private set; }
        public bool Initialized { get; private set; }

        /// <summary>The mission being played (in all-missions mode the current leg), or null in the hub.</summary>
        public Mission ActiveMission
        {
            get
            {
                if (InHub || missions == null || missions.Length == 0) return null;
                if (AllMissionsActive) return missions[Mathf.Clamp(run != null ? run.MinigameIndex : 0, 0, missions.Length - 1)];
                return missions[Current];
            }
        }

        public int ActiveMissionIndex => InHub ? -1 : AllMissionsActive ? Mathf.Clamp(run.MinigameIndex, 0, missions.Length - 1) : Current;

        string flash = "";
        float flashUntil;
        public bool LegendVisible { get; set; }
        /// <summary>Times a digit key was ignored because a main run was live (tests / QA).</summary>
        public int IgnoredMidRunSwitches { get; private set; }

        // UI Toolkit layer built inside the HUD document (one panel, so it scales and sorts with the HUD).
        VisualElement layer, strip, centerBox, legendBox;
        Label stripTitle, stripHint, centerTitle, centerSub, legendLabel;

        void OnEnable() { if (run != null) run.StateChanged += OnRunState; }
        void OnDisable() { if (run != null) run.StateChanged -= OnRunState; }

        void Update()
        {
            if (!Initialized)
            {
                // First Update: every Start() has run (the run is in READY, the lab chose its station).
                Initialized = true;
                LegendVisible = showLegendOnStart;
                if (GetComponent<MissionHudCopy>() == null) gameObject.AddComponent<MissionHudCopy>().hub = this;
                if (startInHub || missions == null || missions.Length == 0) GoToHub();
                else SelectMission(startMission);
            }
            UpdateDetectionProxy();
            if (pause != null && pause.IsPaused) return;
            HandleKeys();
            HandleStations();
            HandleFall();
        }

        void LateUpdate()
        {
            UpdateDetectionProxy();
            UpdateReadyPrompt();
            ApplyHudCopy();
            UpdateOverlay();
        }

        // ---------------- selection ----------------

        /// <summary>Starts mission <paramref name="index"/> in READY at its start (Space begins). Works from any state.</summary>
        public bool SelectMission(int index)
        {
            if (missions == null || index < 0 || index >= missions.Length) return false;
            var m = missions[index];
            if (m.path == null || m.start == null) { Debug.LogWarning($"[MissionHub] Mission {index + 1} has no path or start."); return false; }
            if (!ResetTo(m.start)) return false;
            run.path = m.path;
            run.ApplySource(); // READY: rebuilds this level's cannons and wave source
            Current = index;
            MissionsEntered++;
            ApplyVisibility();
            if (map != null) map.MapShown = true;
            return true;
        }

        /// <summary>All missions in order as one run (the path's intermissions between them).</summary>
        public bool SelectAllMissions()
        {
            if (allMissionsPath == null || missions == null || missions.Length == 0 || missions[0].start == null) return false;
            if (!ResetTo(missions[0].start)) return false;
            run.path = allMissionsPath;
            run.ApplySource();
            Current = missions.Length;
            MissionsEntered++;
            ApplyVisibility();
            if (map != null) map.MapShown = true;
            return true;
        }

        /// <summary>Abandons any mission and returns to the hub (run off, no cannons, full Health).</summary>
        public bool GoToHub()
        {
            if (hubSpawn == null) return false;
            if (!ResetTo(hubSpawn)) return false;
            if (run.spawner != null && run.spawner.cannons != null) run.spawner.cannons.Clear();
            run.enabled = false; // Space / click can't begin a mission from the hub
            Current = Hub;
            ApplyVisibility();
            return true;
        }

        /// <summary>The shared reset: move the restart point, then the existing restart clears hazards, warnings, cannons,
        /// objective objects and Health and returns the run to READY with the player at the point.</summary>
        bool ResetTo(Transform point)
        {
            if (pause != null && pause.IsPaused) pause.SetPaused(false);
            run.enabled = true; // re-subscribes the run to Restarted so it resets too
            if (restart.CanRestart != null && !restart.CanRestart())
            {
                Debug.LogWarning("[MissionHub] Switch refused: the run is still saving a result.");
                return false;
            }
            Place(point);
            restart.spawnPoint = activeSpawn;
            switching = true; // the restart's READY must not re-teleport for the mission being left
            try { restart.Restart(); }
            finally { switching = false; }
            return true;
        }

        bool switching;

        void Place(Transform point)
        {
            if (activeSpawn == null || point == null) return;
            activeSpawn.SetPositionAndRotation(point.position, Quaternion.Euler(0f, point.eulerAngles.y, 0f));
        }

        void OnRunState(RunState s)
        {
            if (!AllMissionsActive || switching) return;
            // All-missions run: each leg starts at its own mission start; a restart goes back to the first.
            if (s == RunState.Intro)
            {
                var m = missions[Mathf.Clamp(run.MinigameIndex, 0, missions.Length - 1)];
                if (m.start != null)
                {
                    Place(m.start);
                    player.Teleport(m.start.position, m.start.eulerAngles.y);
                }
                ApplyVisibility();
            }
            else if (s == RunState.Ready && missions[0].start != null)
            {
                Place(missions[0].start);
                player.Teleport(missions[0].start.position, missions[0].start.eulerAngles.y);
                ApplyVisibility();
            }
        }

        void ApplyVisibility()
        {
            int active = ActiveMissionIndex;
            for (int i = 0; i < missions.Length; i++)
                foreach (var go in missions[i].showWhileActive) if (go != null) go.SetActive(i == active);
            foreach (var go in showInHub) if (go != null) go.SetActive(InHub);
        }

        // ---------------- input, stations, falls ----------------

        void HandleKeys()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (legendToggleKey != Key.None && kb[legendToggleKey].wasPressedThisFrame) LegendVisible = !LegendVisible;
            if (run.PresentationHeld) return;
            // Modal run screens own the number keys (cards / intermission / the result banner).
            bool modal = run.enabled && (run.State == RunState.Cards || run.State == RunState.Intermission || run.State == RunState.Resolve);
            // TNC-ENV-03: a live main run (Intro / Wave of the all-missions path) is never abandoned by a digit key;
            // Backspace is the one deliberate abandon key.
            bool mainRunLive = AllMissionsActive && run.enabled && (run.State == RunState.Intro || run.State == RunState.Wave);
            bool digit = kb.digit1Key.wasPressedThisFrame || kb.digit2Key.wasPressedThisFrame || kb.digit3Key.wasPressedThisFrame || kb.digit4Key.wasPressedThisFrame;
            if (mainRunLive && digit)
            {
                IgnoredMidRunSwitches++;
                Flash("MAIN RUN IN PROGRESS: BACKSPACE TO ABANDON");
            }
            else if (!modal)
            {
                if (kb.digit1Key.wasPressedThisFrame) SelectMission(0);
                else if (kb.digit2Key.wasPressedThisFrame) SelectMission(1);
                else if (kb.digit3Key.wasPressedThisFrame) SelectMission(2);
                else if (kb.digit4Key.wasPressedThisFrame) SelectAllMissions();
            }
            if (kb.backspaceKey.wasPressedThisFrame && !InHub) GoToHub();
        }

        void HandleStations()
        {
            StationUnderPlayer = -1;
            if (!InHub || player == null) return;
            var p = player.transform.position;
            for (int i = 0; i < missions.Length; i++)
                if (OnPad(missions[i].stationPad, p)) StationUnderPlayer = i;
            if (allMissionsPath != null && OnPad(allMissionsPad, p)) StationUnderPlayer = missions.Length;
            if (StationUnderPlayer < 0) return;
            bool interact = input != null && input.Interact != null ? input.Interact.WasPressedThisFrame()
                : Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame;
            if (!interact) return;
            if (StationUnderPlayer == missions.Length) SelectAllMissions();
            else SelectMission(StationUnderPlayer);
        }

        bool OnPad(Transform pad, Vector3 p)
        {
            if (pad == null || !pad.gameObject.activeInHierarchy) return false;
            var d = pad.position - p;
            return Mathf.Abs(d.y) < 2f && d.x * d.x + d.z * d.z <= stationRadius * stationRadius;
        }

        void HandleFall()
        {
            var m = ActiveMission;
            if (m == null || player == null || !run.enabled) return;
            if (player.transform.position.y >= m.fallResetBelowY) return;
            if (run.State == RunState.Resolve || run.State == RunState.Intermission) return;
            FallResets++;
            if (AllMissionsActive)
            {
                // TNC-ENV-03: in the main run a restart would send the player back to mission 1; instead put the player
                // back at this leg's start. The clock, Health and collected items carry on (the fall costs time).
                Flash("YOU FELL: BACK TO THE MISSION START");
                player.Teleport(activeSpawn.position, activeSpawn.eulerAngles.y);
                return;
            }
            Flash("YOU FELL: MISSION RESET");
            ResetTo(activeSpawn); // same mission, same start
        }

        void UpdateDetectionProxy()
        {
            if (detectionProxy == null || player == null) return;
            var p = player.transform.position;
            var m = ActiveMission;
            float minY = m != null ? m.objectiveMinY : -1000f;
            detectionProxy.position = p.y >= minY ? p : p + FarAway;
        }

        // ---------------- presentation ----------------

        void Flash(string text) { flash = text; flashUntil = Time.unscaledTime + 2.5f; }


        // ---------------- HUD copy (TNC-ENV-03) ----------------
        // The shared HUD (LoopHudView) writes its generic path wording in Update; this scene's hub rewrites the few labels
        // that are wrong for a one-scene mission slice in LateUpdate (after every Update). Shared code and assets unchanged.

        /// <summary>Header shown on the HUD's objective panel and intro card while a mission runs.</summary>
        public string MissionHeader()
        {
            var m = ActiveMission;
            if (m == null) return "";
            string name = m.missionName.ToUpperInvariant();
            return AllMissionsActive
                ? $"MISSION {ActiveMissionIndex + 1} / {missions.Length} · {name}"
                : $"MISSION {Current + 1} · {name} · DEBUG";
        }

        /// <summary>Title of the run's result screen for the current outcome ("" = leave the shared title).</summary>
        public string ResultTitle()
        {
            if (InHub || run.Session == null) return "";
            if (run.State == RunState.Victory)
            {
                if (AllMissionsActive)
                {
                    int failed = run.Session.Stats.ObjectivesFailed, n = run.Session.MinigameCount;
                    return $"{sliceCompleteTitle} · {n - failed} / {n} MISSIONS PASSED";
                }
                return run.Objective != null && run.Objective.Status == DeathDebt.Core.Objectives.ObjectiveStatus.Succeeded
                    ? "MISSION COMPLETE" : "MISSION FAILED";
            }
            return ""; // Defeat keeps "YOU DIED"
        }

        /// <summary>Re-applies the mission wording now (MissionHudCopy calls this after the shared HUD's Update).</summary>
        public void ApplyHudCopyNow() { if (Initialized) ApplyHudCopy(); }

        void ApplyHudCopy()
        {
            if (hud == null || hud.rootVisualElement == null || InHub || !run.enabled || !run.IsPathMode) return;
            var root = hud.rootVisualElement;
            string header = MissionHeader();
            if (header.Length > 0)
            {
                SetText(root, "objective-title", header);
                SetText(root, "intro-title", header);
            }
            string title = ResultTitle();
            if (title.Length > 0) SetText(root, "result-title", title);
            if (AllMissionsActive && run.State == RunState.Intermission)
            {
                int next = Mathf.Clamp(run.MinigameIndex + 1, 0, missions.Length - 1);
                SetText(root, "intermission-title", $"INTERMISSION · NEXT: MISSION {next + 1} / {missions.Length} · {missions[next].missionName.ToUpperInvariant()}");
            }
            // The receipt line uses the shared "MINIGAME n · TYPE · OUTCOME" wording; name the mission instead.
            var receipt = root.Q<Label>("receipt-result");
            var done = ActiveMission;
            if (receipt != null && done != null && receipt.text.StartsWith("MINIGAME"))
            {
                int cut = receipt.text.LastIndexOf('·');
                string outcome = cut >= 0 ? receipt.text.Substring(cut + 1).Trim() : "";
                receipt.text = $"MISSION {ActiveMissionIndex + 1} · {done.missionName.ToUpperInvariant()} · {outcome}";
            }
        }

        static void SetText(VisualElement root, string name, string text)
        {
            var l = root.Q<Label>(name);
            if (l != null && l.text != text) l.text = text;
        }

        void UpdateReadyPrompt()
        {
            if (hud == null || hud.rootVisualElement == null) return;
            var prompt = hud.rootVisualElement.Q<Label>("ready-prompt");
            if (prompt == null) return;
            if (InHub) { prompt.style.display = DisplayStyle.None; return; }
            if (run.State != RunState.Ready) return;
            var m = AllMissionsActive ? null : ActiveMission;
            prompt.text = m != null
                ? $"MISSION {Current + 1}: {m.missionName.ToUpperInvariant()}\n{m.summary}\nCLICK OR PRESS SPACE TO START"
                : $"MAIN RUN: ALL {missions.Length} MISSIONS IN ORDER\n{missions[0].missionName}, then {(missions.Length > 1 ? missions[1].missionName : "")}, then {(missions.Length > 2 ? missions[2].missionName : "")}, with a shop between missions\nCLICK OR PRESS SPACE TO START";
        }

        /// <summary>The strip title (tests / QA read it).</summary>
        public string BannerTitle()
        {
            if (InHub) return "MISSION HUB";
            var m = ActiveMission;
            string name = m != null ? m.missionName.ToUpperInvariant() : "";
            if (AllMissionsActive)
            {
                if (run.State == RunState.Victory) return ResultTitle();
                if (run.State == RunState.Defeat) return $"ELIMINATED IN MISSION {ActiveMissionIndex + 1}: {name}";
                if (run.State == RunState.Intermission) return $"INTERMISSION · NEXT: MISSION {Mathf.Min(ActiveMissionIndex + 2, missions.Length)} / {missions.Length}";
                return $"MAIN RUN · MISSION {ActiveMissionIndex + 1} / {missions.Length}: {name}";
            }
            if (run.State == RunState.Victory)
                return run.Objective != null && run.Objective.Status == DeathDebt.Core.Objectives.ObjectiveStatus.Succeeded
                    ? $"MISSION COMPLETE: {name}" : $"MISSION FAILED: {name}";
            if (run.State == RunState.Defeat) return $"ELIMINATED: {name}";
            return $"MISSION {Current + 1} / {missions.Length}: {name} (SINGLE-MISSION DEBUG)";
        }

        public string BannerHint()
        {
            if (InHub) return "MAIN RUN: stand on the gold PLAY ALL pad and press E (or press 4)   ·   Debug single missions: pads 1-3 or keys 1 2 3";
            switch (run.State)
            {
                case RunState.Ready: return AllMissionsActive
                    ? "Space / click: start the main run   ·   Backspace: hub"
                    : "Space / click: start   ·   Backspace: hub   ·   4: main run (all three)";
                case RunState.Victory:
                case RunState.Defeat:
                case RunState.FinaleResult: return AllMissionsActive
                    ? "R: replay the main run   ·   Backspace: hub"
                    : "R: retry   ·   Backspace: hub   ·   1 2 3: another mission   ·   4: main run";
                case RunState.Intermission: return "ONE choice: 1 / 2 buy a card · 3 / 4 repay debt · 5 save   ·   plus H heal   ·   Enter: next mission";
                default: return AllMissionsActive ? "Backspace: abandon the main run" : "Backspace: abandon to hub   ·   1 2 3: switch mission";
            }
        }

        /// <summary>Developer key legend lines for the current state (tests / QA read it).</summary>
        public string LegendText()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("KEYS   (").Append(legendToggleKey).Append(": hide / show)\n");
            sb.Append("WASD move · Shift sprint · Space jump\n");
            sb.Append("C crouch · M map · Esc pause\n");
            sb.Append("V camera view (test only)\n");
            if (InHub)
            {
                sb.Append("E on a pad: enter\n");
                sb.Append("4: MAIN RUN (all three)\n");
                sb.Append("1 2 3: single mission (debug)");
            }
            else if (run.State == RunState.Intermission)
            {
                sb.Append("1 / 2 buy · 3 / 4 repay · 5 save\n");
                sb.Append("H heal · Enter: next mission\n");
                sb.Append("Backspace: hub");
            }
            else
            {
                sb.Append("R retry (result screen)\n");
                sb.Append("Backspace: abandon to hub\n");
                sb.Append(AllMissionsActive ? "Main run: digits are locked while live" : "1 2 3 switch mission · 4 main run");
            }
            return sb.ToString();
        }

        // ---------------- UI Toolkit overlay ----------------

        bool BuildOverlay()
        {
            if (layer != null && layer.panel != null) return true;
            if (hud == null || hud.rootVisualElement == null) return false;
            var root = hud.rootVisualElement;
            layer = new VisualElement { name = "env-mission-layer", pickingMode = PickingMode.Ignore };
            layer.style.position = Position.Absolute;
            layer.style.left = 0; layer.style.right = 0; layer.style.top = 0; layer.style.bottom = 0;

            strip = Box("env-mission-strip");
            strip.style.left = new Length(50f, LengthUnit.Percent);
            strip.style.width = 1100; strip.style.marginLeft = -550;
            stripTitle = Text(strip, "env-strip-title", FontStyle.Bold, TextAnchor.MiddleCenter);
            stripHint = Text(strip, "env-strip-hint", FontStyle.Normal, TextAnchor.MiddleCenter);
            layer.Add(strip);

            centerBox = Box("env-center-prompt");
            centerBox.style.left = new Length(50f, LengthUnit.Percent);
            centerBox.style.width = 1000; centerBox.style.marginLeft = -500;
            centerTitle = Text(centerBox, "env-center-title", FontStyle.Bold, TextAnchor.MiddleCenter);
            centerSub = Text(centerBox, "env-center-sub", FontStyle.Normal, TextAnchor.MiddleCenter);
            layer.Add(centerBox);

            legendBox = Box("env-key-legend");
            legendLabel = Text(legendBox, "env-legend-text", FontStyle.Normal, TextAnchor.UpperLeft);
            layer.Add(legendBox);

            root.Add(layer);
            // Long Contract instructions on the intro card wrap inside the card instead of running off its right edge.
            foreach (var n in new[] { "intro-terms", "intro-text" })
            {
                var l = root.Q<Label>(n);
                if (l != null) l.style.whiteSpace = WhiteSpace.Normal;
            }
            var edge = root.Q("hit-edge");
            if (edge != null && hitEdgeBorderPx > 0f)
            {
                edge.style.borderTopWidth = hitEdgeBorderPx; edge.style.borderBottomWidth = hitEdgeBorderPx;
                edge.style.borderLeftWidth = hitEdgeBorderPx; edge.style.borderRightWidth = hitEdgeBorderPx;
            }
            if (edge != null && overrideHitEdgeColor)
            {
                edge.style.borderTopColor = hitEdgeColor; edge.style.borderBottomColor = hitEdgeColor;
                edge.style.borderLeftColor = hitEdgeColor; edge.style.borderRightColor = hitEdgeColor;
            }
            return true;
        }

        VisualElement Box(string name)
        {
            var b = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            b.style.position = Position.Absolute;
            b.style.paddingLeft = 16; b.style.paddingRight = 16; b.style.paddingTop = 8; b.style.paddingBottom = 8;
            b.style.borderTopLeftRadius = 8; b.style.borderTopRightRadius = 8; b.style.borderBottomLeftRadius = 8; b.style.borderBottomRightRadius = 8;
            return b;
        }

        static Label Text(VisualElement parent, string name, FontStyle style, TextAnchor anchor)
        {
            var l = new Label { name = name, pickingMode = PickingMode.Ignore };
            l.style.unityFontStyleAndWeight = style;
            l.style.unityTextAlign = anchor;
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.color = Color.white;
            parent.Add(l);
            return l;
        }

        void UpdateOverlay()
        {
            if (!Initialized || !BuildOverlay()) return;
            layer.style.display = showOverlay ? DisplayStyle.Flex : DisplayStyle.None;
            if (!showOverlay) return;
            var bg = new Color(0f, 0f, 0f, overlayBackgroundAlpha);

            // Mission strip: hidden during Intro / live play / the resolve receipt (the HUD's objective panel and intro card
            // carry the mission there), so it never sits on the clock, the intro card, warnings or the result panel.
            bool modalScreen = !InHub && run.enabled && (run.State == RunState.Intermission || run.State == RunState.Resolve || run.State == RunState.Cards
                               || run.State == RunState.Victory || run.State == RunState.Defeat || run.State == RunState.FinaleResult);
            bool live = !InHub && run.enabled && (run.State == RunState.Intro || run.State == RunState.Wave || run.State == RunState.Resolve);
            bool showStrip = !live;
            strip.style.display = showStrip ? DisplayStyle.Flex : DisplayStyle.None;
            if (showStrip)
            {
                strip.style.backgroundColor = bg;
                float edge = modalScreen ? overlayModalEdgePx : overlayEdgePx;
                // Result screens: the result panel fills almost the full height at 16:9, so the strip becomes a narrow box
                // in the free column to the right of it.
                bool resultScreen = !InHub && run.enabled && (run.State == RunState.Victory || run.State == RunState.Defeat || run.State == RunState.FinaleResult);
                if (resultScreen)
                {
                    strip.style.left = StyleKeyword.Auto; strip.style.right = resultStripRightPx;
                    strip.style.width = resultStripWidthPx; strip.style.marginLeft = 0;
                    strip.style.top = new Length(40f, LengthUnit.Percent); strip.style.bottom = StyleKeyword.Auto;
                }
                else
                {
                    strip.style.left = new Length(50f, LengthUnit.Percent); strip.style.right = StyleKeyword.Auto;
                    strip.style.width = 1100; strip.style.marginLeft = -550;
                    if (overlayAtTop) { strip.style.top = edge; strip.style.bottom = StyleKeyword.Auto; }
                    else { strip.style.bottom = edge; strip.style.top = StyleKeyword.Auto; }
                }
                // READY's prompt and the intermission panel already name the mission: the strip then shows the keys only.
                bool titled = InHub || (run.State != RunState.Ready && run.State != RunState.Intermission);
                stripTitle.style.display = titled ? DisplayStyle.Flex : DisplayStyle.None;
                stripTitle.text = BannerTitle();
                stripTitle.style.fontSize = overlayFontSize;
                stripHint.text = BannerHint();
                stripHint.style.fontSize = Mathf.RoundToInt(overlayFontSize * 0.72f);
                stripHint.style.color = new Color(0.9f, 0.95f, 1f);
            }

            // Centre prompt: hub station prompts and short flashes only (never in READY, whose prompt sits at 58 %).
            string center = null, sub = null;
            if (InHub && StationUnderPlayer >= 0)
            {
                if (StationUnderPlayer == missions.Length) { center = "[E]  PLAY ALL 3 MISSIONS: MAIN RUN"; sub = "Cannon Alley, The Long Run, High Stakes in order, with a shop between missions"; }
                else { var m = missions[StationUnderPlayer]; center = $"[E]  MISSION {StationUnderPlayer + 1} ONLY: {m.missionName.ToUpperInvariant()} (DEBUG)"; sub = m.summary; }
            }
            else if (Time.unscaledTime < flashUntil && !(run.enabled && run.State == RunState.Ready)) center = flash;
            centerBox.style.display = center != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (center != null)
            {
                centerBox.style.backgroundColor = bg;
                centerBox.style.top = new Length(centerPromptTopPercent, LengthUnit.Percent);
                centerTitle.text = center;
                centerTitle.style.fontSize = centerPromptFontSize;
                centerSub.text = sub ?? "";
                centerSub.style.display = string.IsNullOrEmpty(sub) ? DisplayStyle.None : DisplayStyle.Flex;
                centerSub.style.fontSize = Mathf.RoundToInt(centerPromptFontSize * 0.72f);
            }

            // Developer legend (left edge, below the health / money block). Hidden on the modal screens (intermission shop,
            // results, cards), which show their own keys and are wide enough to reach the left edge.
            bool legendShown = LegendVisible && !modalScreen;
            legendBox.style.display = legendShown ? DisplayStyle.Flex : DisplayStyle.None;
            if (legendShown)
            {
                legendBox.style.backgroundColor = new Color(0f, 0f, 0f, overlayBackgroundAlpha * 0.8f);
                legendBox.style.left = legendLeftPx;
                legendBox.style.top = new Length(legendTopPercent, LengthUnit.Percent);
                legendLabel.text = LegendText();
                legendLabel.style.fontSize = legendFontSize;
            }
        }
    }
}
