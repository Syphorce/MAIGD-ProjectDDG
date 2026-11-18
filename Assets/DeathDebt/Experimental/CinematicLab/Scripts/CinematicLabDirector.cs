using UnityEngine;
using UnityEngine.InputSystem;

namespace DeathDebt.Experimental.CinematicLab
{
    /// <summary>
    /// EXPERIMENTAL (TNC-F06-STAGE-01). A very small "vision mixer" for the CinematicLab scene:
    /// it shows one of several scene cameras at a time and asks the Host's Animator to play a named state.
    /// It owns no gameplay. Everything it uses is wired in the Inspector on the CinematicLab_Director object.
    ///
    /// Keys (Play Mode only):  1-4 = camera views   C = auto-cycle on/off   H = hide/show this legend
    ///                         I = Host idle   T = Host talk loop   G = Host welcome gesture   P = Host presenting pose
    /// </summary>
    public sealed class CinematicLabDirector : MonoBehaviour
    {
        /// <summary>One selectable view: a label for the legend and the scene Camera it switches to.</summary>
        [System.Serializable]
        public struct View
        {
            public string label;
            public Camera camera;
        }

        [Header("Cameras (keys 1-4, in this order)")]
        [Tooltip("Scene cameras. Exactly one is enabled at a time.")]
        public View[] views = new View[0];
        [Tooltip("Index into Views shown when Play Mode starts (0 = first).")]
        public int startView = 0;
        [Tooltip("If on, steps to the next view every Auto Cycle Seconds (toggle with C).")]
        public bool autoCycle = false;
        public float autoCycleSeconds = 4f;

        [Header("Host animation (state names inside CinematicLab_Host.controller)")]
        [Tooltip("The Animator on the Host character in the scene.")]
        public Animator hostAnimator;
        public string idleState = "Idle";
        public string talkState = "Talk";
        public string welcomeState = "Welcome";
        public string presentState = "Present";
        [Tooltip("Blend time in seconds when switching Host states.")]
        public float crossFadeSeconds = 0.25f;

        [Header("On-screen help")]
        public bool showLegend = true;

        /// <summary>Index of the view currently shown, or -1 before the first ShowCamera call.</summary>
        public int CurrentView { get; private set; } = -1;
        /// <summary>Name of the Host state most recently requested through this script.</summary>
        public string LastHostState { get; private set; } = "";

        float _cycleTimer;

        void Start()
        {
            ShowCamera(startView);
        }

        /// <summary>Enables exactly one camera (and its AudioListener, if it has one) and disables all the others.</summary>
        public void ShowCamera(int index)
        {
            if (views == null || views.Length == 0) return;
            index = Mathf.Clamp(index, 0, views.Length - 1);
            for (int i = 0; i < views.Length; i++)
            {
                Camera cam = views[i].camera;
                if (cam == null) continue;
                bool on = i == index;
                cam.enabled = on;
                // Unity warns when two AudioListeners are enabled, so the listener follows its camera.
                AudioListener listener = cam.GetComponent<AudioListener>();
                if (listener != null) listener.enabled = on;
            }
            CurrentView = index;
            _cycleTimer = 0f;
        }

        /// <summary>Cross-fades the Host's Animator to a state of CinematicLab_Host.controller, starting that state from its beginning.</summary>
        public void PlayHostState(string stateName)
        {
            if (hostAnimator == null || string.IsNullOrEmpty(stateName)) return;
            if (!hostAnimator.HasState(0, Animator.StringToHash(stateName)))
            {
                Debug.LogWarning("[CinematicLab] The Host controller has no state named '" + stateName + "'.", this);
                return;
            }
            hostAnimator.CrossFadeInFixedTime(stateName, crossFadeSeconds, 0, 0f);
            LastHostState = stateName;
        }

        void Update()
        {
            Keyboard kb = Keyboard.current;   // Input System; null when no keyboard is attached
            if (kb != null)
            {
                for (int i = 0; i < views.Length && i < 9; i++)
                    if (kb[Key.Digit1 + i].wasPressedThisFrame) ShowCamera(i);
                if (kb.cKey.wasPressedThisFrame) { autoCycle = !autoCycle; _cycleTimer = 0f; }
                if (kb.hKey.wasPressedThisFrame) showLegend = !showLegend;
                if (kb.iKey.wasPressedThisFrame) PlayHostState(idleState);
                if (kb.tKey.wasPressedThisFrame) PlayHostState(talkState);
                if (kb.gKey.wasPressedThisFrame) PlayHostState(welcomeState);   // one-shot; the controller returns to Idle by itself
                if (kb.pKey.wasPressedThisFrame) PlayHostState(presentState);
            }

            if (autoCycle && views.Length > 1)
            {
                _cycleTimer += Time.deltaTime;
                if (_cycleTimer >= Mathf.Max(0.5f, autoCycleSeconds))
                    ShowCamera((Mathf.Max(CurrentView, 0) + 1) % views.Length);
            }
        }

        void OnGUI()
        {
            if (!showLegend) return;
            string viewName = CurrentView >= 0 && CurrentView < views.Length ? views[CurrentView].label : "-";
            string text =
                "CINEMATIC LAB  (experimental, TNC-F06-STAGE-01)\n" +
                "View: " + (CurrentView + 1) + "  " + viewName + (autoCycle ? "   [auto-cycle ON]" : "") + "\n" +
                "1-" + Mathf.Min(views.Length, 9) + "  camera views      C  auto-cycle\n" +
                "I  Host idle      T  Host talk\n" +
                "G  Host welcome   P  Host present\n" +
                "H  hide this legend";
            GUI.Box(new Rect(12, 12, 330, 112), GUIContent.none);
            GUI.Label(new Rect(20, 16, 320, 104), text);
        }
    }
}
