using UnityEngine;
using UnityEngine.InputSystem;

namespace DeathDebt.Experimental.HostAudition
{
    /// <summary>
    /// TNC-F06-006 Increment C/D: Host audition stage. Shows ONE inventoried candidate at a time inside a wrapper object
    /// (the source prefab is never modified), drives it with the shared Host Animator Controller (separate from the player's
    /// locomotion controller), with the same light, cameras and playback speed for every candidate. No movement, damage or
    /// gameplay authority. Keys: Left/Right candidate, 1-6 state, Space pause, F/S/C/G view, R reset, H hide panel, D details.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HostAuditionStage : MonoBehaviour
    {
        public HostAuditionRoster roster;
        public HostPerformanceSet performance;
        public Transform spawnPoint;
        public Camera viewCamera;

        [Header("Proposed audition defaults (TEMP, not approved)")]
        [Tooltip("Scale each animation-ready Humanoid candidate so its measured height equals Target Height (times its own correction).")]
        public bool normalizeScale = true;
        [Min(0.5f)] public float targetHeight = 1.8f;
        [Range(0.1f, 2f)] public float playbackSpeed = 1f;
        public int startIndex;

        public enum View { Front, Side, Close, Stage }

        public int Index { get; private set; } = -1;
        public int StateIndex { get; private set; }
        public bool Paused { get; private set; }
        public View CurrentView { get; private set; }
        public HostCandidate Current { get { return roster != null && Index >= 0 && Index < roster.candidates.Count ? roster.candidates[Index] : null; } }
        public GameObject Wrapper { get; private set; }
        public Animator CurrentAnimator { get; private set; }
        public int Count { get { return roster != null ? roster.candidates.Count : 0; } }
        public float AppliedScale { get; private set; } = 1f;
        public float RootDrift { get; private set; }
        public float MinFootHeight { get; private set; }

        bool showPanel = true, showDetails;
        float orbitYaw, orbitPitch, orbitZoom = 1f;
        Vector3 hipsStart;
        Vector2 lastMouse;

        void Start()
        {
            Show(Mathf.Clamp(startIndex, 0, Mathf.Max(0, Count - 1)));
            SetView(View.Front);
        }

        // ---------------------------------------------------------------- candidates and states

        public void Show(int index)
        {
            if (Count == 0) return;
            index = ((index % Count) + Count) % Count;
            if (Wrapper != null)
            {
                Wrapper.SetActive(false);   // Destroy is deferred to the end of the frame; hide it now so it never renders with the next one
                Destroy(Wrapper);
                Wrapper = null;
                CurrentAnimator = null;
            }
            Index = index;
            var c = Current;
            Wrapper = new GameObject("Audition wrapper: " + c.displayName);
            var anchor = spawnPoint != null ? spawnPoint : transform;
            Wrapper.transform.SetPositionAndRotation(anchor.position, anchor.rotation);
            // Normalise only animation-ready Humanoid bodies; a static head or a Generic creature keeps its authored size.
            bool normalize = normalizeScale && c.rigStatus == HostRigStatus.HumanoidReady && c.measuredHeight > 0.05f;
            AppliedScale = (normalize ? targetHeight / c.measuredHeight : 1f) * Mathf.Max(0.01f, c.scaleCorrection);
            Wrapper.transform.localScale = Vector3.one * AppliedScale;
            if (c.prefab == null) return;
            var inst = Instantiate(c.prefab, Wrapper.transform, false);
            inst.name = c.prefab.name;
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;
            var anim = inst.GetComponentInChildren<Animator>();
            if (anim == null) anim = inst.AddComponent<Animator>();   // instance only, never the prefab
            if (c.avatar != null) anim.avatar = c.avatar;
            anim.applyRootMotion = false;                             // a stage Host must not drift off its mark
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            bool canPlay = c.rigStatus == HostRigStatus.HumanoidReady && performance != null && performance.controller != null;
            anim.runtimeAnimatorController = canPlay ? performance.controller : null;
            CurrentAnimator = anim;
            SetState(StateIndex, instant: true);
        }

        public void Next() { Show(Index + 1); }
        public void Previous() { Show(Index - 1); }

        public void SetState(int stateIndex, bool instant = false)
        {
            if (performance == null || performance.states.Count == 0) return;
            StateIndex = Mathf.Clamp(stateIndex, 0, performance.states.Count - 1);
            var a = CurrentAnimator;
            if (a == null || a.runtimeAnimatorController == null) return;
            var st = performance.states[StateIndex];
            if (instant) a.Play(st.id, 0, 0f);   // held poses: the controller state's cycle offset selects the frame
            else a.CrossFadeInFixedTime(st.id, performance.crossFade);
            a.speed = Paused ? 0f : playbackSpeed;
            a.Update(0f);
            var hips = a.isHuman ? a.GetBoneTransform(HumanBodyBones.Hips) : null;
            hipsStart = hips != null ? hips.position : Wrapper.transform.position;
            RootDrift = 0f;
            MinFootHeight = float.PositiveInfinity;
        }

        public void SetPaused(bool paused)
        {
            Paused = paused;
            if (CurrentAnimator != null) CurrentAnimator.speed = paused ? 0f : playbackSpeed;
        }

        public void ResetAudition()
        {
            Paused = false;
            playbackSpeed = 1f;
            orbitYaw = orbitPitch = 0f;
            orbitZoom = 1f;
            StateIndex = 0;
            Show(Index);
            SetView(View.Front);
        }

        // ---------------------------------------------------------------- camera

        public void SetView(View v)
        {
            CurrentView = v;
            orbitYaw = orbitPitch = 0f;
            orbitZoom = 1f;
            ApplyCamera();
        }

        void ApplyCamera()
        {
            if (viewCamera == null) return;
            var anchor = spawnPoint != null ? spawnPoint : transform;
            Vector3 fwd = anchor.forward, right = anchor.right, up = Vector3.up, p = anchor.position;
            float h = targetHeight;
            Vector3 target, offset;
            switch (CurrentView)
            {
                case View.Side: target = p + up * h * 0.55f; offset = right * 3.4f; break;
                case View.Close: target = p + up * h * 0.82f; offset = fwd * 1.25f; break;
                case View.Stage: target = p + up * h * 0.6f; offset = fwd * 9f + up * 2.6f + right * 2.5f; break;
                default: target = p + up * h * 0.55f; offset = fwd * 3.4f; break;
            }
            offset = Quaternion.AngleAxis(orbitYaw, up) * offset;
            offset = Quaternion.AngleAxis(orbitPitch, Vector3.Cross(up, offset).normalized) * offset;
            viewCamera.transform.position = target + offset * orbitZoom;
            viewCamera.transform.LookAt(target);
        }

        // ---------------------------------------------------------------- per-frame

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.rightArrowKey.wasPressedThisFrame) Next();
                if (kb.leftArrowKey.wasPressedThisFrame) Previous();
                if (kb.spaceKey.wasPressedThisFrame) SetPaused(!Paused);
                if (kb.rKey.wasPressedThisFrame) ResetAudition();
                if (kb.hKey.wasPressedThisFrame) showPanel = !showPanel;
                if (kb.dKey.wasPressedThisFrame) showDetails = !showDetails;
                if (kb.fKey.wasPressedThisFrame) SetView(View.Front);
                if (kb.sKey.wasPressedThisFrame) SetView(View.Side);
                if (kb.cKey.wasPressedThisFrame) SetView(View.Close);
                if (kb.gKey.wasPressedThisFrame) SetView(View.Stage);
                for (int i = 0; i < 6; i++) if (kb[Key.Digit1 + i].wasPressedThisFrame) SetState(i);
            }
            var mouse = Mouse.current;
            if (mouse != null)
            {
                Vector2 pos = mouse.position.ReadValue();
                if (mouse.rightButton.isPressed)
                {
                    var d = pos - lastMouse;
                    orbitYaw += d.x * 0.3f;
                    orbitPitch = Mathf.Clamp(orbitPitch - d.y * 0.2f, -60f, 60f);
                }
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f) orbitZoom = Mathf.Clamp(orbitZoom * (scroll > 0 ? 0.9f : 1.1f), 0.3f, 3f);
                lastMouse = pos;
            }
            if (CurrentAnimator != null && !Paused) CurrentAnimator.speed = playbackSpeed;
        }

        void LateUpdate()
        {
            ApplyCamera();
            var a = CurrentAnimator;
            if (a == null || !a.isHuman || Wrapper == null) return;
            float floor = Wrapper.transform.position.y;
            var hips = a.GetBoneTransform(HumanBodyBones.Hips);
            if (hips != null) { var d = hips.position - hipsStart; d.y = 0f; RootDrift = Mathf.Max(RootDrift, d.magnitude); }
            var lf = a.GetBoneTransform(HumanBodyBones.LeftFoot);
            var rf = a.GetBoneTransform(HumanBodyBones.RightFoot);
            if (lf != null) MinFootHeight = Mathf.Min(MinFootHeight, lf.position.y - floor);
            if (rf != null) MinFootHeight = Mathf.Min(MinFootHeight, rf.position.y - floor);
        }

        // ---------------------------------------------------------------- panel

        GUIStyle title, small;

        void OnGUI()
        {
            if (title == null)
            {
                title = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
                small = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true };
            }
            if (!showPanel) { GUI.Label(new Rect(10, 10, 300, 22), "H: show audition panel", small); return; }
            var c = Current;
            float w = 380f;
            GUILayout.BeginArea(new Rect(10, 10, w, Screen.height - 20), GUI.skin.box);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("<", GUILayout.Width(36))) Previous();
            GUILayout.Label((Index + 1) + " / " + Count, GUILayout.Width(70));
            if (GUILayout.Button(">", GUILayout.Width(36))) Next();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Reset", GUILayout.Width(60))) ResetAudition();
            GUILayout.EndHorizontal();
            if (c != null)
            {
                GUILayout.Label(c.displayName, title);
                GUILayout.Label(c.sourcePack + "  |  " + (c.humanlike ? "human" : "nonhuman") + "  |  " + RigLabel(c), small);
                if (!string.IsNullOrEmpty(c.blocker)) GUILayout.Label("Limit: " + c.blocker, small);
            }
            if (performance != null)
            {
                GUILayout.Space(4);
                for (int row = 0; row < 2; row++)
                {
                    GUILayout.BeginHorizontal();
                    for (int col = 0; col < 3; col++)
                    {
                        int i = row * 3 + col;
                        if (i >= performance.states.Count) break;
                        bool on = i == StateIndex;
                        if (GUILayout.Toggle(on, (i + 1) + " " + performance.states[i].label, GUI.skin.button, GUILayout.Width((w - 30) / 3)) && !on) SetState(i);
                    }
                    GUILayout.EndHorizontal();
                }
                var st = performance.states[Mathf.Clamp(StateIndex, 0, performance.states.Count - 1)];
                GUILayout.Label("Clip: " + (st.clip != null ? st.clip.name : "none") + (st.mode == HostClipMode.StaticPose ? " (held pose)" : "") +
                                "  |  Fit: " + FitTag(st.fitNote), small);
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Paused ? "Play" : "Pause", GUILayout.Width(70))) SetPaused(!Paused);
            GUILayout.Label("Speed " + playbackSpeed.ToString("0.00"), GUILayout.Width(80));
            playbackSpeed = GUILayout.HorizontalSlider(playbackSpeed, 0.1f, 2f);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            foreach (View v in System.Enum.GetValues(typeof(View)))
                if (GUILayout.Toggle(CurrentView == v, v.ToString(), GUI.skin.button)) { if (CurrentView != v) SetView(v); }
            GUILayout.EndHorizontal();
            GUILayout.Label("Right-drag orbit, wheel zoom. Keys: arrows, 1-6, Space, F/S/C/G, R, H, D", small);
            showDetails = GUILayout.Toggle(showDetails, showDetails ? "Details (D) -" : "Details (D) +", GUI.skin.button);
            if (showDetails && c != null)
            {
                var st = performance != null && performance.states.Count > 0 ? performance.states[StateIndex] : null;
                GUILayout.Label(
                    "Inventory: " + c.inventoryStatus + "\nSource: " + c.sourcePath + "\nGUID: " + c.sourceGuid +
                    "\nAvatar: " + (c.avatar != null ? c.avatar.name + (c.avatar.isHuman ? " (Humanoid)" : " (Generic)") : "none") +
                    "\nSkinned renderers " + c.skinnedRenderers + ", bones " + c.bones +
                    "\nMeasured height " + c.measuredHeight.ToString("0.00") + " m, scale applied x" + AppliedScale.ToString("0.000") +
                    "\nRoot motion: off. Hips drift this state " + RootDrift.ToString("0.000") + " m" +
                    "\nLowest foot bone above floor " + (float.IsInfinity(MinFootHeight) ? "-" : MinFootHeight.ToString("0.000") + " m") +
                    (st != null ? "\nFit: " + st.fitNote : ""), small);
            }
            GUILayout.EndArea();
        }

        /// <summary>The short fit label before the first colon (Direct match / SUBSTITUTE / PARTIAL / STATIC POSE SUBSTITUTE).</summary>
        static string FitTag(string note)
        {
            if (string.IsNullOrEmpty(note)) return "-";
            int i = note.IndexOf(':');
            return i > 0 ? note.Substring(0, i) : note;
        }

        static string RigLabel(HostCandidate c)
        {
            switch (c.rigStatus)
            {
                case HostRigStatus.HumanoidReady: return "Humanoid: animation-ready";
                case HostRigStatus.GenericNoRetarget: return "Generic rig: shared clips cannot play";
                case HostRigStatus.NoAvatar: return "no Avatar";
                case HostRigStatus.Static: return "static mesh";
                default: return "broken";
            }
        }
    }
}
